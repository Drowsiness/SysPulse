using System.Runtime.InteropServices;

namespace SysPulse.Sensors;

/// <summary>DXGI 适配器：用于把 LUID 映射成显卡名字，并区分独显 / 核显 / 软件渲染。</summary>
internal static class DxgiAdapters
{
    public sealed record AdapterInfo(int Index, string Name, uint VendorId, uint DeviceId,
        ulong DedicatedVideoMemory, ulong Luid, uint Flags, bool IsSoftware, bool IsDiscrete);

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public LUID AdapterLuid;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid r, uint s, IntPtr d);
        [PreserveSig] int SetPrivateDataInterface(ref Guid r, IntPtr i);
        [PreserveSig] int GetPrivateData(ref Guid r, ref uint s, IntPtr d);
        [PreserveSig] int GetParent(ref Guid r, out IntPtr p);
        [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr hwnd, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr hwnd);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr desc, out IntPtr sc);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint index, out IntPtr adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid r, uint s, IntPtr d);
        [PreserveSig] int SetPrivateDataInterface(ref Guid r, IntPtr i);
        [PreserveSig] int GetPrivateData(ref Guid r, ref uint s, IntPtr d);
        [PreserveSig] int GetParent(ref Guid r, out IntPtr p);
        [PreserveSig] int EnumOutputs(uint index, out IntPtr o);
        [PreserveSig] int GetDesc(out DXGI_ADAPTER_DESC1 d);
        [PreserveSig] int CheckInterfaceSupport(ref Guid r, out long v);
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 d);
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    private static List<AdapterInfo>? _cache;

    public static IReadOnlyList<AdapterInfo> Enumerate(bool refresh = false)
    {
        if (_cache != null && !refresh)
            return _cache;

        var list = new List<AdapterInfo>();
        Guid iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref iid, out IntPtr factoryPtr) != 0)
            return _cache = list;

        var factory = (IDXGIFactory1)Marshal.GetObjectForIUnknown(factoryPtr);
        try
        {
            for (uint i = 0; i < 16; i++)
            {
                if (factory.EnumAdapters1(i, out IntPtr adapterPtr) != 0)
                    break;
                try
                {
                    var adapter = (IDXGIAdapter1)Marshal.GetObjectForIUnknown(adapterPtr);
                    if (adapter.GetDesc1(out var d) == 0)
                    {
                        bool software = (d.Flags & 0x2) != 0 || d.VendorId == 0x1414;
                        bool discrete = !software && ((d.VendorId == 0x10DE && d.DedicatedVideoMemory > 512UL * 1024 * 1024)
                                                     || (d.VendorId == 0x1002 && d.DedicatedVideoMemory > 512UL * 1024 * 1024));
                        list.Add(new AdapterInfo((int)i, (d.Description ?? "").TrimEnd('\0'), d.VendorId, d.DeviceId,
                            (ulong)d.DedicatedVideoMemory, ((ulong)(uint)d.AdapterLuid.High << 32) | d.AdapterLuid.Low,
                            d.Flags, software, discrete));
                    }
                }
                finally
                {
                    Marshal.Release(adapterPtr);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
            Marshal.Release(factoryPtr);
        }

        return _cache = list;
    }
}
