using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SysPulse.Support;

/// <summary>
/// 托盘图标：直接用 Shell_NotifyIcon，不依赖 System.Windows.Forms。
/// 左键单击 → 回调；右键 → 回调（带光标位置，物理像素）。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_TRAYICON = 0x8000 + 1;   // WM_APP + 1
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONDBLCLK = 0x0203;

    private const uint NIM_ADD = 0x00;
    private const uint NIM_MODIFY = 0x01;
    private const uint NIM_DELETE = 0x02;

    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_TIP = 0x04;

    private readonly HwndSource _window;
    private readonly IntPtr _icon;
    private readonly Action _onClick;
    private readonly Action<Point> _onContextMenu;
    private DateTime _lastClick = DateTime.MinValue;
    private bool _added;

    public TrayIcon(Action onPrimaryClick, Action<Point> onContextMenu)
    {
        _onClick = onPrimaryClick;
        _onContextMenu = onContextMenu;

        _window = new HwndSource(new HwndSourceParameters("SysPulseTrayWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0x00000080 /* WS_EX_TOOLWINDOW */
        });
        _window.AddHook(WndProc);

        _icon = LoadAppIcon();
        _added = AddIcon();
    }

    private bool AddIcon()
    {
        var data = CreateData();
        if (Shell_NotifyIconW(NIM_ADD, ref data))
            return true;

        WriteLog("Shell_NotifyIcon(NIM_ADD) 失败");
        return false;
    }

    private NOTIFYICONDATA CreateData()
    {
        return new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _window.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _icon,
            szTip = "SysPulse 系统状态监视器"
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_TRAYICON)
            return IntPtr.Zero;

        int evt = lParam.ToInt32() & 0xFFFF;
        switch (evt)
        {
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                // 双击会连发两次 UP，做个 400ms 去抖
                if (DateTime.UtcNow - _lastClick < TimeSpan.FromMilliseconds(400))
                    break;
                _lastClick = DateTime.UtcNow;
                _onClick();
                handled = true;
                break;

            case WM_RBUTTONUP:
                GetCursorPos(out POINT pt);
                _onContextMenu(new Point(pt.X, pt.Y));
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private static IntPtr LoadAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                ExtractIconExW(exe, 0, out _, out IntPtr small, 1);
                if (small != IntPtr.Zero)
                    return small;
            }
        }
        catch
        {
            // ignore
        }

        return LoadIconW(IntPtr.Zero, 0x7F00 /* IDI_APPLICATION */);
    }

    private static void WriteLog(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(AppContext.BaseDirectory, "error.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} 托盘: {message} (err={Marshal.GetLastWin32Error()})\r\n");
        }
        catch
        {
            // ignore
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData();
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _added = false;
        }

        if (_icon != IntPtr.Zero)
            DestroyIcon(_icon);

        _window.RemoveHook(WndProc);
        _window.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int ExtractIconExW(string file, int index, out IntPtr large, out IntPtr small, int count);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);
}
