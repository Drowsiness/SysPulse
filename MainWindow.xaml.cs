using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SysPulse.Models;
using SysPulse.Sensors;
using SysPulse.Support;
using SysPulse.Ui;

namespace SysPulse;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly System.Windows.Threading.DispatcherTimer _fullscreenTimer;
    private readonly TextBlock _toolTipText = new()
    {
        Text = "",
        Foreground = new SolidColorBrush(Color.FromRgb(0xDC, 0xE4, 0xF0)),
        FontSize = 11.5,
        LineHeight = 18
    };
    private Point _dragStart;
    private bool _dragging;
    private bool _hiddenByFullscreen;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        var toolTip = new ToolTip
        {
            Content = _toolTipText,
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x16, 0x20, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
        };
        toolTip.Opened += (_, _) => _toolTipText.Text = _vm.BuildToolTipText();
        ToolTip = toolTip;
        ToolTipService.SetShowDuration(this, 60000);

        _fullscreenTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _fullscreenTimer.Tick += (_, _) => CheckFullscreen();
    }

    private App AppHost => (App)Application.Current;

    private AppSettings Settings => AppHost.Settings;

    // ---------------- 生命周期 ----------------

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ApplySettings();
        RestorePosition();
        _fullscreenTimer.Start();
        NativeWindow.HideFromAltTab(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _fullscreenTimer.Stop();
        SavePosition();
    }

    public void ApplySettings()
    {
        var s = Settings;
        Topmost = s.AlwaysOnTop;
        _vm.Apply(_vm.LastSnapshot ?? EmptySnapshot, s);
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        NativeWindow.SetClickThrough(hwnd, s.ClickThrough);
    }

    public void ApplySnapshot(SensorSnapshot snapshot)
    {
        _vm.LastSnapshot = snapshot;
        _vm.Apply(snapshot, Settings);
    }

    public void RestorePosition()
    {
        var s = Settings;
        Rect area = SystemParameters.WorkArea;
        // 默认放在右下角、任务栏上方一点，避免和原 TrafficMonitor 浮窗完全重叠
        double defaultX = area.Right - Width - 18;
        double defaultY = area.Bottom - Height - 118;
        double x = double.IsNaN(s.X) ? defaultX : s.X;
        double y = double.IsNaN(s.Y) ? defaultY : s.Y;

        // 防止换显示器后窗口跑到屏幕外
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;
        if (x < virtualLeft || x > virtualRight - 60 || y < virtualTop || y > virtualBottom - 40)
        {
            x = defaultX;
            y = defaultY;
        }

        Left = x;
        Top = y;
    }

    public void SavePosition()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top))
            return;
        Settings.X = Left;
        Settings.Y = Top;
    }

    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show();
            _hiddenByFullscreen = false;
        }
    }

    // ---------------- 交互 ----------------

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            OpenTaskManager();
            return;
        }

        _dragStart = e.GetPosition(this);
        _dragging = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging || Settings.LockPosition || e.LeftButton != MouseButtonState.Pressed)
            return;

        Point now = e.GetPosition(this);
        if (Math.Abs(now.X - _dragStart.X) < 4 && Math.Abs(now.Y - _dragStart.Y) < 4)
            return;

        _dragging = true;
        try
        {
            DragMove();
        }
        catch
        {
            // 拖拽被打断时忽略
        }
        finally
        {
            _dragging = false;
            SavePosition();
        }
    }

    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var screen = PointToScreen(e.GetPosition(this));
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var point = new Point(screen.X / dpi, screen.Y / dpi);
        AppHost.ShowContextMenu(point);
    }

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        AnimateGlow(0.55);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        AnimateGlow(0);
    }

    private void AnimateGlow(double target)
    {
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        HoverGlow.BeginAnimation(OpacityProperty, animation);
    }

    private void OpenTaskManager()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "taskmgr.exe",
                UseShellExecute = true
            });
        }
        catch
        {
            // ignore
        }
    }

    // ---------------- 全屏自动隐藏 ----------------

    private void CheckFullscreen()
    {
        if (!Settings.HideWhenFullscreen)
        {
            if (_hiddenByFullscreen)
            {
                Show();
                _hiddenByFullscreen = false;
            }
            return;
        }

        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        bool fullscreen = NativeWindow.IsFullscreenForeground(hwnd);

        if (fullscreen && IsVisible)
        {
            Hide();
            _hiddenByFullscreen = true;
        }
        else if (!fullscreen && _hiddenByFullscreen)
        {
            Show();
            _hiddenByFullscreen = false;
        }
    }

    private static readonly SensorSnapshot EmptySnapshot = new();

    public void FlashMenuNotice(string _)
    {
        // 预留：淡入提示
    }
}

