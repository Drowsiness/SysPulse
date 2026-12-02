using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using SysPulse.Sensors;
using SysPulse.Models;

namespace SysPulse.Ui;

/// <summary>悬浮窗的展示数据：把采样结果格式化成文字 + 颜色。</summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ---------- 布局 / 字号 ----------
    private double _labelFontSize = 10;
    private double _valueFontSize = 12.5;
    private double _tempFontSize = 11;
    private double _backdropOpacity = 0.94;
    private Visibility _barsVisibility = Visibility.Visible;
    private Visibility _cpuVis, _memVis, _gpuVis, _upVis, _downVis, _cpuTempVis, _gpuTempVis, _diskTempVis, _boardTempVis;

    public double LabelFontSize { get => _labelFontSize; private set => Set(ref _labelFontSize, value); }
    public double ValueFontSize { get => _valueFontSize; private set => Set(ref _valueFontSize, value); }
    public double TempFontSize { get => _tempFontSize; private set => Set(ref _tempFontSize, value); }
    public double BackdropOpacity { get => _backdropOpacity; private set => Set(ref _backdropOpacity, value); }
    public Visibility BarsVisibility { get => _barsVisibility; private set => Set(ref _barsVisibility, value); }

    public Visibility CpuVisibility { get => _cpuVis; private set => Set(ref _cpuVis, value); }
    public Visibility MemoryVisibility { get => _memVis; private set => Set(ref _memVis, value); }
    public Visibility GpuVisibility { get => _gpuVis; private set => Set(ref _gpuVis, value); }
    public Visibility UpVisibility { get => _upVis; private set => Set(ref _upVis, value); }
    public Visibility DownVisibility { get => _downVis; private set => Set(ref _downVis, value); }
    public Visibility CpuTempVisibility { get => _cpuTempVis; private set => Set(ref _cpuTempVis, value); }
    public Visibility GpuTempVisibility { get => _gpuTempVis; private set => Set(ref _gpuTempVis, value); }
    public Visibility DiskTempVisibility { get => _diskTempVis; private set => Set(ref _diskTempVis, value); }
    public Visibility BoardTempVisibility { get => _boardTempVis; private set => Set(ref _boardTempVis, value); }

    private Visibility _cpuFreqVis, _vramVis, _gpuClockVis;
    public Visibility CpuFreqVisibility { get => _cpuFreqVis; private set => Set(ref _cpuFreqVis, value); }
    public Visibility VramVisibility { get => _vramVis; private set => Set(ref _vramVis, value); }
    public Visibility GpuClockVisibility { get => _gpuClockVis; private set => Set(ref _gpuClockVis, value); }

    // ---------- 数值文字 ----------
    private string _cpuText = "--", _memText = "--", _gpuText = "--";
    private string _upText = "--", _downText = "--";
    private string _cpuTempText = "--", _gpuTempText = "--", _diskTempText = "--", _boardTempText = "--";
    private string _cpuFreqText = "--", _vramText = "--", _gpuClockText = "--";

    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string MemoryText { get => _memText; private set => Set(ref _memText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string UpText { get => _upText; private set => Set(ref _upText, value); }
    public string DownText { get => _downText; private set => Set(ref _downText, value); }
    public string CpuTempText { get => _cpuTempText; private set => Set(ref _cpuTempText, value); }
    public string GpuTempText { get => _gpuTempText; private set => Set(ref _gpuTempText, value); }
    public string DiskTempText { get => _diskTempText; private set => Set(ref _diskTempText, value); }
    public string BoardTempText { get => _boardTempText; private set => Set(ref _boardTempText, value); }
    public string CpuFreqText { get => _cpuFreqText; private set => Set(ref _cpuFreqText, value); }
    public string VramText { get => _vramText; private set => Set(ref _vramText, value); }
    public string GpuClockText { get => _gpuClockText; private set => Set(ref _gpuClockText, value); }

    // ---------- 进度条 ----------
    private double _cpuFraction, _memFraction, _gpuFraction;
    public double CpuFraction { get => _cpuFraction; private set => Set(ref _cpuFraction, value); }
    public double MemoryFraction { get => _memFraction; private set => Set(ref _memFraction, value); }
    public double GpuFraction { get => _gpuFraction; private set => Set(ref _gpuFraction, value); }

    // ---------- 颜色 ----------
    private Brush _cpuBrush = Brushes.White, _memBrush = Brushes.White, _gpuBrush = Brushes.White;
    private Brush _upBrush = Brushes.White, _downBrush = Brushes.White;
    private Brush _cpuTempBrush = Brushes.White, _gpuTempBrush = Brushes.White, _diskTempBrush = Brushes.White, _boardTempBrush = Brushes.White;
    private Brush _gpuKindBrush = Brushes.Transparent;

    public Brush CpuBrush { get => _cpuBrush; private set => Set(ref _cpuBrush, value); }
    public Brush MemoryBrush { get => _memBrush; private set => Set(ref _memBrush, value); }
    public Brush GpuBrush { get => _gpuBrush; private set => Set(ref _gpuBrush, value); }
    public Brush UpBrush { get => _upBrush; private set => Set(ref _upBrush, value); }
    public Brush DownBrush { get => _downBrush; private set => Set(ref _downBrush, value); }
    public Brush CpuTempBrush { get => _cpuTempBrush; private set => Set(ref _cpuTempBrush, value); }
    public Brush GpuTempBrush { get => _gpuTempBrush; private set => Set(ref _gpuTempBrush, value); }
    public Brush DiskTempBrush { get => _diskTempBrush; private set => Set(ref _diskTempBrush, value); }
    public Brush BoardTempBrush { get => _boardTempBrush; private set => Set(ref _boardTempBrush, value); }
    public Brush GpuKindBrush { get => _gpuKindBrush; private set => Set(ref _gpuKindBrush, value); }

    private string _toolTip = "";
    public string ToolTipText { get => _toolTip; private set => Set(ref _toolTip, value); }

    /// <summary>最近一次快照，用于设置变化后立即重绘。</summary>
    public SensorSnapshot? LastSnapshot { get; set; }

    // ---------- 更新 ----------
    public void Apply(SensorSnapshot s, AppSettings cfg)
    {
        double scale = cfg.FontScale;
        LabelFontSize = Math.Round(10 * scale, 1);
        ValueFontSize = Math.Round(12.5 * scale, 1);
        TempFontSize = Math.Round(11 * scale, 1);
        BackdropOpacity = cfg.Opacity;
        BarsVisibility = cfg.ShowBars ? Visibility.Visible : Visibility.Collapsed;

        CpuVisibility = cfg.ShowCpu ? Visibility.Visible : Visibility.Collapsed;
        MemoryVisibility = cfg.ShowMemory ? Visibility.Visible : Visibility.Collapsed;
        GpuVisibility = cfg.ShowGpu ? Visibility.Visible : Visibility.Collapsed;
        UpVisibility = cfg.ShowNetUp ? Visibility.Visible : Visibility.Collapsed;
        DownVisibility = cfg.ShowNetDown ? Visibility.Visible : Visibility.Collapsed;
        CpuTempVisibility = cfg.ShowCpuTemp ? Visibility.Visible : Visibility.Collapsed;
        GpuTempVisibility = cfg.ShowGpuTemp ? Visibility.Visible : Visibility.Collapsed;
        DiskTempVisibility = cfg.ShowDiskTemp ? Visibility.Visible : Visibility.Collapsed;
        BoardTempVisibility = cfg.ShowBoardTemp ? Visibility.Visible : Visibility.Collapsed;
        CpuFreqVisibility = cfg.ShowCpuFreq ? Visibility.Visible : Visibility.Collapsed;
        VramVisibility = cfg.ShowVram ? Visibility.Visible : Visibility.Collapsed;
        GpuClockVisibility = cfg.ShowGpuClock ? Visibility.Visible : Visibility.Collapsed;

        CpuBrush = CachedBrush(cfg.CpuColor);
        MemoryBrush = CachedBrush(cfg.MemoryColor);
        GpuBrush = CachedBrush(cfg.GpuColor);
        UpBrush = CachedBrush(cfg.NetUpColor);
        DownBrush = CachedBrush(cfg.NetDownColor);

        CpuText = $"{s.CpuUsage:0}%";
        MemoryText = $"{s.MemoryUsage:0}%";
        GpuText = $"{s.GpuUsage:0}%";
        GpuKindBrush = s.GpuIsDiscrete ? DiscreteDotBrush : IntegratedDotBrush;
        CpuFraction = s.CpuUsage / 100.0;
        MemoryFraction = s.MemoryUsage / 100.0;
        GpuFraction = s.GpuUsage / 100.0;

        UpText = FormatSpeed(s.UpBytesPerSec);
        DownText = FormatSpeed(s.DownBytesPerSec);

        CpuTempText = FormatTemp(s.CpuTemperature);
        GpuTempText = FormatTemp(s.GpuTemperature);
        DiskTempText = FormatTemp(s.DiskTemperature);
        BoardTempText = FormatTemp(s.BoardTemperature);
        CpuFreqText = s.CpuFrequencyMhz is { } freq && freq > 0 ? $"{freq / 1000:0.00}G" : "--";
        VramText = s.VramTotalMB > 0 ? $"{s.VramUsedMB / 1024.0:0.0}G" : "--";
        GpuClockText = s.GpuClockMHz > 0 ? $"{s.GpuClockMHz}M" : "--";

        CpuTempBrush = CachedTempBrush(s.CpuTemperature, cfg.CpuTempWarn, cfg.HeatColorForTemp);
        GpuTempBrush = CachedTempBrush(s.GpuTemperature, cfg.GpuTempWarn, cfg.HeatColorForTemp);
        DiskTempBrush = CachedTempBrush(s.DiskTemperature, 70, cfg.HeatColorForTemp);
        BoardTempBrush = CachedTempBrush(s.BoardTemperature, 70, cfg.HeatColorForTemp);


    }

    /// <summary>只在鼠标悬停时才拼这段多行文本，避免每秒都做字符串格式化。</summary>
    public string BuildToolTipText() => LastSnapshot == null ? "" : BuildToolTip(LastSnapshot);

    private static string BuildToolTip(SensorSnapshot s)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"CPU  {s.CpuUsage:0}%" + (s.CpuFrequencyMhz is { } f ? $"   {f / 1000:0.00} GHz" : ""));
        if (s.MemoryTotalBytes > 0)
            sb.AppendLine($"内存  {s.MemoryUsage:0}%   {s.MemoryUsedBytes / 1024.0 / 1024 / 1024:0.0} / {s.MemoryTotalBytes / 1024.0 / 1024 / 1024:0.0} GB");
        foreach (var gpu in s.Gpus)
        {
            string tag = gpu.IsSelected ? "▶ " : "   ";
            string temp = gpu.Temperature is { } t ? $"  {t:0}°C" : "";
            sb.AppendLine($"{tag}{ShortGpuName(gpu.Name)}  {gpu.Usage:0}%{temp}");
        }
        sb.AppendLine($"↑ {FormatSpeed(s.UpBytesPerSec)}    ↓ {FormatSpeed(s.DownBytesPerSec)}");
        sb.AppendLine($"CPU 温度  {FormatTemp(s.CpuTemperature)}");
        sb.AppendLine($"显卡温度  {FormatTemp(s.GpuTemperature)}");
        if (s.Disks.Count > 0)
            sb.AppendLine($"硬盘温度  {FormatTemp(s.DiskTemperature)}  ({s.Disks.Count} 块)");
        else
            sb.AppendLine($"硬盘温度  {FormatTemp(s.DiskTemperature)}");
        sb.AppendLine($"主板温度  {FormatTemp(s.BoardTemperature)}");
        sb.AppendLine($"CPU 频率  {(s.CpuFrequencyMhz is { } hz && hz > 0 ? $"{hz / 1000:0.00} GHz" : "--")}");
        if (s.VramTotalMB > 0)
            sb.AppendLine($"显存  {s.VramUsedMB / 1024.0:0.0} / {s.VramTotalMB / 1024.0:0.0} GB  ({s.VramUsedMB * 100.0 / s.VramTotalMB:0}%)");
        if (s.GpuClockMHz > 0)
            sb.AppendLine($"GPU 频率  {s.GpuClockMHz} MHz");
        if (!s.Elevated)
            sb.AppendLine("⚠ 未以管理员身份运行，温度读取受限");
        else if (!s.HardwareAvailable && s.HardwareError != null)
            sb.AppendLine("⚠ 硬件传感器初始化失败：" + s.HardwareError);
        return sb.ToString().TrimEnd();
    }

    private static string ShortGpuName(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA " + (name.Contains("RTX", StringComparison.OrdinalIgnoreCase) || name.Contains("GTX", StringComparison.OrdinalIgnoreCase)
                ? name[(name.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 ? name.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) : name.IndexOf("GTX", StringComparison.OrdinalIgnoreCase))..]
                : name);
        return name;
    }

    public static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond < 0 || double.IsNaN(bytesPerSecond))
            bytesPerSecond = 0;
        string[] units = { "B/s", "K/s", "M/s", "G/s" };
        double value = bytesPerSecond;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        string number = value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture)
            : value >= 10 ? value.ToString("0.0", CultureInfo.InvariantCulture)
            : value.ToString("0.00", CultureInfo.InvariantCulture);
        return number + " " + units[unit];
    }

    /// <summary>任务栏条用的紧凑速率写法：1.58M/s、818K/s、108B/s。</summary>
    public static string FormatSpeedShort(double bytesPerSecond)
    {
        if (bytesPerSecond < 0 || double.IsNaN(bytesPerSecond))
            bytesPerSecond = 0;
        string[] units = { "B/s", "K/s", "M/s", "G/s" };
        double value = bytesPerSecond;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        string number = value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture)
            : value >= 10 ? value.ToString("0.0", CultureInfo.InvariantCulture)
            : value.ToString("0.00", CultureInfo.InvariantCulture);
        return number + units[unit];
    }

    public static string FormatTemp(double? celsius) =>
        celsius is { } t && t > 0 && t < 130 ? $"{t:0}°C" : "--";

    private static Brush TempBrush(double? celsius, int warn, bool heat)
    {
        if (celsius is not { } t || t <= 0)
            return new SolidColorBrush(Color.FromRgb(0x5C, 0x66, 0x77));
        if (!heat)
            return new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF8));

        Color color = t switch
        {
            < 50 => Color.FromRgb(0x6F, 0xE3, 0xA1),
            < 65 => Color.FromRgb(0xB7, 0xE3, 0x6B),
            < 75 => Color.FromRgb(0xFF, 0xD1, 0x66),
            < 85 => Color.FromRgb(0xFF, 0x9F, 0x43),
            _ => Color.FromRgb(0xFF, 0x5C, 0x5C)
        };
        if (t >= warn)
            color = Color.FromRgb(0xFF, 0x5C, 0x5C);
        return new SolidColorBrush(color);
    }

    // ---- 画刷缓存：每秒刷新时不再新建画刷，避免每次刷新都触发整窗重绘 ----
    private static readonly Dictionary<string, Brush> ColorCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(int Temp, int Warn, bool Heat), Brush> TempCache = new();
    private static readonly Brush DiscreteDotBrush = Brush(Color.FromRgb(0xC0, 0x8B, 0xFF));
    private static readonly Brush IntegratedDotBrush = Brush(Color.FromRgb(0x4F, 0xD6, 0xF0));

    private static Brush CachedBrush(string? hex)
    {
        string key = hex ?? "";
        if (ColorCache.TryGetValue(key, out var brush))
            return brush;
        brush = Brush(ParseColor(hex, Colors.White));
        ColorCache[key] = brush;
        return brush;
    }

    private static Brush CachedTempBrush(double? celsius, int warn, bool heat)
    {
        var key = (celsius is { } t ? (int)Math.Round(t) : -1, warn, heat);
        if (TempCache.TryGetValue(key, out var brush))
            return brush;
        brush = TempBrush(celsius, warn, heat);
        TempCache[key] = brush;
        return brush;
    }

    private static Brush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>供任务栏条复用的配色方法。</summary>
    public static Brush BrushForApp(string? hex) => Brush(ParseColor(hex, Colors.White));

    /// <summary>供任务栏条复用的温度配色方法。</summary>
    public static Brush TempBrushForApp(double? celsius, int warn, bool heat) => TempBrush(celsius, warn, heat);

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex)!;
        }
        catch
        {
            return fallback;
        }
    }
}






