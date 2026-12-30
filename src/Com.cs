using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace WindowRecorder
{
    /// Calls Direct3D / Media Foundation methods by their slot number (x64), which avoids
    /// declaring hundreds of unused interface members and keeps object lifetimes explicit.
    static unsafe class Com
    {
        delegate int D0(IntPtr t);
        delegate int D1(IntPtr t, IntPtr a);
        delegate int D2(IntPtr t, IntPtr a, IntPtr b);
        delegate int D3(IntPtr t, IntPtr a, IntPtr b, IntPtr c);
        delegate int D4(IntPtr t, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
        delegate int D5(IntPtr t, IntPtr a, IntPtr b, IntPtr c, IntPtr d, IntPtr e);
        static readonly Type[] shapes = { typeof(D0), typeof(D1), typeof(D2), typeof(D3), typeof(D4), typeof(D5) };
        [ThreadStatic] static Dictionary<IntPtr, Delegate> cache;

        public static int Try(IntPtr o, int slot, params IntPtr[] a)
        {
            if (cache == null) cache = new Dictionary<IntPtr, Delegate>();
            IntPtr fn = (*(IntPtr**)o)[slot];
            Delegate d;
            if (!cache.TryGetValue(fn, out d)) cache[fn] = d = Marshal.GetDelegateForFunctionPointer(fn, shapes[a.Length]);
            switch (a.Length)
            {
                case 0: return ((D0)d)(o);
                case 1: return ((D1)d)(o, a[0]);
                case 2: return ((D2)d)(o, a[0], a[1]);
                case 3: return ((D3)d)(o, a[0], a[1], a[2]);
                case 4: return ((D4)d)(o, a[0], a[1], a[2], a[3]);
                default: return ((D5)d)(o, a[0], a[1], a[2], a[3], a[4]);
            }
        }

        public static void Call(IntPtr o, int slot, params IntPtr[] a) { int hr = Try(o, slot, a); if (hr < 0) throw new COMException("Graphics error 0x" + hr.ToString("X8") + " (" + slot + "/" + a.Length + ")", hr); }
        public static void Check(int hr) { if (hr < 0) throw new COMException("Graphics error 0x" + hr.ToString("X8"), hr); }

        public static IntPtr Query(IntPtr o, string iid)
        {
            Guid g = new Guid(iid); IntPtr r;
            Check(Marshal.QueryInterface(o, ref g, out r));
            return r;
        }

        // ID3DBlob returns pointers, not error codes
        delegate IntPtr Getter(IntPtr t);
        static IntPtr Get(IntPtr o, int slot) { return ((Getter)Marshal.GetDelegateForFunctionPointer((*(IntPtr**)o)[slot], typeof(Getter)))(o); }
        public static IntPtr BlobData(IntPtr blob) { return Get(blob, 3); }
        public static IntPtr BlobSize(IntPtr blob) { return Get(blob, 4); }

        public static void Release(ref IntPtr o) { if (o != IntPtr.Zero) { Marshal.Release(o); o = IntPtr.Zero; } }

        // IMFAttributes
        public static void Set(IntPtr attrs, string key, int v) { Guid k = new Guid(key); Call(attrs, 21, (IntPtr)(&k), (IntPtr)v); }
        public static void Set(IntPtr attrs, string key, int hi, int lo) { Guid k = new Guid(key); Call(attrs, 22, (IntPtr)(&k), (IntPtr)(((long)hi << 32) | (uint)lo)); }
        public static void Set(IntPtr attrs, string key, string guid) { Guid k = new Guid(key), v = new Guid(guid); Call(attrs, 24, (IntPtr)(&k), (IntPtr)(&v)); }
        public static void SetObject(IntPtr attrs, string key, IntPtr o) { Guid k = new Guid(key); Call(attrs, 27, (IntPtr)(&k), o); }

        [DllImport("d3d11.dll")] public static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, int n, int sdk, out IntPtr dev, IntPtr level, out IntPtr ctx);
        [DllImport("d3d11.dll")] public static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr dev);
        [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] public static extern int D3DCompile(string source, IntPtr length, string name, IntPtr defines, IntPtr include, string entry, string target, uint flags, uint flags2, out IntPtr code, out IntPtr errors);
        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IntPtr a, int n);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr t);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IntPtr s);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int size, out IntPtr b);
        [DllImport("mfplat.dll")] public static extern int MFCreateDXGIDeviceManager(out int token, out IntPtr m);
        [DllImport("mfplat.dll")] public static extern int MFCreateVideoSampleAllocatorEx(ref Guid iid, out IntPtr a);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IntPtr w);
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr hwnd, ref Guid iid);
        IntPtr CreateForMonitor(IntPtr monitor, ref Guid iid);
    }
}
