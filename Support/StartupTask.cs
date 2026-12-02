using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace SysPulse.Support;

/// <summary>
/// 开机自启。为了能出现在「任务管理器 → 启动应用」里，并且用户可以在那里手动关掉：
///   · 注册表 HKCU\...\Run 写一项 SysPulse（指向无窗口启动器 SysPulseLauncher.exe）；
///   · 启动器通过计划任务把主程序以管理员身份拉起来（免 UAC）；
///   · 计划任务本身没有登录触发器，只在被调用时运行，避免和 Run 项重复启动；
///   · 同时读取 StartupApproved 的禁用标记，任务管理器关掉后这里能同步显示为「未启用」。
/// </summary>
internal static class StartupTask
{
    private const string TaskName = "SysPulse";
    private const string ValueName = "SysPulse";
    private const string LauncherName = "SysPulseLauncher.exe";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovalKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>是否有过自启动配置（Run 项或任务管理器的启用/禁用记录）。</summary>
    public static bool HasConfiguration()
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (run?.GetValue(ValueName) != null)
                return true;

            using RegistryKey? approval = Registry.CurrentUser.OpenSubKey(ApprovalKeyPath);
            return approval?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前是否真的会开机启动（Run 项存在且没有被任务管理器禁用）。</summary>
    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (run?.GetValue(ValueName) == null)
                return false;

            return !IsDisabledByTaskManager();
        }
        catch
        {
            return false;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            if (enabled)
            {
                EnsureTask();
                using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
                run.SetValue(ValueName, BuildRunCommand(), RegistryValueKind.String);
                ClearDisabledFlag();
            }
            else
            {
                using (RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    run?.DeleteValue(ValueName, false);

                ClearDisabledFlag();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Startup task failed: " + ex.Message);
            LogFailure(ex);
        }
    }

    private static bool IsDisabledByTaskManager()
    {
        try
        {
            using RegistryKey? approval = Registry.CurrentUser.OpenSubKey(ApprovalKeyPath);
            if (approval?.GetValue(ValueName) is byte[] data && data.Length > 0)
                return (data[0] & 1) != 0; // 奇数 = 已禁用

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void ClearDisabledFlag()
    {
        try
        {
            using RegistryKey approval = Registry.CurrentUser.CreateSubKey(ApprovalKeyPath, true);
            approval.SetValue(ValueName, new byte[12] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                RegistryValueKind.Binary);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>优先用启动器（名字/图标正常），没有就退回 schtasks 命令。</summary>
    private static string BuildRunCommand()
    {
        string launcher = Path.Combine(AppContext.BaseDirectory, LauncherName);
        if (File.Exists(launcher))
            return "\"" + launcher + "\"";

        return "schtasks.exe /Run /TN \"" + TaskName + "\"";
    }

    /// <summary>建立一个「只在被调用时运行」的提权任务：没有登录触发器，避免和 Run 项重复启动。</summary>
    private static void EnsureTask()
    {
        string exe = Environment.ProcessPath ?? "";
        if (string.IsNullOrEmpty(exe))
            return;

        // 日期格式随区域变化，先试 yyyy/MM/dd（本机验证可用），失败再退回区域短日期
        string[] dates =
        {
            DateTime.Now.AddYears(50).ToString("yyyy/MM/dd"),
            DateTime.Now.AddYears(50).ToString("d")
        };

        foreach (string date in dates)
        {
            if (RunSchTasks("/Create", date, exe))
                return;
        }
    }

    private static bool RunSchTasks(string action, string date, string exe)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            psi.ArgumentList.Add(action);
            psi.ArgumentList.Add("/TN");
            psi.ArgumentList.Add(TaskName);
            psi.ArgumentList.Add("/TR");
            psi.ArgumentList.Add("\"" + exe + "\"");
            psi.ArgumentList.Add("/SC");
            psi.ArgumentList.Add("ONCE");
            psi.ArgumentList.Add("/ST");
            psi.ArgumentList.Add("00:00");
            psi.ArgumentList.Add("/SD");
            psi.ArgumentList.Add(date);
            psi.ArgumentList.Add("/RL");
            psi.ArgumentList.Add("HIGHEST");
            psi.ArgumentList.Add("/F");

            using Process? process = Process.Start(psi);
            if (process == null)
                return false;

            process.WaitForExit(8000);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is SecurityException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void LogFailure(Exception ex)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "error.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} 开机自启设置失败: {ex.Message}\r\n");
        }
        catch
        {
            // ignore
        }
    }
}
