using System.Runtime.InteropServices;
using System.Text;

namespace SysPulse.Sensors;

/// <summary>NVIDIA NVML 封装：显卡占用率 / 温度 / 显存，不需要管理员权限。</summary>
internal sealed class Nvml : IDisposable
{
    public sealed class Device
    {
        public int Index;
        public string Name = "";
        public uint Temperature;
        public uint GpuUtilization;
        public uint MemoryUtilization;
        public uint GraphicsClockMHz;
        public ulong MemoryUsed;
        public ulong MemoryTotal;
        public string PciBusId = "";
    }

    private const string Dll = "nvml.dll";
    private bool _initialized;

    public List<Device> Devices { get; } = new();
    public bool Available => _initialized && Devices.Count > 0;
    public string? Error { get; private set; }

    [DllImport(Dll)] private static extern int nvmlInit_v2();
    [DllImport(Dll)] private static extern int nvmlShutdown();
    [DllImport(Dll)] private static extern int nvmlDeviceGetCount_v2(ref uint count);
    [DllImport(Dll)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
    [DllImport(Dll)] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temperature);
    [DllImport(Dll)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization utilization);
    [DllImport(Dll)] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out MemoryInfo memory);
    [DllImport(Dll)] private static extern int nvmlDeviceGetClockInfo(IntPtr device, uint type, out uint clock);
    [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int nvmlDeviceGetPciInfo_v3(IntPtr device, out PciInfo pci);

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { public uint Gpu; public uint Memory; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public ulong Total; public ulong Free; public ulong Used; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct PciInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string BusId;
        public uint Domain, Bus, Device, PciDeviceId, PciSubSystemId;
        public ulong Reserved0, Reserved1, Reserved2;
    }

    public void Open()
    {
        if (_initialized)
            return;
        try
        {
            int rc = nvmlInit_v2();
            if (rc != 0)
            {
                Error = $"nvmlInit_v2 = {rc}";
                return;
            }

            _initialized = true;
            uint count = 0;
            if (nvmlDeviceGetCount_v2(ref count) != 0)
            {
                count = 0;
            }

            for (uint i = 0; i < count; i++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(i, out IntPtr handle) != 0)
                    continue;
                var name = new StringBuilder(96);
                nvmlDeviceGetName(handle, name, (uint)name.Capacity);
                var device = new Device { Index = (int)i, Name = name.ToString() };
                if (nvmlDeviceGetPciInfo_v3(handle, out var pci) == 0)
                    device.PciBusId = pci.BusId ?? "";
                Devices.Add(device);
            }
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _initialized = false;
        }
    }

    /// <summary>刷新每个 NVML 设备的实时读数。</summary>
    public void Refresh()
    {
        if (!_initialized)
            return;

        for (uint i = 0; i < Devices.Count; i++)
        {
            var dev = Devices[(int)i];
            if (nvmlDeviceGetHandleByIndex_v2(i, out IntPtr handle) != 0)
                continue;

            if (nvmlDeviceGetTemperature(handle, 0 /* NVML_TEMPERATURE_GPU */, out uint temp) == 0)
                dev.Temperature = temp;
            if (nvmlDeviceGetUtilizationRates(handle, out var util) == 0)
            {
                dev.GpuUtilization = util.Gpu;
                dev.MemoryUtilization = util.Memory;
            }
            if (nvmlDeviceGetMemoryInfo(handle, out var mem) == 0)
            {
                dev.MemoryUsed = mem.Used;
                dev.MemoryTotal = mem.Total;
            }
            if (nvmlDeviceGetClockInfo(handle, 0 /* NVML_CLOCK_GRAPHICS */, out uint clock) == 0)
                dev.GraphicsClockMHz = clock;
        }
    }

    public Device? MatchByName(string adapterName)
    {
        if (Devices.Count == 0)
            return null;
        var exact = Devices.FirstOrDefault(d => adapterName.Contains(d.Name, StringComparison.OrdinalIgnoreCase)
                                                || d.Name.Contains(adapterName, StringComparison.OrdinalIgnoreCase));
        return exact ?? (Devices.Count == 1 ? Devices[0] : null);
    }

    public Device? First => Devices.FirstOrDefault();

    public void Dispose()
    {
        if (!_initialized)
            return;
        try { nvmlShutdown(); } catch { /* ignore */ }
        _initialized = false;
    }
}

