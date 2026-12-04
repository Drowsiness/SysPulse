using System.Runtime.InteropServices;

namespace SysPulse.Support;

/// <summary>
/// 启动内核驱动服务（这里用于 WinRing0：TrafficMonitor 安装的 R0TrafficMonitor）。
/// 背景：TrafficMonitor 运行时才会加载该驱动，退出后服务被停止，设备节点随之消失。
/// SysPulse 只依赖这个已安装的驱动读 MSR，所以设备不见了就自己把服务拉起来。
/// </summary>
internal static class DriverService
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ErrorServiceAlreadyRunning = 1056;

    /// <summary>尝试启动服务；已运行也视为成功。</summary>
    public static bool TryStart(string serviceName, out string error)
    {
        error = "";
        IntPtr manager = IntPtr.Zero;
        IntPtr service = IntPtr.Zero;

        try
        {
            manager = OpenSCManagerW(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero)
            {
                error = "打开服务管理器失败（错误码 " + Marshal.GetLastWin32Error() + "）";
                return false;
            }

            service = OpenServiceW(manager, serviceName, ServiceStart | ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                error = "找不到服务 " + serviceName + "（错误码 " + Marshal.GetLastWin32Error() + "）";
                return false;
            }

            if (StartServiceW(service, 0, IntPtr.Zero))
                return true;

            int code = Marshal.GetLastWin32Error();
            if (code == ErrorServiceAlreadyRunning)
                return true;

            error = "启动服务 " + serviceName + " 失败（错误码 " + code + "）";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (service != IntPtr.Zero)
                CloseServiceHandle(service);
            if (manager != IntPtr.Zero)
                CloseServiceHandle(manager);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool StartServiceW(IntPtr service, uint argCount, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
