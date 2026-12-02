using System.Runtime.InteropServices;
using SysPulse.Models;

namespace SysPulse.Sensors;

/// <summary>一块显卡的实时读数。</summary>
public sealed class GpuReading
{
    public string Name { get; init; } = "";
    public double Usage { get; set; }
    public ulong Luid { get; set; }
    public bool IsDiscrete { get; init; }
    public bool IsSoftware { get; init; }
    public double? Temperature { get; set; }
    public ulong MemoryUsedMB { get; set; }
    public ulong MemoryTotalMB { get; set; }
    public uint ClockMHz { get; set; }
    public bool IsSelected { get; set; }
}

/// <summary>
/// 显卡占用率：优先用 Windows 自带的 GPU Engine 性能计数器（和任务管理器同源），
/// 这样在 Win11 的混合显卡笔记本上也能正确读到核显 / 独显各自的真实占用；
/// NVIDIA 卡另外用 NVML 补充温度与显存信息。
/// </summary>
public sealed class GpuSensor : IDisposable
{
    private IntPtr _query;
    private IntPtr _counter;
    private bool _pdhReady;
    private IReadOnlyList<DxgiAdapters.AdapterInfo> _adapters = Array.Empty<DxgiAdapters.AdapterInfo>();
    private readonly Nvml _nvml = new();
    private ulong _stickyLuid;

    public string? LastError { get; private set; }

    /// <summary>是否有 NVIDIA 显卡（NVML 可用时显卡温度就不必再走 LHM）。</summary>
    public bool HasNvidia => _nvml.Devices.Count > 0;
    public IReadOnlyList<GpuReading> Current { get; private set; } = Array.Empty<GpuReading>();

    public void Open()
    {
        try
        {
            _adapters = DxgiAdapters.Enumerate(true);
        }
        catch (Exception ex)
        {
            LastError = "DXGI: " + ex.Message;
        }

        try
        {
            _nvml.Open();
        }
        catch (Exception ex)
        {
            LastError = (_nvml.Error ?? ex.Message) + " | DXGI: " + LastError;
        }

        OpenPdh();
    }

    private void OpenPdh()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
            return;

