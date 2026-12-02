using LibreHardwareMonitor.Hardware;

namespace SysPulse.Sensors;

public sealed record DiskTemperature(string Name, double Celsius);

/// <summary>
/// 走 LibreHardwareMonitor 读取需要内核驱动的传感器：CPU 温度、主板温度、硬盘温度。
/// 这类读取需要管理员权限；没有权限时会静默降级（对应项显示 --）。
/// </summary>
public sealed class HardwareMonitor : IDisposable
{
    private Computer? _computer;
    private int _tick;
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private DateTime _lastStorageUpdate = DateTime.MinValue;
    private static readonly TimeSpan StorageFirstDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StorageInterval = TimeSpan.FromMinutes(15);
    private bool _opened;

    public bool Available { get; private set; }
    public string? Error { get; private set; }

    public double? CpuTemperatureC { get; private set; }
    public double? BoardTemperatureC { get; private set; }
    public double? CpuPackagePowerW { get; private set; }
    public Dictionary<string, double> GpuTemperatures { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<DiskTemperature> Disks { get; } = new();

    // 连续读不到温度的磁盘（多见于 USB 移动硬盘）就不再轮询，避免每次唤醒它拖慢整体
    private readonly Dictionary<string, int> _storageMisses = new();
    private readonly HashSet<string> _storageIgnored = new();

    // SMART 慢的磁盘（移动硬盘等）进入冷却期，期间不再查询
    private readonly Dictionary<string, DateTime> _storageCooldown = new(StringComparer.OrdinalIgnoreCase);

    private bool IsStorageCoolingDown(string name) =>
        _storageCooldown.TryGetValue(name, out DateTime until) && DateTime.UtcNow < until;

    public void Open()
    {
        if (Environment.GetEnvironmentVariable("SYSPULSE_NO_LHM") == "1")
            return;
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true,
                IsStorageEnabled = true, // 仅作为直接读取失败时的兜底
                IsMemoryEnabled = false,
                IsNetworkEnabled = false,
                IsControllerEnabled = true
            };
            _computer.Open();
            _opened = true;
            Available = true;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Available = false;
            _opened = false;
        }
    }

    /// <summary>
    /// 刷新传感器。CPU / 显卡 / 主板 / 硬盘都按不同频率更新：
    /// 这几类硬件每次 Update 都要走内核驱动或 NVAPI，全量 1 秒一次是这台机器上最贵的一段开销。
    /// </summary>
    public void Update(bool needCpuTemperature, bool needGpuTemperature, bool needStorage)
    {
        if (!_opened || _computer == null)
            return;

        var swTotal = System.Diagnostics.Stopwatch.StartNew();

        _tick++;
        // CPU 温度主路径是直接读 MSR，只有在 MSR 不可用时才需要 LHM 兜底，且不必每秒
        bool updateCpu = needCpuTemperature && _tick % 3 == 0;
        bool updateGpu = needGpuTemperature && _tick % 4 == 0;
        bool updateBoard = _tick % 4 == 0;
        // SMART 查询（尤其是 USB 移动固态）单次可能要几百毫秒，低频即可
        // 只有直接读磁盘温度失败时才需要 LHM 兜底；兜底慢，启动 30 秒后查第一次，之后每 15 分钟一次
        bool updateStorage = needStorage
                             && DateTime.UtcNow - _startedAt >= StorageFirstDelay
                             && DateTime.UtcNow - _lastStorageUpdate >= StorageInterval;
        if (updateStorage)
            _lastStorageUpdate = DateTime.UtcNow;

        try
        {
            foreach (IHardware hardware in _computer.Hardware)
            {
                var swItem = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    if (hardware.HardwareType == HardwareType.Storage
                        && (_storageIgnored.Contains(hardware.Name) || IsStorageCoolingDown(hardware.Name)))
                        continue;

                    bool skip = hardware.HardwareType switch
                    {
                        HardwareType.Cpu => !updateCpu,
                        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => !updateGpu,
                        HardwareType.Motherboard or HardwareType.SuperIO => !updateBoard,
                        HardwareType.Storage => !updateStorage,
                        _ => true
                    };
                    if (!skip)
                        hardware.Update();

                    Collect(hardware, skip);
                }
                catch
                {
                    // 单个硬件读取失败（驱动被拦截等）不影响其它项
                }

                double itemMs = swItem.Elapsed.TotalMilliseconds;
                PerfProbe.Log("LHM." + hardware.HardwareType +
                              (hardware.HardwareType == HardwareType.Storage ? "(" + hardware.Name + ")" : ""),
                              itemMs, 20);

                // 兜底路径低频执行，这里只记录耗时
            }

            PerfProbe.Log("LHM.Update", swTotal.Elapsed.TotalMilliseconds, 60);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    private void Collect(IHardware hardware, bool stale)
    {
        switch (hardware.HardwareType)
        {
            case HardwareType.Cpu:
                if (!stale)
                {
                    CpuTemperatureC = ReadCpuTemperature(hardware) ?? CpuTemperatureC;
                    CpuPackagePowerW = ReadSensor(hardware, SensorType.Power, "Package") ?? CpuPackagePowerW;
                }
                break;

            case HardwareType.GpuNvidia:
            case HardwareType.GpuAmd:
            case HardwareType.GpuIntel:
                if (!stale)
                {
                    double? t = ReadSensor(hardware, SensorType.Temperature, "GPU Core")
                                ?? ReadSensor(hardware, SensorType.Temperature, null);
                    if (t.HasValue)
                        GpuTemperatures[hardware.Name] = t.Value;
                }
                break;

            case HardwareType.Motherboard:
            case HardwareType.SuperIO:
                if (!stale)
                {
                    double? board = ReadBoardTemperature(hardware);
                    if (board.HasValue)
                        BoardTemperatureC = board.Value;
                }
                break;

            case HardwareType.Storage:
                if (!stale)
                {
                    string name = hardware.Name;
                    if (_storageIgnored.Contains(name))
                        break;

                    double? t = ReadSensor(hardware, SensorType.Temperature, null);
                    if (t is > 0)
                    {
                        _storageMisses.Remove(name);
                        int idx = Disks.FindIndex(d => d.Name == name);
                        if (idx >= 0)
                            Disks[idx] = new DiskTemperature(name, t.Value);
                        else
                            Disks.Add(new DiskTemperature(name, t.Value));
                    }
                    else
                    {
                        int miss = _storageMisses.TryGetValue(name, out int c) ? c + 1 : 1;
                        _storageMisses[name] = miss;
                        if (miss >= 3)
                        {
                            _storageIgnored.Add(name);
                            _storageMisses.Remove(name);
                        }
                    }
                }
                break;
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            try
            {
                if (!stale)
                    sub.Update();
                Collect(sub, stale);
            }
            catch
            {
                // ignore
            }
        }
    }

    private static double? ReadCpuTemperature(IHardware hardware)
    {
        double? package = ReadSensor(hardware, SensorType.Temperature, "CPU Package");
        if (package.HasValue)
            return package;

        foreach (string name in new[] { "Core Max", "Core Average", "CPU Core", "CPU" })
        {
            double? v = ReadSensor(hardware, SensorType.Temperature, name);
            if (v.HasValue)
                return v;
        }

        // 退而求其次：所有核心温度取最大
        double max = double.MinValue;
        foreach (ISensor sensor in hardware.Sensors)
        {
            if (sensor.SensorType != SensorType.Temperature || !sensor.Value.HasValue)
                continue;
            if (!IsPlausible(sensor.Value.Value))
                continue;
            max = Math.Max(max, sensor.Value.Value);
        }

        return max > double.MinValue ? max : null;
    }

    private static double? ReadBoardTemperature(IHardware hardware)
    {
        string[] preferred = { "System", "Chipset", "Mainboard", "Motherboard", "Board", "PCH" };
        foreach (string name in preferred)
        {
            double? v = ReadSensor(hardware, SensorType.Temperature, name);
            if (v.HasValue)
                return v;
        }

        // 独立的主板硬件节点上只有一个温度时直接采用
        if (hardware.HardwareType == HardwareType.Motherboard)
        {
            foreach (ISensor sensor in hardware.Sensors)
            {
                if (sensor.SensorType == SensorType.Temperature && sensor.Value.HasValue && IsPlausible(sensor.Value.Value))
                    return sensor.Value.Value;
            }
        }

        return null;
    }

    private static double? ReadSensor(IHardware hardware, SensorType type, string? nameContains)
    {
        foreach (ISensor sensor in hardware.Sensors)
        {
            if (sensor.SensorType != type || !sensor.Value.HasValue)
                continue;
            if (nameContains != null && !sensor.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                continue;
            if (type == SensorType.Temperature && !IsPlausible(sensor.Value.Value))
                continue;
            return sensor.Value.Value;
        }
        return null;
    }

    private static bool IsPlausible(double celsius) => celsius > 1 && celsius < 130;

    public double? BestDiskTemperature()
    {
        if (Disks.Count == 0)
            return null;
        return Disks.Max(d => d.Celsius);
    }

    public double? GpuTemperature(string adapterName)
    {
        foreach (var kv in GpuTemperatures)
        {
            if (kv.Key.Contains(adapterName, StringComparison.OrdinalIgnoreCase)
                || adapterName.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }
        return null;
    }

    public void Dispose()
    {
        try
        {
            _computer?.Close();
        }
        catch
        {
            // ignore
        }
        _computer = null;
        _opened = false;
    }
}












