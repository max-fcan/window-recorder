using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindowRecorder
{
    /// Runs one recording: video when the window changes, audio about ten times a second.
    public class Recorder
    {
        public event Action<string, string> Finished; // (saved path or null, message or null)

        public string OutputPath { get; private set; }
        public TimeSpan Elapsed { get { return running ? TimeSpan.FromSeconds(Now()) : TimeSpan.Zero; } }

        readonly ManualResetEvent stopSignal = new ManualResetEvent(false);
        readonly List<AudioTrack> tracks = new List<AudioTrack>();
        GpuVideo video;
        int fps;
        long t0, audioWritten;
        volatile bool running;
        bool windowClosed;

        double Now() { return (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency; }

        public void Start(IntPtr hwnd, int framesPerSecond, bool pcSound, bool mic, string path)
        {
            fps = framesPerSecond;
            OutputPath = path;
            string part = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + " (unfinished).mp4");
            var t = new Thread(delegate()
            {
                string error = null;
                video = new GpuVideo(hwnd, fps);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    Run(hwnd, pcSound, mic, part);
                }
                catch (Exception e) { error = e.Message; }
                running = false;
                foreach (AudioTrack a in tracks) a.Dispose();
                video.Dispose();
                try
                {
                    if (error == null) File.Move(part, path);
                    else File.Delete(part); // without its index, an unfinished MP4 cannot be played
                }
                catch (Exception e) { error = error ?? e.Message; }
                Action<string, string> f = Finished;
                if (f != null) f(error == null ? path : null, error ?? (windowClosed ? "The window was closed, so recording stopped." : null));
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.AboveNormal;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Stop() { stopSignal.Set(); }

        void Run(IntPtr hwnd, bool pcSound, bool mic, string part)
        {
            if (pcSound) tracks.Add(new AudioTrack(true));
            if (mic) tracks.Add(new AudioTrack(false));
            video.Open(part, tracks.Count > 0); 

            var wake = new WaitHandle[] { stopSignal, video.FrameReady };
            var patience = Stopwatch.StartNew();
            while (!video.TakeFrame(null))
            {
                if (WaitHandle.WaitAny(wake, 500) == 0) throw new Exception("Stopped before the first frame arrived.");
                if (patience.ElapsedMilliseconds > 8000) throw new Exception("Windows would not let this window be captured.");
            }

            t0 = Stopwatch.GetTimestamp();
            long start = (long)(t0 * (1e7 / Stopwatch.Frequency)), step = 10000000L / fps, shown = 0; // "shown": when the current picture began
            Action<long> endPicture = delegate(long until)
            {
                until = Math.Max(until, shown + step / 4);
                video.WriteFrame(shown, until);
                shown = until;
            };
            Action<long> replaced = delegate(long clock) { endPicture(clock - start); };
            foreach (AudioTrack a in tracks) a.Start(t0);
            running = true;

            while (true)
            {
                int w = WaitHandle.WaitAny(wake, tracks.Count > 0 ? 200 : 500);
                if (w == 0) break;
                if (!Native.IsWindow(hwnd)) { windowClosed = true; break; }
                if (w == 1)
                {
                    // Too soon after the previous picture (30 fps, or a fast monitor): take the newest one when due.
                    long early = Math.Max(shown, video.WaitingTime - start) + step * 3 / 4 - (long)(Now() * 1e7);
                    if (early > 0 && stopSignal.WaitOne((int)(early / 10000) + 1)) break;
                    video.TakeFrame(replaced);
                }
                else video.Settle(replaced);
                // Nothing changed for a second: write a repeat, so sound never waits long for video.
                long still = video.WaitingTime >= 0 ? video.WaitingTime - start : (long)(Now() * 1e7);
                if (still - shown > 10000000L) endPicture(still);
                PumpAudio(4800);
            }

            video.Settle(replaced);
            double end = Now();
            running = false;
            foreach (AudioTrack a in tracks) a.Finish(end);
            for (int i = 0; i < 300 && !tracks.TrueForAll(a => a.Done); i++) Thread.Sleep(10);
            PumpAudio(1, true);
            endPicture((long)(end * 1e7) - step); // the file format needs one last short picture to end the previous one
            endPicture((long)(end * 1e7));
            video.Finish();
        }

        const int LookAhead = 240; // frames, 5 ms
        double loudness = 1;       // the limiter's current gain
        int[] held = new int[0];   // sound not written yet, because a peak may follow it

        /// Two sources together can be too loud for the file. Cutting the peaks off would crackle, so the
        /// volume dips smoothly around them instead: down over 5 ms, back up over 200 ms. The last 5 ms are
        /// held back until the sound after them is known.
        int[] Limit(int[] more, bool last)
        {
            const double Max = 32000;
            var mix = new int[held.Length + more.Length];
            held.CopyTo(mix, 0); more.CopyTo(mix, held.Length);
            int frames = mix.Length / 2, ready = last ? frames : Math.Max(0, frames - LookAhead);
            var gain = new double[frames];
            double next = 1;
            for (int i = frames - 1; i >= 0; i--)
            {
                int peak = Math.Max(Math.Abs(mix[i * 2]), Math.Abs(mix[i * 2 + 1]));
                gain[i] = next = Math.Min(peak > Max ? Max / peak : 1, next + 1.0 / LookAhead);
            }
            var done = new int[ready * 2];
            for (int i = 0; i < ready; i++)
            {
                loudness = Math.Min(gain[i], loudness + 1 / 9600.0);
                done[i * 2] = (int)(mix[i * 2] * loudness); done[i * 2 + 1] = (int)(mix[i * 2 + 1] * loudness);
            }
            held = new int[(frames - ready) * 2];
            Array.Copy(mix, ready * 2, held, 0, held.Length);
            return done;
        }

        void PumpAudio(int atLeast, bool last = false)
        {
            if (tracks.Count == 0) return;
            int n = int.MaxValue;
            foreach (AudioTrack a in tracks) n = Math.Min(n, a.Available);
            if (n < atLeast && !last) return;
            do
            {
                int frames = Math.Min(n, 48000);
                var mix = new int[frames * 2];
                foreach (AudioTrack a in tracks) a.MixInto(mix, frames);
                n -= frames;
                if (tracks.Count > 1) mix = Limit(mix, last && n == 0);
                if (mix.Length == 0) continue;
                var pcm = new byte[mix.Length * 2];
                for (int i = 0; i < mix.Length; i++) { pcm[i * 2] = (byte)mix[i]; pcm[i * 2 + 1] = (byte)(mix[i] >> 8); }
                video.WriteAudio(pcm, pcm.Length, audioWritten);
                audioWritten += mix.Length / 2;
            }
            while (n > 0);
        }
    }

    /// One WASAPI source (PC sound or microphone), placed on the recorder's clock.
    class AudioTrack : IDisposable
    {
        const int Rate = 48000, FrameBytes = 4;
        const uint Loopback = 0x20000, AutoConvert = 0x80000000, EventDriven = 0x40000, GoodQuality = 0x08000000;

        readonly bool loopback;
        readonly Queue<byte[]> queue = new Queue<byte[]>();
        int buffered, offset;
        long t0, written;
        double stopAt = double.MaxValue;
        double expected, drift;
        volatile bool stopping, done;

        public AudioTrack(bool loopback) { this.loopback = loopback; }

        public void Start(long clockStart)
        {
            t0 = clockStart;
            new Thread(CaptureLoop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        }

        public void Finish(double at) { stopAt = at; stopping = true; }

        public void Dispose() { stopping = true; }

        /// Frames ready to be mixed.
        public int Available { get { lock (queue) return buffered; } }
        public bool Done { get { return done; } }

        /// Adds this track's next frames to the mix.
        public void MixInto(int[] mix, int frames)
        {
            lock (queue)
            {
                buffered -= frames;
                for (int i = 0; i < frames * 2; )
                {
                    byte[] b = queue.Peek();
                    int n = Math.Min(frames * 2 - i, (b.Length - offset) / 2);
                    for (int k = 0; k < n; k++) mix[i + k] += BitConverter.ToInt16(b, offset + k * 2);
                    i += n; offset += n * 2;
                    if (offset == b.Length) { queue.Dequeue(); offset = 0; }
                }
            }
        }

        void Add(byte[] b, int frames)
        {
            lock (queue) { queue.Enqueue(b); buffered += frames; }
            written += frames;
        }

        double Now() { return (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency; }

        void PadTo(double seconds)
        {
            long missing = (long)(seconds * Rate) - written;
            while (missing > 0)
            {
                int n = (int)Math.Min(missing, Rate);
                Add(new byte[n * FrameBytes], n);
                missing -= n;
            }
        }

        void CaptureLoop()
        {
            while (!stopping)
            {
                // Returns when the device disappears or the default device changes; then reopen.
                try { CaptureDevice(); }
                catch (Exception) { PadTo(Now() - 0.3); Thread.Sleep(300); }
            }
            if (stopAt < double.MaxValue) PadTo(stopAt);
            done = true;
        }

        /// Adds sound that Windows says began at "at" seconds.
        void Place(byte[] b, int frames, double at)
        {
            if (at < -0.005) return;
            double gap = at - expected;
            expected = at + frames / (double)Rate;
            double late = at - written / (double)Rate; // how far this track lags behind the clock
            if (gap > 0.008 && late > 0.008 || late > 0.05) { PadTo(at); FadeIn(b, frames); drift = 0; } // silence, or a lost packet
            else if (late < -0.05) return;                                  // already filled with silence
            else
            {
                // The sound card's clock and the PC's differ slightly. Making a packet one sample longer or
                // shorter now and then keeps hours of sound in sync, without a gap that would click.
                drift += (late - drift) * 0.01;
                int change = drift > 0.002 ? 1 : drift < -0.002 ? -1 : 0;
                if (change != 0 && frames > 100) { b = Stretch(b, frames, frames + change); frames += change; drift -= change / (double)Rate; }
            }
            Add(b, frames);
        }

        /// Sound that follows a gap starts over 1 ms, so it does not click.
        static void FadeIn(byte[] b, int frames)
        {
            int n = Math.Min(frames, Rate / 1000);
            for (int i = 0; i < n * 2; i++)
            {
                int v = BitConverter.ToInt16(b, i * 2) * (i / 2) / n;
                b[i * 2] = (byte)v; b[i * 2 + 1] = (byte)(v >> 8);
            }
        }

        static byte[] Stretch(byte[] b, int from, int to)
        {
            var r = new byte[to * FrameBytes];
            for (int i = 0; i < to; i++)
            {
                double x = i * (from - 1.0) / (to - 1);
                int k = Math.Min((int)x, from - 2);
                for (int c = 0; c < 4; c += 2)
                {
                    int p = BitConverter.ToInt16(b, k * 4 + c), q = BitConverter.ToInt16(b, k * 4 + 4 + c);
                    int v = (int)Math.Round(p + (q - p) * (x - k));
                    r[i * 4 + c] = (byte)v; r[i * 4 + c + 1] = (byte)(v >> 8);
                }
            }
            return r;
        }

        void CaptureDevice()
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            int flow = loopback ? 0 : 1;
            IMMDevice device; devices.GetDefaultAudioEndpoint(flow, 0, out device);
            string id; device.GetId(out id);

            // A Bluetooth headset plays everything at telephone quality while its microphone is in use. So its
            // sound is taken from the apps, before it gets there. That can skip a few milliseconds now and then,
            // so other devices are recorded directly.
            IAudioClient client = loopback && AppSound.IsBluetooth(device) ? AppSound.Open() : null;
            bool fromDevice = client == null;
            if (fromDevice)
            {
                Guid ac = typeof(IAudioClient).GUID;
                object o; device.Activate(ref ac, 23, IntPtr.Zero, out o);
                client = (IAudioClient)o;
            }
            var fmt = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate, BytesPerSec = Rate * FrameBytes, Align = FrameBytes, Bits = 16 };
            client.Initialize(0, AutoConvert | GoodQuality | (loopback ? Loopback : 0) | (fromDevice ? 0 : EventDriven), 5000000, 0, ref fmt, IntPtr.Zero);
            // Sound taken from the apps has only a tiny buffer, whatever we ask for: collect every packet as it comes.
            var packet = new AutoResetEvent(false);
            int task = 0;
            IntPtr priority = fromDevice ? IntPtr.Zero : Native.AvSetMmThreadCharacteristics("Pro Audio", ref task);
            if (!fromDevice) client.SetEventHandle(packet.SafeWaitHandle.DangerousGetHandle());
            Guid iid = typeof(IAudioCaptureClient).GUID;
            object c; client.GetService(ref iid, out c);
            var cap = (IAudioCaptureClient)c;
            client.Start();
            try
            {
                for (int tick = 1; !stopping; tick++)
                {
                    int frames;
                    for (cap.GetNextPacketSize(out frames); frames > 0; cap.GetNextPacketSize(out frames))
                    {
                        IntPtr data; uint flags; long pos, qpc;
                        cap.GetBuffer(out data, out frames, out flags, out pos, out qpc);
                        var b = new byte[frames * FrameBytes];
                        if ((flags & 2) == 0) Marshal.Copy(data, b, 0, b.Length);
                        cap.ReleaseBuffer(frames);

                        // qpc says when this sound happened (100 ns units), unless Windows flags it as unknown.
                        double at = qpc / 1e7 - t0 / (double)Stopwatch.Frequency;
                        if ((flags & 4) == 0) Place(b, frames, at); else Add(b, frames);
                    }
                    PadTo(Now() - 0.3); // nothing playing: Windows may send no data at all
                    if (tick % (fromDevice ? 25 : 100) == 0)
                    {
                        IMMDevice d; string now;
                        devices.GetDefaultAudioEndpoint(flow, 0, out d); d.GetId(out now);
                        if (now != id) return;
                    }
                    if (fromDevice) Thread.Sleep(40); else packet.WaitOne(100);
                }
            }
            finally { try { client.Stop(); } catch (Exception) { } packet.Dispose(); if (priority != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(priority); }
        }
    }

    /// The sound of every app except this one, straight from Windows' mixer (Windows 10 2004 or later).
    static class AppSound
    {
        public static unsafe bool IsBluetooth(IMMDevice device)
        {
            IntPtr store;
            device.OpenPropertyStore(0, out store);
            try
            {
                byte* key = stackalloc byte[20]; *(Guid*)key = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"); *(int*)(key + 16) = 24; // the bus it is on
                long* value = stackalloc long[3]; value[0] = value[1] = value[2] = 0;
                if (Com.Try(store, 5, (IntPtr)key, (IntPtr)value) < 0 || (short)value[0] != 31) return false;
                string bus = Marshal.PtrToStringUni((IntPtr)value[1]);
                Marshal.FreeCoTaskMem((IntPtr)value[1]);
                return bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
            }
            finally { Com.Release(ref store); }
        }

        public static IAudioClient Open()
        {
            IntPtr p = Marshal.AllocHGlobal(12), v = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt32(p, 0, 1);                             // process loopback
                Marshal.WriteInt32(p, 4, Process.GetCurrentProcess().Id);
                Marshal.WriteInt32(p, 8, 1);                             // all but this process
                Marshal.WriteInt64(v, 0, 65);                            // a PROPVARIANT holding a blob
                Marshal.WriteInt64(v, 8, 12);
                Marshal.WriteIntPtr(v, 16, p);
                var done = new Done();
                Guid iid = typeof(IAudioClient).GUID;
                IActivateAudioInterfaceAsyncOperation op;
                Native.ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, v, done, out op);
                if (!done.Signal.WaitOne(3000)) return null;
                int hr; object o; op.GetActivateResult(out hr, out o);
                return hr < 0 ? null : (IAudioClient)o;
            }
            catch (Exception) { return null; }
            finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(v); }
        }

        class Done : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            public readonly ManualResetEvent Signal = new ManualResetEvent(false);
            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op) { Signal.Set(); }
        }
    }
}
