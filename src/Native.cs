// Chamadas nativas do Windows: PDH (contadores de desempenho), DXGI (nomes das GPUs),
// Core Audio (volume e nível) e janelas da área de trabalho (WorkerW).
// C# 5 (compilador csc do .NET Framework que já vem no Windows).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace JarvisDesktop
{
    static class Win
    {
        public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        // --- quadro entregue direto ao compositor (janela "layered" filha da área de trabalho)
        [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, IntPtr pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint key, ref BLENDFUNCTION blend, uint flags);

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- PDH
    class Pdh : IDisposable
    {
        [StructLayout(LayoutKind.Explicit)]
        struct FMT { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out FMT v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);

        const uint FMT_DOUBLE = 0x200, FMT_NOCAP100 = 0x8000;
        IntPtr q;
        public Pdh() { PdhOpenQuery(null, IntPtr.Zero, out q); }

        public IntPtr Add(string path)
        {
            IntPtr c;
            return PdhAddEnglishCounter(q, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
        }
        public void Collect() { PdhCollectQueryData(q); }

        public double Value(IntPtr c)
        {
            if (c == IntPtr.Zero) return 0;
            FMT v;
            if (PdhGetFormattedCounterValue(c, FMT_DOUBLE | FMT_NOCAP100, IntPtr.Zero, out v) != 0) return 0;
            return (v.Status == 0 || v.Status == 1) ? v.Value : 0;
        }

        IntPtr buf = IntPtr.Zero; uint bufSize = 0;
        public Dictionary<string, double> Array(IntPtr c)
        {
            var d = new Dictionary<string, double>();
            if (c == IntPtr.Zero) return d;
            uint size = 0, count;
            int r = PdhGetFormattedCounterArray(c, FMT_DOUBLE | FMT_NOCAP100, ref size, out count, IntPtr.Zero);
            if (size == 0) return d;
            if (size > bufSize) { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); bufSize = size * 2; buf = Marshal.AllocHGlobal((int)bufSize); }
            size = bufSize;
            r = PdhGetFormattedCounterArray(c, FMT_DOUBLE | FMT_NOCAP100, ref size, out count, buf);
            if (r != 0) return d;
            for (int i = 0; i < count; i++)
            {
                IntPtr item = new IntPtr(buf.ToInt64() + i * 24);
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                uint st = (uint)Marshal.ReadInt32(item, 8);
                double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                if (name == null || (st != 0 && st != 1)) continue;
                double old;
                if (d.TryGetValue(name, out old)) d[name] = old + val; else d[name] = val;
            }
            return d;
        }

        public void Dispose()
        {
            if (q != IntPtr.Zero) PdhCloseQuery(q);
            if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            q = IntPtr.Zero; buf = IntPtr.Zero;
        }
    }

    // ---------------------------------------------------------------- DXGI (nome e LUID de cada GPU)
    class GpuAdapter { public string Name; public string Luid; public List<string> Luids = new List<string>(); public ulong DedicatedBytes; public ulong SharedBytes; public bool Integrated; }

    static class Dxgi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DESC1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow; public int LuidHigh; public uint Flags;
        }
        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
            [PreserveSig] int EnumAdapters1(uint i, out IDXGIAdapter1 a);
            [PreserveSig] bool IsCurrent();
        }
        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
            [PreserveSig] int GetDesc1(out DESC1 d);
        }
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 f);

        public static List<GpuAdapter> List()
        {
            var list = new List<GpuAdapter>();
            try
            {
                Guid iid = typeof(IDXGIFactory1).GUID;
                IDXGIFactory1 f;
                if (CreateDXGIFactory1(ref iid, out f) != 0) return list;
                for (uint i = 0; i < 8; i++)
                {
                    IDXGIAdapter1 a;
                    if (f.EnumAdapters1(i, out a) != 0) break;
                    DESC1 d;
                    if (a.GetDesc1(out d) == 0 && (d.Flags & 2) == 0) // 2 = adaptador por software
                    {
                        string luid = string.Format("luid_0x{0:X8}_0x{1:X8}", d.LuidHigh, d.LuidLow);
                        // a mesma placa pode aparecer com mais de um LUID: junta pelo nome
                        GpuAdapter same = null;
                        foreach (var x in list) if (x.Name == d.Description.Trim()) same = x;
                        if (same != null) { if (!same.Luids.Contains(luid)) same.Luids.Add(luid); }
                        else list.Add(new GpuAdapter
                        {
                            Name = d.Description.Trim(), Luid = luid,
                            DedicatedBytes = d.DedicatedVideoMemory.ToUInt64(), SharedBytes = d.SharedSystemMemory.ToUInt64(),
                            Integrated = d.VendorId == 0x8086 || d.DedicatedVideoMemory.ToUInt64() < 512UL * 1024 * 1024
                        });
                        if (same == null) list[list.Count - 1].Luids.Add(luid);
                    }
                    Marshal.ReleaseComObject(a);
                }
                Marshal.ReleaseComObject(f);
            }
            catch { }
            return list;
        }
    }

    // ---------------------------------------------------------------- Core Audio
    static class CoreAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCls { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints();
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore ps);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(); void GetAt();
            [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(); void UnregisterControlChangeNotify(); void GetChannelCount();
            void SetMasterVolumeLevel(); void SetMasterVolumeLevelScalar(); void GetMasterVolumeLevel();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            void SetChannelVolumeLevel(); void SetChannelVolumeLevelScalar(); void GetChannelVolumeLevel(); void GetChannelVolumeLevelScalar();
            void SetMute();
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float v); }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);

        public class Endpoint
        {
            public string Id, Name;
            internal IAudioEndpointVolume Vol;
            internal IAudioMeterInformation Meter;
            public float Volume() { float v = 0; try { if (Vol != null) Vol.GetMasterVolumeLevelScalar(out v); } catch { } return v; }
            public bool Muted() { bool m = false; try { if (Vol != null) Vol.GetMute(out m); } catch { } return m; }
            public float Peak() { float v = 0; try { if (Meter != null) Meter.GetPeakValue(out v); } catch { } return v; }
            public void Release()
            {
                try { if (Vol != null) Marshal.ReleaseComObject(Vol); if (Meter != null) Marshal.ReleaseComObject(Meter); } catch { }
                Vol = null; Meter = null;
            }
        }

        static IMMDeviceEnumerator en;

        /// flow: 0 = saída (alto-falante/fone), 1 = entrada (microfone)
        public static string DefaultId(int flow)
        {
            try
            {
                if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCls();
                IMMDevice d;
                if (en.GetDefaultAudioEndpoint(flow, 1, out d) != 0) return null;
                string id; d.GetId(out id);
                Marshal.ReleaseComObject(d);
                return id;
            }
            catch { return null; }
        }

        public static Endpoint Open(int flow)
        {
            try
            {
                if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCls();
                IMMDevice d;
                if (en.GetDefaultAudioEndpoint(flow, 1, out d) != 0) return null;
                var ep = new Endpoint();
                d.GetId(out ep.Id);
                IPropertyStore ps;
                if (d.OpenPropertyStore(0, out ps) == 0)
                {
                    var k = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                    PROPVARIANT v;
                    if (ps.GetValue(ref k, out v) == 0)
                    {
                        if (v.vt == 31) ep.Name = Marshal.PtrToStringUni(v.p);
                        PropVariantClear(ref v);
                    }
                    Marshal.ReleaseComObject(ps);
                }
                object o;
                Guid g1 = typeof(IAudioEndpointVolume).GUID;
                if (d.Activate(ref g1, 23, IntPtr.Zero, out o) == 0) ep.Vol = (IAudioEndpointVolume)o;
                Guid g2 = typeof(IAudioMeterInformation).GUID;
                if (d.Activate(ref g2, 23, IntPtr.Zero, out o) == 0) ep.Meter = (IAudioMeterInformation)o;
                Marshal.ReleaseComObject(d);
                return ep;
            }
            catch { return null; }
        }
    }
}
