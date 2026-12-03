using System.Diagnostics;
using System.Security.Principal;
using SysPulse.Models;

namespace SysPulse.Sensors;

/// <summary>一次采样得到的全部指标。</summary>
public sealed class SensorSnapshot
{
    public double CpuUsage { get; init; }
    public double MemoryUsage { get; init; }
    public ulong MemoryUsedBytes { get; init; }
    public ulong MemoryTotalBytes { get; init; }

    public double GpuUsage { get; init; }
    public string GpuName { get; init; } = "";
    public bool GpuIsDiscrete { get; init; }
    public double? GpuTemperature { get; init; }
    public IReadOnlyList<GpuReading> Gpus { get; init; } = Array.Empty<GpuReading>();

    public double UpBytesPerSec { get; init; }
    public double DownBytesPerSec { get; init; }

    public double? CpuTemperature { get; init; }
    public double? DiskTemperature { get; init; }
    public double? BoardTemperature { get; init; }
    public double? CpuFrequencyMhz { get; init; }

    public ulong VramUsedMB { get; init; }
    public ulong VramTotalMB { get; init; }
    public uint GpuClockMHz { get; init; }

    public bool Elevated { get; init; }
    public bool HardwareAvailable { get; init; }
    public string? HardwareError { get; init; }
    public IReadOnlyList<DiskTemperature> Disks { get; init; } = Array.Empty<DiskTemperature>();
}

/// <summary>
/// 后台采样线程：把 CPU / 内存 / 显卡 / 网速 / 温度 汇总成快照，
/// 通过 Updated 事件推给界面，避免任何一次读硬件卡住 UI。
/// </summary>
public sealed class SensorHub : IDisposable
{
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;
    private bool _msrFailureLogged;
    private bool _diskDiagLogged;
    private AppSettings _settings = new();
    private volatile bool _running;

    private GpuSensor? _gpu;
    private HardwareMonitor? _hardware;
    private CpuTemperatureMsr? _cpuMsr;
    private readonly DiskTemperatureSensor _diskSensor = new();
    private readonly NetworkSensor _network = new();

    public event Action<SensorSnapshot>? Updated;
    public SensorSnapshot? Last { get; private set; }
    public static bool IsElevated { get; } = CheckElevated();

    public void Start(AppSettings settings)
    {
        if (_running)
            return;

        _settings = settings;
        _running = true;
        _stop.Reset();
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "SysPulse.Sensors",
            Priority = ThreadPriority.BelowNormal
        };
        _thread.Start();
    }

    public void UpdateSettings(AppSettings settings) => _settings = settings;

    public void Stop()
    {
        _running = false;
        _stop.Set();
        _thread?.Join(2000);
        _thread = null;
    }

    private void Loop()
    {
        _gpu = new GpuSensor();
        _hardware = new HardwareMonitor();
        _cpuMsr = new CpuTemperatureMsr();

        try
        {
            _gpu.Open();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("GPU open failed: " + ex);
        }

        try
        {
            _hardware.Open();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Hardware open failed: " + ex);
        }

        // 第一次调用只作为基准，丢弃
        _network.Read();
        NativeMetrics.CpuUsage();

        var sw = new Stopwatch();
        while (_running)
        {
            sw.Restart();
            try
            {
                var snapshot = ReadOnce();
                Last = snapshot;
                Updated?.Invoke(snapshot);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Sensor tick failed: " + ex);
            }

            int interval = Math.Clamp(_settings.UpdateIntervalMs, 500, 10000);
            int remaining = interval - (int)sw.ElapsedMilliseconds;
            if (remaining > 30)
                _stop.Wait(remaining);
            else
                Thread.Sleep(30);
        }

        _gpu?.Dispose();
        _hardware?.Dispose();
    }

    private SensorSnapshot ReadOnce()
    {
        var settings = _settings;

        double cpu = NativeMetrics.CpuUsage();
        var (memPercent, memUsed, memTotal) = NativeMetrics.Memory();
        double? cpuFreq = NativeMetrics.CpuFrequencyMHz();

        _network.Read();

        var swGpu = System.Diagnostics.Stopwatch.StartNew();
        var gpus = _gpu?.Read(settings.GpuMode) ?? Array.Empty<GpuReading>();
        PerfProbe.Log("Gpu.Read", swGpu.Elapsed.TotalMilliseconds, 20);
        var selected = gpus.FirstOrDefault(g => g.IsSelected);

        var diskInfos = _diskSensor.Read();
        if (diskInfos.Count == 0 && !_diskDiagLogged)
        {
            _diskDiagLogged = true;
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(AppContext.BaseDirectory, "error.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} 磁盘温度读取失败: {_diskSensor.LastDiagnostics}\r\n");
            }
            catch
            {
                // ignore
            }
        }        // CPU 温度优先走单次 MSR 读取（便宜）；拿不到才让 LHM 兜底
        double? cpuTemp = _cpuMsr?.Read();
        _hardware?.Update(needCpuTemperature: cpuTemp == null,
            needGpuTemperature: _gpu is not { HasNvidia: true },
            needStorage: diskInfos.Count == 0);
        if (cpuTemp == null)
        {
            cpuTemp = _hardware?.CpuTemperatureC;
            if (cpuTemp == null && !_msrFailureLogged)
            {
                _msrFailureLogged = true;
                try
                {
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(AppContext.BaseDirectory, "error.log"),
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} MSR 读取失败: available={_cpuMsr?.Available} raw=0x{_cpuMsr?.LastRaw:X16} error={_cpuMsr?.LastError}\r\n");
                }
                catch
                {
                    // ignore
                }
            }
        }
        double? boardTemp = _hardware?.BoardTemperatureC;

        double? diskTemp = diskInfos.Count > 0
            ? diskInfos.Max(d => d.Celsius)
            : _hardware?.BestDiskTemperature();

        var vramSource = gpus.FirstOrDefault(g => g.MemoryTotalMB > 0);

        double? gpuTemp = selected?.Temperature;
        if (gpuTemp == null && selected != null && _hardware != null)
            gpuTemp = _hardware.GpuTemperature(selected.Name);

        return new SensorSnapshot
        {
            CpuUsage = cpu,
            MemoryUsage = memPercent,
            MemoryUsedBytes = memUsed,
            MemoryTotalBytes = memTotal,
            GpuUsage = selected?.Usage ?? 0,
            GpuName = selected?.Name ?? "",
            GpuIsDiscrete = selected?.IsDiscrete ?? false,
            GpuTemperature = gpuTemp,
            Gpus = gpus,
            UpBytesPerSec = _network.UpBytesPerSec,
            DownBytesPerSec = _network.DownBytesPerSec,
            CpuTemperature = cpuTemp,
            DiskTemperature = diskTemp,
            BoardTemperature = boardTemp,
            CpuFrequencyMhz = cpuFreq,
            VramUsedMB = vramSource?.MemoryUsedMB ?? 0,
            VramTotalMB = vramSource?.MemoryTotalMB ?? 0,
            GpuClockMHz = vramSource?.ClockMHz ?? 0,
            Elevated = IsElevated,
            HardwareAvailable = _hardware?.Available ?? false,
            HardwareError = _hardware?.Error,
            Disks = diskInfos.Count > 0
                ? diskInfos.Select(d => new DiskTemperature(d.Name, d.Celsius)).ToArray()
                : _hardware?.Disks.ToArray() ?? Array.Empty<DiskTemperature>()
        };
    }

    private static bool CheckElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Stop();
        _gpu?.Dispose();
        _hardware?.Dispose();
        _cpuMsr?.Dispose();
        _stop.Dispose();
    }
}










