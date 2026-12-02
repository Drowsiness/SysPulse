using System.Diagnostics;

namespace SysPulseLauncher;

/// <summary>
/// 开机启动用的无窗口启动器：通过计划任务把 SysPulse 以管理员身份拉起来，不弹 UAC。
/// 之所以单独做一个 exe，是为了让任务管理器的「启动应用」里显示的是一条正常的 SysPulse 项，
/// 而不是 schtasks.exe 或带参数的命令行。
/// </summary>
internal static class Program
{
    private static void Main()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add("/Run");
            psi.ArgumentList.Add("/TN");
            psi.ArgumentList.Add("SysPulse");

            using Process? process = Process.Start(psi);
            process?.WaitForExit(5000);
        }
        catch
        {
            // 启动失败时保持安静：用户手动启动也能用
        }
    }
}