        if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) != 0)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            return;
        }

        PdhCollectQueryData(_query); // 第一次采集只是基准
        _pdhReady = true;
    }

    /// <summary>读取一次所有显卡的占用率，并按设置挑选要显示的那块。</summary>
    public IReadOnlyList<GpuReading> Read(GpuSelectionMode mode)
    {
        var perLuid = ReadPdh();
        _nvml.Refresh();

        // 同一块物理显卡可能被 DXGI 列出多次（不同 LUID），按名字合并，取其中最高占用
        var groups = new Dictionary<string, GpuReading>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in _adapters)
        {
            string key = adapter.Name;
            if (!groups.TryGetValue(key, out var reading))
            {
                reading = new GpuReading
                {
                    Name = adapter.Name,
                    IsDiscrete = adapter.IsDiscrete,
                    IsSoftware = adapter.IsSoftware,
                    Luid = adapter.Luid
                };
                groups[key] = reading;
            }

            if (perLuid.TryGetValue(adapter.Luid, out double usage))
                reading.Usage = Math.Max(reading.Usage, usage);
        }

        // DXGI 里没有（但有 PDH 数据）的适配器也保留
        foreach (var kv in perLuid)
        {
            if (groups.Values.Any(g => g.Luid == kv.Key))
                continue;
            groups[$"GPU {kv.Key:X}"] = new GpuReading { Name = $"GPU {kv.Key:X}", Luid = kv.Key, Usage = kv.Value };
        }

        var list = groups.Values.Where(g => !g.IsSoftware).ToList();

        // 合并 NVML 数据（温度 / 显存 / 兜底占用率）
        foreach (var g in list)
        {
            var nv = _nvml.MatchByName(g.Name);
            if (nv == null)
                continue;
            g.Temperature = nv.Temperature > 0 && nv.Temperature < 150 ? nv.Temperature : null;
            g.MemoryUsedMB = nv.MemoryUsed / 1024 / 1024;
            g.MemoryTotalMB = nv.MemoryTotal / 1024 / 1024;
            g.ClockMHz = nv.GraphicsClockMHz;
            if (!_pdhReady && g.Usage <= 0)
                g.Usage = nv.GpuUtilization;
        }

        if (list.Count == 0)
        {
            Current = list;
            return list;
        }

        var selected = Select(list, mode);
        selected.IsSelected = true;
        Current = list;
        return list;
    }

    private GpuReading Select(List<GpuReading> list, GpuSelectionMode mode)
    {
        if (mode == GpuSelectionMode.Discrete)
        {
            var d = list.FirstOrDefault(g => g.IsDiscrete);
            if (d != null)
                return d;
        }
        else if (mode == GpuSelectionMode.Integrated)
        {
            var i = list.FirstOrDefault(g => !g.IsDiscrete);
            if (i != null)
                return i;
        }

        var discrete = list.FirstOrDefault(g => g.IsDiscrete);
        var integrated = list.Where(g => !g.IsDiscrete).OrderByDescending(g => g.Usage).FirstOrDefault();

        // 自动：独显只要有实际负载就用独显（打游戏时），否则显示正在工作的核显
        if (discrete != null)
        {
            if (discrete.Usage >= 3)
            {
                _stickyLuid = discrete.Luid;
                return discrete;
            }

            if (integrated == null)
                return discrete;

            // 独显闲置时跟随核显；保留 2 秒粘性避免来回跳
            var sticky = list.FirstOrDefault(g => g.Luid == _stickyLuid);
            if (sticky != null && sticky != integrated && Math.Abs(sticky.Usage - integrated.Usage) < 8)
                return sticky;

            _stickyLuid = integrated.Luid;
            return integrated;
        }

        return list.OrderByDescending(g => g.Usage).First();
    }

    private Dictionary<ulong, double> ReadPdh()
    {
        var result = new Dictionary<ulong, double>();
        if (!_pdhReady)
            return result;
        if (PdhCollectQueryData(_query) != 0)
            return result;

        uint size = 0, count = 0;
        const int PDH_MORE_DATA = unchecked((int)0x800007D2);
        int hr = PdhGetFormattedCounterArrayW(_counter, 0x200 /* PDH_FMT_DOUBLE */, ref size, out count, IntPtr.Zero);
        if (hr != PDH_MORE_DATA || size == 0)
            return result;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(_counter, 0x200, ref size, out count, buffer) != 0)
                return result;

            int stride = Marshal.SizeOf<PdhItem>();
            var engines = new Dictionary<ulong, Dictionary<string, double>>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PdhItem>(buffer + i * stride);
                string name = Marshal.PtrToStringUni(item.Name) ?? "";
                if (item.CStatus != 0 || double.IsNaN(item.Value))
                    continue;
                if (!TryParseInstance(name, out ulong luid, out string engine))
                    continue;

                if (!engines.TryGetValue(luid, out var map))
                    engines[luid] = map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                map[engine] = map.TryGetValue(engine, out double v) ? v + item.Value : item.Value;
            }

            foreach (var kv in engines)
            {
                double max = 0;
                foreach (var e in kv.Value.Values)
                    max = Math.Max(max, e);
                result[kv.Key] = Math.Clamp(max, 0, 100);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    /// <summary>解析 "pid_1234_luid_0x00000000_0x00018419_phys_0_eng_0_engtype_3D"。</summary>
    private static bool TryParseInstance(string instance, out ulong luid, out string engine)
    {
        luid = 0;
        engine = "";
        try
        {
            string[] parts = instance.Split('_');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "luid" && i + 2 < parts.Length)
                {
                    ulong high = ulong.Parse(parts[i + 1].Replace("0x", ""), System.Globalization.NumberStyles.HexNumber);
                    ulong low = ulong.Parse(parts[i + 2].Replace("0x", ""), System.Globalization.NumberStyles.HexNumber);
                    luid = (high << 32) | low;
                }
                else if (parts[i] == "engtype")
                {
                    engine = string.Join("_", parts.Skip(i + 1));
                }
            }
            return engine.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _nvml.Dispose();
        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhItem
    {
        public IntPtr Name;
        public uint CStatus;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize,
        out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);
}


