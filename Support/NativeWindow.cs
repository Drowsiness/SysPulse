using System.Runtime.InteropServices;
using System.Text;

namespace SysPulse.Support;

/// <summary>窗口相关的原生辅助方法：鼠标穿透、全屏检测。</summary>
internal static class NativeWindow
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int maxCount);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);

    public static void SetClickThrough(IntPtr hwnd, bool enabled)
    {
        if (hwnd == IntPtr.Zero)
            return;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        int updated = enabled
            ? style | WS_EX_TRANSPARENT | WS_EX_LAYERED
            : style & ~WS_EX_TRANSPARENT;
        if (updated != style)
            SetWindowLong(hwnd, GWL_EXSTYLE, updated);
    }

    public static void HideFromAltTab(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TOOLWINDOW);
    }

    /// <summary>前台窗口是否覆盖了整个显示器（全屏游戏 / 全屏视频）。</summary>
    public static bool IsFullscreenForeground(IntPtr excludeHwnd)
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == excludeHwnd)
                return false;
            if (!IsWindowVisible(fg))
                return false;

            var className = new StringBuilder(256);
            GetClassName(fg, className, className.Capacity);
            string cls = className.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "ApplicationFrameWindow")
                return false;

            if (!GetWindowRect(fg, out RECT rect))
                return false;

            IntPtr monitor = MonitorFromWindow(fg, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info))
                return false;

            const int tolerance = 2;
            return rect.Left <= info.rcMonitor.Left + tolerance
                   && rect.Top <= info.rcMonitor.Top + tolerance
                   && rect.Right >= info.rcMonitor.Right - tolerance
                   && rect.Bottom >= info.rcMonitor.Bottom - tolerance;
        }
        catch
        {
            return false;
        }
    }
}
