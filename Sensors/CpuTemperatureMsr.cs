using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SysPulse.Support;

namespace SysPulse.Sensors;

/// <summary>
/// 直接读 Intel 温度 MSR（只读 IA32_PACKAGE_THERM_STATUS）。
/// 在开启“内存完整性(HVCI)”的 Win11 上，LibreHardwareMonitor 自带的驱动无法加载，
/// 而 TrafficMonitor 安装的 R0TrafficMonitor 驱动（WinRing0 兼容接口）通常已经常驻，
/// 通过它的 \\.\WinRing0_1_2_0 设备就能读到 CPU 温度，无需另装驱动。
/// </summary>
internal sealed class CpuTemperatureMsr : IDisposable
{
    private const string DeviceName = @"\\.\WinRing0_1_2_0";
    private const uint IoctlReadMsr = 0x9C402084;
    private const uint MsrPackageThermStatus = 0x1A2;
    private const uint MsrCoreThermStatus = 0x19C;
    private const double TjMax = 100.0;

    private SafeFileHandle? _handle;
    private DateTime _lastOpenAttempt = DateTime.MinValue;
    private DateTime _lastDriverStartAttempt = DateTime.MinValue;
    private static bool _driverLogWritten;

    public bool Available => _handle is { IsInvalid: false };
    public string? LastError { get; private set; }
    public ulong LastRaw { get; private set; }

    public CpuTemperatureMsr() => EnsureOpen();

    /// <summary>设备没打开时按 10 秒间隔重试，驱动晚一点加载也能自愈。</summary>
    public bool EnsureOpen()
    {
        if (Available)
            return true;
        if (DateTime.UtcNow - _lastOpenAttempt < TimeSpan.FromSeconds(10))
            return false;
        _lastOpenAttempt = DateTime.UtcNow;

        try
        {
            if (TryOpenDevice())
                return true;

            int error = Marshal.GetLastWin32Error();

            // 错误码 2 = 设备不存在：多半是 TrafficMonitor 没在跑，它加载的驱动服务被停了。
            // 这里主动把服务拉起来（需要管理员权限，本程序本来就有），然后重试一次。
            if (error == 2 && DateTime.UtcNow - _lastDriverStartAttempt > TimeSpan.FromMinutes(5))
            {
                _lastDriverStartAttempt = DateTime.UtcNow;
                if (TryStartDriver(out string detail))
                {
                    Thread.Sleep(300); // 给驱动一点加载时间
                    if (TryOpenDevice())
                    {
                        LastError = null;
                        LogDriver($"已自动启动驱动服务，CPU 温度恢复读取（{detail}）");
                        return true;
                    }
                }
                else
                {
                    LogDriver("驱动服务启动失败：" + detail);
                }
            }

            LastError = "打开设备失败，Win32 错误码 " + error;
            _handle?.Dispose();
            _handle = null;
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _handle = null;
            return false;
        }
    }

    private bool TryOpenDevice()
    {
        _handle?.Dispose();
        _handle = CreateFileW(DeviceName, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (_handle.IsInvalid)
        {
            _handle.Dispose();
            _handle = null;
            return false;
        }

        LastError = null;
        return true;
    }

    /// <summary>依次尝试常见的 WinRing0 服务名。</summary>
    private static bool TryStartDriver(out string detail)
    {
        detail = "";
        string[] candidates = { "R0TrafficMonitor", "WinRing0_1_2_0" };
        var errors = new List<string>();
        foreach (string name in candidates)
        {
            if (DriverService.TryStart(name, out string error))
            {
                detail = name;
                return true;
            }

            errors.Add(error);
        }

        detail = string.Join("；", errors);
        return false;
    }

    private static void LogDriver(string message)
    {
        if (_driverLogWritten)
            return;
        _driverLogWritten = true;
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "error.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} CPU 温度: {message}\r\n");
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>读 CPU 温度（摄氏度），失败返回 null。</summary>
    public double? Read()
    {
        if (!EnsureOpen() || _handle == null)
            return null;

        // 1) 整包温度 IA32_PACKAGE_THERM_STATUS(0x1A2)：bit11 是有效位，bits16-22 是距 TjMax 的余量
        if (TryReadMsr(MsrPackageThermStatus, out ulong package))
        {
            LastRaw = package;
            if ((package & (1UL << 11)) != 0)
            {
                double margin = (package >> 16) & 0x7F;
                if (margin > 0 && margin < 100)
                    return Math.Round(TjMax - margin, 1);
            }
        }

        // 2) 当前核心 IA32_THERM_STATUS(0x19C)：bit31 是有效位，同样取余量
        if (TryReadMsr(MsrCoreThermStatus, out ulong core))
        {
            LastRaw = core;
            if ((core & (1UL << 31)) != 0)
            {
                double margin = (core >> 16) & 0x7F;
                if (margin > 0 && margin < 100)
                    return Math.Round(TjMax - margin, 1);
            }
        }

        return null;
    }

    private bool TryReadMsr(uint index, out ulong value)
    {
        value = 0;
        if (_handle == null || _handle.IsInvalid)
            return false;
        try
        {
            uint input = index;
            if (!DeviceIoControl(_handle, IoctlReadMsr, ref input, sizeof(uint), out ulong output, sizeof(ulong),
                    out uint _, IntPtr.Zero))
            {
                LastError = "读 MSR 失败，Win32 错误码 " + Marshal.GetLastWin32Error();
                return false;
            }

            value = output;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
        _handle?.Dispose();
        _handle = null;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, ref uint inBuffer,
        uint inBufferSize, out ulong outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);
}




