using System.Globalization;
using System.IO;

namespace SysPulse.Sensors;

/// <summary>
/// 轻量性能探针：把耗时超过阈值的操作写进 perf.log，方便定位卡顿/CPU 峰值。
/// 日志只保留最近 48 小时（每小时自动清理一次），避免长期运行越积越大。
/// </summary>
internal static class PerfProbe
{
    private const int KeepHours = 48;
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff";

    private static readonly object Gate = new();
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "perf.log");
    private static DateTime _lastCleanup = DateTime.MinValue;

    /// <summary>启动时先清理一次，把超过 48 小时的旧记录丢掉。</summary>
    public static void Initialize()
    {
        try
        {
            lock (Gate)
                Cleanup();
        }
        catch
        {
            // 日志清理失败不影响运行
        }
    }

    public static void Log(string tag, double ms, double threshold = 50)
    {
        if (ms < threshold)
            return;

        try
        {
            lock (Gate)
            {
                File.AppendAllText(LogPath,
                    $"{DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture)} {tag,-28} {ms,7:0} ms\n");

                if (DateTime.UtcNow - _lastCleanup > TimeSpan.FromHours(1))
                    Cleanup();
            }
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>只保留 48 小时内的记录；无法解析时间的旧格式行直接丢弃。</summary>
    private static void Cleanup()
    {
        _lastCleanup = DateTime.UtcNow;
        if (!File.Exists(LogPath))
            return;

        DateTime cutoff = DateTime.Now.AddHours(-KeepHours);
        string[] lines;
        try
        {
            lines = File.ReadAllLines(LogPath);
        }
        catch
        {
            return;
        }

        var keep = new List<string>(lines.Length);
        foreach (string line in lines)
        {
            if (line.Length < 23)
                continue;

            if (!DateTime.TryParseExact(line.AsSpan(0, 23), TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime stamp))
                continue; // 旧格式没有日期，无法判断时间，丢弃

            if (stamp >= cutoff)
                keep.Add(line);
        }

        if (keep.Count == lines.Length)
            return;

        try
        {
            File.WriteAllLines(LogPath, keep);
        }
        catch
        {
            // ignore
        }
    }
}
