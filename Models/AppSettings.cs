using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SysPulse.Models;

public enum GpuSelectionMode
{
    Auto = 0,
    Discrete = 1,
    Integrated = 2
}

/// <summary>显示形态：悬浮窗 / 任务栏内嵌条。</summary>
public enum DisplayMode
{
    Floating = 0,
    Taskbar = 1
}

/// <summary>全部可持久化的设置，保存在程序目录的 settings.json（便携模式）。</summary>
public sealed class AppSettings
{
    // ---- 显示项 ----
    public bool ShowCpu { get; set; } = true;
    public bool ShowMemory { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowNetUp { get; set; } = true;
    public bool ShowNetDown { get; set; } = true;
    public bool ShowCpuTemp { get; set; } = true;
    public bool ShowGpuTemp { get; set; } = true;
    public bool ShowDiskTemp { get; set; } = true;
    public bool ShowBoardTemp { get; set; } = true;
    public bool ShowCpuFreq { get; set; } = true;
    public bool ShowVram { get; set; } = true;
    public bool ShowGpuClock { get; set; } = true;

    /// <summary>任务栏条是否自动避让（关闭后不做 UI Automation 查询）。</summary>
    public bool TaskbarAutoAvoid { get; set; } = true;

    /// <summary>只在任务栏模式下做避让检测（悬浮窗模式完全不查 UIA）。</summary>
    public bool AvoidOnlyInTaskbarMode { get; set; } = true;

    /// <summary>悬浮窗 / 任务栏条。</summary>
    public DisplayMode DisplayMode { get; set; } = DisplayMode.Floating;

    // ---- 配色（#RRGGBB）----
    public string CpuColor { get; set; } = "#6FE3A1";
    public string MemoryColor { get; set; } = "#6DB8FF";
    public string GpuColor { get; set; } = "#C08BFF";
    public string NetUpColor { get; set; } = "#4FD6F0";
    public string NetDownColor { get; set; } = "#6FE3A1";
    public string LabelColor { get; set; } = "#9AA6B8";
    public bool HeatColorForTemp { get; set; } = true;

    // ---- 窗口 ----
    public double Opacity { get; set; } = 0.96;
    public bool AlwaysOnTop { get; set; } = true;
    public bool LockPosition { get; set; }
    public bool HideWhenFullscreen { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public bool ClickThrough { get; set; }
    public double X { get; set; } = double.NaN;
    public double Y { get; set; } = double.NaN;
    public double FontScale { get; set; } = 1.0;
    public bool ShowBars { get; set; } = true;
    public bool ShowBackground { get; set; } = true;

    // ---- 采样 ----
    public int UpdateIntervalMs { get; set; } = 1000;
    public GpuSelectionMode GpuMode { get; set; } = GpuSelectionMode.Auto;

    // ---- 其它 ----
    public bool StartWithWindows { get; set; }
    public int CpuTempWarn { get; set; } = 90;
    public int GpuTempWarn { get; set; } = 85;

    [JsonIgnore]
    public string? LoadError { get; private set; }

    public static string DefaultPath
    {
        get
        {
            string dir = AppContext.BaseDirectory;
            try
            {
                string probe = Path.Combine(dir, ".write-test");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return Path.Combine(dir, "settings.json");
            }
            catch
            {
                string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SysPulse");
                Directory.CreateDirectory(fallback);
                return Path.Combine(fallback, "settings.json");
            }
        }
    }

    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSettings();
            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Normalize();
            return settings;
        }
        catch (Exception ex)
        {
            var fallback = new AppSettings { LoadError = ex.Message };
            return fallback;
        }
    }

    public void Save(string path)
    {
        try
        {
            Normalize();
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // 保存失败不阻断程序运行
        }
    }

    public void Normalize()
    {
        UpdateIntervalMs = Math.Clamp(UpdateIntervalMs, 500, 10000);
        Opacity = Math.Clamp(Opacity, 0.25, 1.0);
        FontScale = Math.Clamp(FontScale, 0.75, 1.6);
        CpuTempWarn = Math.Clamp(CpuTempWarn, 60, 110);
        GpuTempWarn = Math.Clamp(GpuTempWarn, 60, 110);
        if (double.IsNaN(X)) X = double.NaN;
        if (double.IsNaN(Y)) Y = double.NaN;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };
}





