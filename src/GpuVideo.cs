using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace WindowRecorder
{
    /// Window -> GPU texture -> GPU colour conversion -> hardware H.264 -> MP4.
    /// Pixels never visit main memory, and only frames that changed are processed.
    unsafe class GpuVideo : IDisposable
    {
        const string H264 = "34363248-0000-0010-8000-00AA00389B71", NV12 = "3231564E-0000-0010-8000-00AA00389B71";
        const string Video = "73646976-0000-0010-8000-00AA00389B71", Audio = "73647561-0000-0010-8000-00AA00389B71";
        const string Pcm = "00000001-0000-0010-8000-00AA00389B71", Aac = "00001610-0000-0010-8000-00AA00389B71";
        const string Major = "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", Sub = "f7e34c9a-42e8-4714-b74b-cb29d72c35e5";
        const int AllocatorEmpty = unchecked((int)0xC00D4A3E);

        [StructLayout(LayoutKind.Sequential)] struct Content { public int Format, InN, InD, InW, InH, OutN, OutD, OutW, OutH, Usage; }
        [StructLayout(LayoutKind.Sequential)] struct InView { public int FourCC, Dimension, Mip, Slice; }
        [StructLayout(LayoutKind.Sequential)] struct OutView { public int Dimension, Mip, Slice, Count; }
        [StructLayout(LayoutKind.Sequential)] struct Blit { public int Enable, OutIndex, Frame, Past, Future; public IntPtr PastViews, Input, FutureViews, PastR, InputR, FutureR; }
        [StructLayout(LayoutKind.Sequential)] struct Color { public float Y, Cb, Cr, A; }

        public readonly AutoResetEvent FrameReady = new AutoResetEvent(false);
        public int Width, Height;

        readonly IntPtr hwnd;
        readonly int fps;
        IntPtr device, context, videoDevice, videoContext, manager, writer, allocator, last;
        IntPtr enumerator, processor;
        IDirect3DDevice rtDevice;
        GraphicsCaptureItem item;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        Windows.Graphics.SizeInt32 poolSize;
        readonly Dictionary<IntPtr, IntPtr> inViews = new Dictionary<IntPtr, IntPtr>(), outViews = new Dictionary<IntPtr, IntPtr>();
        Native.RECT lastSrc, lastDst;
        int videoStream, audioStream;
        bool lastSent;

        // Two speeds, see ChooseRate.
        const double BigChange = 0.25;
        const long CalmDown = 10000000L, Recheck = 2500000L; // 1 s, 0.25 s
        bool changesKnown;
        int rate;
        long lastBig;

        // Comparing pictures, see TakeFrame.
        const int CheckEvery = 16;
        const int Buffers = 4; // two can be held while comparing, which leaves Windows two to draw into
        Direct3D11CaptureFrame previous, waiting;
        Native.RECT previousSrc, waitingSrc;
        long waitingTime;
        int sinceCheck, checksLeft;
        bool cannotCompare;
        IntPtr shader, area, verdict, verdictView, answer;
        readonly Dictionary<IntPtr, IntPtr> pictures = new Dictionary<IntPtr, IntPtr>();

        // Converting colours, see Shade.
        bool cannotShade;
        IntPtr painter, corner;
        Native.RECT lastCorner;
        readonly Dictionary<IntPtr, IntPtr[]> planes = new Dictionary<IntPtr, IntPtr[]>();

        public GpuVideo(IntPtr hwnd, int fps) { this.hwnd = hwnd; this.fps = fps; }

        public void Open(string path, bool audio)
        {
            Com.Check(Com.MFStartup(0x20070, 0));
            Com.Check(Com.D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x820, IntPtr.Zero, 0, 7, out device, IntPtr.Zero, out context));
            IntPtr mt = Com.Query(device, "9B7E4E00-342C-4106-A19F-4F2704F689F0");
            Com.Try(mt, 5, (IntPtr)1); Com.Release(ref mt); // SetMultithreadProtected
            videoDevice = Com.Query(device, "10EC4D5B-975A-4689-B9E4-D0AAC30FE333");
            videoContext = Com.Query(context, "61F21C45-3C0E-4a74-9CEA-67100D9AD5E4");
            int token;
            Com.Check(Com.MFCreateDXGIDeviceManager(out token, out manager));
            Com.Call(manager, 7, device, (IntPtr)token);

            IntPtr dxgi = Com.Query(device, "54ec77fa-1377-44e6-8c32-88fd5f44c84c"), rt;
            Com.Check(Com.CreateDirect3D11DeviceFromDXGIDevice(dxgi, out rt));
            rtDevice = (IDirect3DDevice)Marshal.GetObjectForIUnknown(rt);
            Com.Release(ref rt); Com.Release(ref dxgi);

            var interop = (IGraphicsCaptureItemInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            Guid iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            IntPtr p = interop.CreateForWindow(hwnd, ref iid);
            item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(p);
            Com.Release(ref p);

            poolSize = item.Size;
            Native.RECT src = Source(poolSize);
            Width = Math.Max(2, (src.R - src.L) & ~1); Height = Math.Max(2, (src.B - src.T) & ~1);
            OpenWriter(path, audio);
            // Screen-sized buffers from the start, so resizing the window needs no reallocation.
            poolSize.Width = Math.Max(poolSize.Width, Native.GetSystemMetrics(0) + 32);
            poolSize.Height = Math.Max(poolSize.Height, Native.GetSystemMetrics(1) + 32);

            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(rtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, poolSize);
            pool.FrameArrived += delegate { FrameReady.Set(); };
            session = pool.CreateCaptureSession(item);
            try { session.IsBorderRequired = false; } catch (Exception) { }                             // Windows 11
            SetRate(fps);
            try { session.DirtyRegionMode = GraphicsCaptureDirtyRegionMode.ReportOnly; changesKnown = true; } catch (Exception) { } // Windows 11 24H2
            session.StartCapture();
        }

        void OpenWriter(string path, bool audio)
        {
            IntPtr a, t, enc;
            Com.Check(Com.MFCreateAttributes(out a, 4));
            Com.Set(a, "a634a91c-822b-41b9-a494-4de4643612b0", 1);                          // hardware encoders
            Com.Set(a, "08b845d8-2b74-4afe-9d53-be16d2d5ae4f", 1);                          // no throttling: we run in real time
            Com.SetObject(a, "ec822da2-e1e9-4b29-a0d8-563c719f5269", manager);
            Com.Check(Com.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out writer));
            Com.Release(ref a);

            t = VideoType(H264);
            Com.Set(t, "20332624-fb0d-4d9e-bd0d-cbf6786c102e", (int)Math.Min(40e6, Math.Max(2e6, Width * (double)Height * fps * 0.08)));
            Com.Set(t, "ad76a80b-2d5c-4e0b-b375-64e520137036", 100); // High profile
            videoStream = AddStream(t);
            Com.Release(ref t);

            t = VideoType(NV12);
            Com.Check(Com.MFCreateAttributes(out enc, 3));
            Com.Set(enc, "1c0608e9-370c-4710-8a58-cb6181c42423", 3);        // constant quality
            Com.Set(enc, "fcbf57a3-7ea5-4b0c-9644-69b40c39c391", 70);
            Com.Set(enc, "95f31b26-95a4-41aa-9303-246a7fc6eef1", fps * 2);  // key frame spacing
            // An encoder that refuses these settings still records, at the bit rate set above.
            if (Com.Try(writer, 4, (IntPtr)videoStream, t, enc) < 0) Com.Call(writer, 4, (IntPtr)videoStream, t, IntPtr.Zero);
            Com.Release(ref enc);

            Guid iid = new Guid("545b3a48-3283-4f62-866f-a62d8f598f9f");
            Com.Check(Com.MFCreateVideoSampleAllocatorEx(ref iid, out allocator));
            Com.Call(allocator, 3, manager);
            Com.Check(Com.MFCreateAttributes(out a, 1));
            Com.Set(a, "eacf97ad-065c-4408-bee3-fdcbfd128be2", 0x20 | 0x400 | 0x80); // render target + video encoder + shader output
            if (Com.Try(allocator, 7, (IntPtr)4, (IntPtr)16, a, t) < 0)
            {
                cannotShade = true;
                Com.Set(a, "eacf97ad-065c-4408-bee3-fdcbfd128be2", 0x20 | 0x400);
                Com.Call(allocator, 7, (IntPtr)4, (IntPtr)16, a, t);
            }
            Com.Release(ref a); Com.Release(ref t);

            if (audio)
            {
                t = AudioType(Aac); Com.Set(t, "1aab75c8-cfef-451c-ab95-ac034b8e1731", 24000);
                audioStream = AddStream(t); Com.Release(ref t);
                t = AudioType(Pcm); Com.Set(t, "1aab75c8-cfef-451c-ab95-ac034b8e1731", 192000); Com.Set(t, "322de230-9eeb-43bd-ab7a-ff412251541d", 4);
                Com.Call(writer, 4, (IntPtr)audioStream, t, IntPtr.Zero); Com.Release(ref t);
            }
            Com.Call(writer, 5);
        }

        int AddStream(IntPtr type) { int i; Com.Call(writer, 3, type, (IntPtr)(&i)); return i; }

        IntPtr VideoType(string sub)
        {
            IntPtr t; Com.Check(Com.MFCreateMediaType(out t));
            Com.Set(t, Major, Video); Com.Set(t, Sub, sub);
            Com.Set(t, "1652c33d-d6b2-4012-b834-72030849a37d", Width, Height);
            Com.Set(t, "c459a2e8-3d2c-4e44-b132-fee5156c7bb0", fps, 1);
            Com.Set(t, "c6376a1e-8d0a-4027-be45-6d9a0ad39bb6", 1, 1);
            Com.Set(t, "e2724bb8-e676-4806-b4b2-a8d6efb44ccd", 2);  // progressive
            Com.Set(t, "3e23d450-2c75-4d25-a00e-b91670d12327", 1);  // BT.709 matrix
            Com.Set(t, "dbfbe4d7-0740-4ee0-8192-850ab0e21935", 2);  // BT.709 primaries
            Com.Set(t, "5fb0fce9-be5c-4935-a811-ec838f8eed93", 5);  // BT.709 transfer
            Com.Set(t, "c21b8ee5-b956-4071-8daf-325edf5cab11", 2);  // 16-235
            return t;
        }

        static IntPtr AudioType(string sub)
        {
            IntPtr t; Com.Check(Com.MFCreateMediaType(out t));
            Com.Set(t, Major, Audio); Com.Set(t, Sub, sub);
            Com.Set(t, "37e48bf5-645e-4c5b-89de-ada9e29b696a", 2);
            Com.Set(t, "5faeeae7-0290-4c31-9e8a-c534f68d9dba", 48000);
            Com.Set(t, "f2deb57f-40fa-4764-aa33-ed4f2d1ff669", 16);
            return t;
        }

        /// The part of the captured picture inside the window's frame (no title bar or borders).
        Native.RECT Source(Windows.Graphics.SizeInt32 size)
        {
            Native.RECT c = Native.ClientInCapture(hwnd);
            c.L = Math.Max(0, c.L); c.T = Math.Max(0, c.T); c.R = Math.Min(size.Width, c.R); c.B = Math.Min(size.Height, c.B);
            if (c.R - c.L < 16 || c.B - c.T < 16) c = new Native.RECT { R = size.Width, B = size.Height };
            return c;
        }

        /// Takes the newest captured frame, if any, and makes it the current picture unless it is identical to it.
        /// "ending" is told the frame's clock time (100 ns) first, to finish the picture it replaces.
        ///
        /// Windows delivers a frame when the window redraws, even if the redraw changes nothing. Comparing costs
        /// about half as much as encoding, so normally only one frame in 16 is compared with the one before it.
        /// Once a duplicate turns up, every frame is, until 16 in a row were different. The graphics chip answers
        /// while we wait for the next frame, so a compared frame is settled then. A frame that was not compared
        /// counts as changed: nothing that really changed is ever left out.
        public bool TakeFrame(Action<long> ending)
        {
            Settle(ending);
            Direct3D11CaptureFrame frame = null, next;
            while ((next = pool.TryGetNextFrame()) != null) { if (frame != null) frame.Dispose(); frame = next; }
            if (frame == null) return false;
            Windows.Graphics.SizeInt32 size = frame.ContentSize;
            bool tooBig = size.Width > poolSize.Width || size.Height > poolSize.Height;
            if (tooBig || size.Width < 1 || size.Height < 1)
            {
                frame.Dispose();
                if (tooBig)
                {
                    // Bigger than any buffer so far: skip this cut-off frame and get larger buffers.
                    poolSize.Width = Math.Max(size.Width, poolSize.Width); poolSize.Height = Math.Max(size.Height, poolSize.Height);
                    Drop(ref previous);
                    DropProcessor();
                    pool.Recreate(rtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, poolSize);
                }
                return false;
            }
            waiting = frame; waitingSrc = Source(size); waitingTime = frame.SystemRelativeTime.Ticks;
            bool check = !cannotCompare && (++sinceCheck >= CheckEvery || checksLeft > 0);
            if (check && previous != null && waitingSrc.Equals(previousSrc))
            {
                try { Compare(waitingSrc); sinceCheck = 0; return true; }
                catch (Exception) { cannotCompare = true; }
            }
            return Use(ending);
        }

        /// Clock time of a frame whose comparison is still running, or -1.
        public long WaitingTime { get { return waiting != null ? waitingTime : -1; } }

        /// Finishes a running comparison.
        public void Settle(Action<long> ending)
        {
            if (waiting == null) return;
            bool changed = ReadVerdict();
            checksLeft = changed ? checksLeft - 1 : CheckEvery;
            if (changed) { Use(ending); return; }
            // Redrawing the same picture is as calm as it gets: no need to look at it 60 times a second.
            if (changesKnown && waitingTime - lastBig > CalmDown) SetRate(fps / 2);
            Keep();
        }

        /// Makes the waiting frame the current picture.
        bool Use(Action<long> ending)
        {
            ChooseRate();
            IntPtr sample = Convert(waiting, waitingSrc);
            if (sample != IntPtr.Zero)
            {
                if (ending != null) ending(waitingTime);
                Com.Release(ref last);
                last = sample; lastSent = false;
                Keep();
                return true;
            }
            // The encoder is stuck. This picture is lost, so nothing may be compared with it.
            Drop(ref waiting); Drop(ref previous);
            return false;
        }

        void SetRate(int perSecond)
        {
            if (rate == perSecond) return;
            rate = perSecond;
            try { session.MinUpdateInterval = TimeSpan.FromSeconds(0.9 / rate); } catch (Exception) { } // Windows 11 24H2
        }

        /// Full rate while a big part of the window changes, half of it once only small things have moved for a second.
        void ChooseRate()
        {
            if (!changesKnown || rate == fps && waitingTime - lastBig < Recheck) return;
            double changed = 0;
            IReadOnlyList<Windows.Graphics.RectInt32> areas = waiting.DirtyRegions;
            for (int i = 0; i < areas.Count; i++) changed += (double)areas[i].Width * areas[i].Height;
            if (changed >= BigChange * (waitingSrc.R - waitingSrc.L) * (waitingSrc.B - waitingSrc.T)) { lastBig = waitingTime; SetRate(fps); }
            else if (waitingTime - lastBig > CalmDown) SetRate(fps / 2);
        }

        /// Keeps the waiting frame only if the next one will be compared with it.
        void Keep()
        {
            Drop(ref previous);
            previous = waiting; previousSrc = waitingSrc; waiting = null;
            if (checksLeft <= 0 && sinceCheck < CheckEvery - 1) Drop(ref previous);
        }

        static void Drop(ref Direct3D11CaptureFrame f) { if (f != null) { f.Dispose(); f = null; } }

        const string CompareShader = @"
            Texture2D<float4> A : register(t0); Texture2D<float4> B : register(t1);
            globallycoherent RWByteAddressBuffer Changed : register(u0);
            cbuffer Area : register(b0) { uint4 area; };
            [numthreads(16, 16, 1)] void main(uint3 i : SV_DispatchThreadID)
            {
                if (Changed.Load(0) != 0 || any(i.xy >= area.zw)) return;
                int3 p = int3(i.xy + area.xy, 0);
                if (any(A.Load(p) != B.Load(p))) Changed.Store(0, 1);
            }";

        /// Starts comparing the waiting frame with the previous one, pixel by pixel, on the graphics chip.
        void Compare(Native.RECT src)
        {
            if (shader == IntPtr.Zero) CreateComparer();
            int* zero = stackalloc int[4]; zero[0] = zero[1] = zero[2] = zero[3] = 0;
            Com.Try(context, 51, verdictView, (IntPtr)zero);
            long* map = stackalloc long[2];
            Com.Call(context, 14, area, IntPtr.Zero, (IntPtr)4, IntPtr.Zero, (IntPtr)map);
            int* a = (int*)map[0]; a[0] = src.L; a[1] = src.T; a[2] = src.R - src.L; a[3] = src.B - src.T;
            Com.Try(context, 15, area, IntPtr.Zero);

            IntPtr* views = stackalloc IntPtr[2]; views[0] = Picture(waiting); views[1] = Picture(previous);
            IntPtr constants = area, output = verdictView;
            Com.Try(context, 67, IntPtr.Zero, (IntPtr)2, (IntPtr)views);
            Com.Try(context, 68, IntPtr.Zero, (IntPtr)1, (IntPtr)(&output), IntPtr.Zero);
            Com.Try(context, 69, shader, IntPtr.Zero, IntPtr.Zero);
            Com.Try(context, 71, IntPtr.Zero, (IntPtr)1, (IntPtr)(&constants));
            Com.Try(context, 41, (IntPtr)((src.R - src.L + 15) / 16), (IntPtr)((src.B - src.T + 15) / 16), (IntPtr)1);
            views[0] = views[1] = output = IntPtr.Zero;
            Com.Try(context, 67, IntPtr.Zero, (IntPtr)2, (IntPtr)views);
            Com.Try(context, 68, IntPtr.Zero, (IntPtr)1, (IntPtr)(&output), IntPtr.Zero);
            Com.Try(context, 47, answer, verdict);
            Com.Try(context, 111); // start now
        }

        bool ReadVerdict()
        {
            long* map = stackalloc long[2];
            Com.Call(context, 14, answer, IntPtr.Zero, (IntPtr)1, IntPtr.Zero, (IntPtr)map);
            bool changed = *(int*)map[0] != 0;
            Com.Try(context, 15, answer, IntPtr.Zero);
            return changed;
        }

        void CreateComparer()
        {
            IntPtr view, made = Compile(CompareShader);
            area = Buffer16(2, 4, 0x10000, 0);          // written by us
            verdict = Buffer16(0, 0x80, 0, 0x20);       // written by the shader
            answer = Buffer16(3, 0, 0x20000, 0);        // read by us
            int* d = stackalloc int[6]; d[0] = 39; d[1] = 1; d[2] = 0; d[3] = 4; d[4] = 1; d[5] = 0;
            Com.Call(device, 8, verdict, (IntPtr)d, (IntPtr)(&view));
            verdictView = view; shader = made;
        }

        IntPtr Compile(string source)
        {
            IntPtr code, errors, made;
            Com.Check(Com.D3DCompile(source, (IntPtr)source.Length, null, IntPtr.Zero, IntPtr.Zero, "main", "cs_5_0", 1 << 15, 0, out code, out errors));
            Com.Release(ref errors);
            try { Com.Call(device, 18, Com.BlobData(code), Com.BlobSize(code), IntPtr.Zero, (IntPtr)(&made)); }
            finally { Com.Release(ref code); }
            return made;
        }

        IntPtr Buffer16(int usage, int bind, int cpu, int misc)
        {
            int* d = stackalloc int[6]; d[0] = 16; d[1] = usage; d[2] = bind; d[3] = cpu; d[4] = misc; d[5] = 0;
            IntPtr b; Com.Call(device, 3, (IntPtr)d, IntPtr.Zero, (IntPtr)(&b));
            return b;
        }

        IntPtr Picture(Direct3D11CaptureFrame frame)
        {
            IntPtr t = Texture(frame), view;
            try { if (!pictures.TryGetValue(t, out view)) { Com.Call(device, 7, t, IntPtr.Zero, (IntPtr)(&view)); pictures[t] = view; } }
            finally { Com.Release(ref t); }
            return view;
        }

        static IntPtr Texture(Direct3D11CaptureFrame frame)
        {
            Guid tex = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            IntPtr texture = IntPtr.Zero;
            IDirect3DSurface surface = frame.Surface;
            IntPtr unk = Marshal.GetIUnknownForObject(surface), access = Com.Query(unk, "A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
            int got = Com.Try(access, 3, (IntPtr)(&tex), (IntPtr)(&texture));
            Com.Release(ref access); Com.Release(ref unk);
            Marshal.ReleaseComObject(surface);
            Com.Check(got);
            return texture;
        }

        // Full-range RGB to BT.709 16-235: brightness for every pixel, colour for every block of 2 x 2.
        const string PaintShader = @"
            Texture2D<float4> A : register(t0);
            RWTexture2DArray<unorm float> Luma : register(u0); RWTexture2DArray<unorm float2> Chroma : register(u1);
            cbuffer Area : register(b0) { uint4 area; };
            float Y(float3 c) { return dot(c, float3(0.182586, 0.614231, 0.062007)) + 0.062745; }
            [numthreads(8, 8, 1)] void main(uint3 i : SV_DispatchThreadID)
            {
                uint2 o = i.xy * 2;
                if (any(o >= area.zw)) return;
                int3 p = int3(o + area.xy, 0);
                float3 a = A.Load(p).rgb, b = A.Load(p + int3(1, 0, 0)).rgb, c = A.Load(p + int3(0, 1, 0)).rgb, d = A.Load(p + int3(1, 1, 0)).rgb;
                Luma[uint3(o, 0)] = Y(a); Luma[uint3(o + uint2(1, 0), 0)] = Y(b);
                Luma[uint3(o + uint2(0, 1), 0)] = Y(c); Luma[uint3(o + uint2(1, 1), 0)] = Y(d);
                float3 m = (a + b + c + d) / 4;
                Chroma[uint3(i.xy, 0)] = float2(dot(m, float3(-0.100644, -0.338572, 0.439216)), dot(m, float3(0.439216, -0.398942, -0.040274))) + 0.501961;
            }";

        /// Converts the colours with a small shader, which costs the processor less than the video
        /// processor does. Only for a window that still has the video's size: it cannot scale.
        void Shade(Direct3D11CaptureFrame frame, Native.RECT src, IntPtr output, int slice, IntPtr key)
        {
            if (painter == IntPtr.Zero) { corner = Buffer16(2, 4, 0x10000, 0); painter = Compile(PaintShader); }
            if (!src.Equals(lastCorner))
            {
                long* map = stackalloc long[2];
                Com.Call(context, 14, corner, IntPtr.Zero, (IntPtr)4, IntPtr.Zero, (IntPtr)map);
                int* a = (int*)map[0]; a[0] = src.L; a[1] = src.T; a[2] = Width; a[3] = Height;
                Com.Try(context, 15, corner, IntPtr.Zero);
                lastCorner = src;
            }
            IntPtr[] views;
            if (!planes.TryGetValue(key, out views))
            {
                views = new IntPtr[2]; IntPtr v;
                int* d = stackalloc int[6]; d[1] = 5; d[2] = 0; d[3] = slice; d[4] = 1; d[5] = 0;
                d[0] = 61; Com.Call(device, 8, output, (IntPtr)d, (IntPtr)(&v)); views[0] = v;
                d[0] = 49;
                try { Com.Call(device, 8, output, (IntPtr)d, (IntPtr)(&v)); }
                catch { Marshal.Release(views[0]); throw; }
                views[1] = v;
                planes[key] = views;
            }
            IntPtr input = Picture(frame), constants = corner;
            IntPtr* o = stackalloc IntPtr[2]; o[0] = views[0]; o[1] = views[1];
            Com.Try(context, 67, IntPtr.Zero, (IntPtr)1, (IntPtr)(&input));
            Com.Try(context, 68, IntPtr.Zero, (IntPtr)2, (IntPtr)o, IntPtr.Zero);
            Com.Try(context, 69, painter, IntPtr.Zero, IntPtr.Zero);
            Com.Try(context, 71, IntPtr.Zero, (IntPtr)1, (IntPtr)(&constants));
            Com.Try(context, 41, (IntPtr)((Width + 15) / 16), (IntPtr)((Height + 15) / 16), (IntPtr)1);
            input = o[0] = o[1] = IntPtr.Zero;
            Com.Try(context, 67, IntPtr.Zero, (IntPtr)1, (IntPtr)(&input));
            Com.Try(context, 68, IntPtr.Zero, (IntPtr)2, (IntPtr)o, IntPtr.Zero);
        }

        IntPtr Convert(Direct3D11CaptureFrame frame, Native.RECT src)
        {
            IntPtr sample = IntPtr.Zero, buffer = IntPtr.Zero, dxgi = IntPtr.Zero, output = IntPtr.Zero, input = IntPtr.Zero;
            for (int i = 0; ; i++) // all buffers busy means the encoder is briefly behind
            {
                int hr = Com.Try(allocator, 6, (IntPtr)(&sample));
                if (hr == AllocatorEmpty && i < 500) { Thread.Sleep(4); continue; }
                if (hr == AllocatorEmpty) return IntPtr.Zero;
                Com.Check(hr);
                break;
            }
            try
            {
                Guid tex = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Com.Call(sample, 40, IntPtr.Zero, (IntPtr)(&buffer));
                dxgi = Com.Query(buffer, "e7174cfa-1c9e-48b1-8866-626226bfc258");
                Com.Call(dxgi, 3, (IntPtr)(&tex), (IntPtr)(&output));
                int slice = 0; Com.Call(dxgi, 4, (IntPtr)(&slice));

                IntPtr key = (IntPtr)((long)output + slice); // texture arrays share one pointer
                if (!cannotShade && (src.R - src.L & ~1) == Width && (src.B - src.T & ~1) == Height)
                {
                    try
                    {
                        Shade(frame, src, output, slice, key);
                        Com.Call(buffer, 6, (IntPtr)(Width * Height * 3 / 2));
                        return sample;
                    }
                    catch (Exception) { cannotShade = true; }
                }

                if (processor == IntPtr.Zero) CreateProcessor();
                input = Texture(frame);

                IntPtr inView, outView;
                if (!inViews.TryGetValue(input, out inView))
                {
                    var d = new InView { Dimension = 1 };
                    Com.Call(videoDevice, 8, input, enumerator, (IntPtr)(&d), (IntPtr)(&inView));
                    inViews[input] = inView;
                }
                if (!outViews.TryGetValue(key, out outView))
                {
                    var d = new OutView { Dimension = 2, Slice = slice, Count = 1 };
                    Com.Call(videoDevice, 9, output, enumerator, (IntPtr)(&d), (IntPtr)(&outView));
                    outViews[key] = outView;
                }

                // Mid-resize the buffer can be a little smaller than the window it is meant to hold.
                int* desc = stackalloc int[11];
                Com.Try(input, 10, (IntPtr)desc);
                src.R = Math.Min(src.R, desc[0]); src.B = Math.Min(src.B, desc[1]);
                Aim(src);
                var b = new Blit { Enable = 1, Input = inView };
                Com.Call(videoContext, 53, processor, outView, IntPtr.Zero, (IntPtr)1, (IntPtr)(&b));
                Com.Call(buffer, 6, (IntPtr)(Width * Height * 3 / 2));
                return sample;
            }
            catch { Com.Release(ref sample); throw; }
            finally { Com.Release(ref input); Com.Release(ref output); Com.Release(ref dxgi); Com.Release(ref buffer); }
        }

        void CreateProcessor()
        {
            var c = new Content { InN = fps, InD = 1, OutN = fps, OutD = 1, InW = poolSize.Width, InH = poolSize.Height, OutW = Width, OutH = Height, Usage = 1 };
            fixed (IntPtr* e = &enumerator) Com.Call(videoDevice, 10, (IntPtr)(&c), (IntPtr)e);
            fixed (IntPtr* p = &processor) Com.Call(videoDevice, 4, enumerator, IntPtr.Zero, (IntPtr)p);
            int rgb = 0, yuv = (1 << 2) | (1 << 4); // full-range RGB in, BT.709 16-235 out
            var black = new Color { Y = 16 / 255f, Cb = 0.5f, Cr = 0.5f, A = 1 };
            Com.Try(videoContext, 28, processor, IntPtr.Zero, (IntPtr)(&rgb));
            Com.Try(videoContext, 15, processor, (IntPtr)(&yuv));
            Com.Try(videoContext, 14, processor, (IntPtr)1, (IntPtr)(&black));
            Com.Try(videoContext, 37, processor, IntPtr.Zero, IntPtr.Zero); // no driver "enhancements"
            lastSrc = lastDst = new Native.RECT();
        }

        /// Fits the window into the video, keeping its shape if it was resized.
        void Aim(Native.RECT src)
        {
            int w = Math.Max(2, src.R - src.L), h = Math.Max(2, src.B - src.T);
            if ((w & ~1) == Width && (h & ~1) == Height) { src.R = src.L + Width; src.B = src.T + Height; w = Width; h = Height; }
            double k = Math.Min(Width / (double)w, Height / (double)h);
            int dw = Math.Min(Width, (int)Math.Round(w * k / 2) * 2), dh = Math.Min(Height, (int)Math.Round(h * k / 2) * 2);
            int x = (Width - dw) / 2 & ~1, y = (Height - dh) / 2 & ~1;
            var dst = new Native.RECT { L = x, T = y, R = x + Math.Max(2, dw), B = y + Math.Max(2, dh) };
            if (src.Equals(lastSrc) && dst.Equals(lastDst)) return;
            Com.Try(videoContext, 30, processor, IntPtr.Zero, (IntPtr)1, (IntPtr)(&src));
            Com.Try(videoContext, 31, processor, IntPtr.Zero, (IntPtr)1, (IntPtr)(&dst));
            lastSrc = src; lastDst = dst;
        }

        /// Encodes the picture on screen from "from" to "to" (100 ns). MP4 stores how long each
        /// picture lasts, so a picture is only sent once its end is known.
        public void WriteFrame(long from, long to)
        {
            IntPtr s, b = IntPtr.Zero;
            if (lastSent) // a repeat: the encoder may still be reading the original sample
            {
                Com.Check(Com.MFCreateSample(out s));
                Com.Call(last, 40, IntPtr.Zero, (IntPtr)(&b));
                Com.Call(s, 42, b);
                // The repeat only borrows the picture. Holding on to the original keeps its memory from being reused too early.
                Com.SetObject(s, "5d1f0c6e-3b52-4c0e-9a57-7e2b8f64c1d3", last);
            }
            else { s = last; Marshal.AddRef(s); }
            try
            {
                Com.Call(s, 36, (IntPtr)from);
                Com.Call(s, 38, (IntPtr)(to - from));
                Com.Call(writer, 6, (IntPtr)videoStream, s);
                lastSent = true;
            }
            finally { Com.Release(ref b); Com.Release(ref s); }
        }

        public void WriteAudio(byte[] pcm, int bytes, long firstFrame)
        {
            IntPtr s, b, data = IntPtr.Zero;
            Com.Check(Com.MFCreateMemoryBuffer(bytes, out b));
            Com.Check(Com.MFCreateSample(out s));
            try
            {
                Com.Call(b, 3, (IntPtr)(&data), IntPtr.Zero, IntPtr.Zero);
                Marshal.Copy(pcm, 0, data, bytes);
                Com.Call(b, 4);
                Com.Call(b, 6, (IntPtr)bytes);
                Com.Call(s, 42, b);
                Com.Call(s, 36, (IntPtr)(firstFrame * 10000000L / 48000));
                Com.Call(s, 38, (IntPtr)(bytes / 4 * 10000000L / 48000));
                Com.Call(writer, 6, (IntPtr)audioStream, s);
            }
            finally { Com.Release(ref b); Com.Release(ref s); }
        }

        public void Finish() { StopCapture(); Com.Call(writer, 11); }

        void StopCapture()
        {
            Drop(ref previous); Drop(ref waiting);
            if (session != null) { session.Dispose(); session = null; }
            if (pool != null) { pool.Dispose(); pool = null; }
        }

        void DropProcessor()
        {
            foreach (IntPtr v in inViews.Values) Marshal.Release(v);
            foreach (IntPtr v in outViews.Values) Marshal.Release(v);
            foreach (IntPtr v in pictures.Values) Marshal.Release(v);
            foreach (IntPtr[] p in planes.Values) foreach (IntPtr v in p) Marshal.Release(v);
            inViews.Clear(); outViews.Clear(); pictures.Clear(); planes.Clear();
            Com.Release(ref processor); Com.Release(ref enumerator);
        }

        public void Dispose()
        {
            StopCapture();
            DropProcessor();
            Com.Release(ref shader); Com.Release(ref area); Com.Release(ref verdict); Com.Release(ref verdictView); Com.Release(ref answer);
            Com.Release(ref painter); Com.Release(ref corner);
            Com.Release(ref last); Com.Release(ref writer); Com.Release(ref allocator); Com.Release(ref manager);
            Com.Release(ref videoContext); Com.Release(ref videoDevice); Com.Release(ref context); Com.Release(ref device);
            if (item != null) { Marshal.ReleaseComObject(item); item = null; }
            if (rtDevice != null) { rtDevice.Dispose(); rtDevice = null; }
            GC.Collect(); GC.WaitForPendingFinalizers(); // let go of remaining Windows objects now, not eventually
        }
    }
}
