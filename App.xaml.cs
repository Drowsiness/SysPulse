using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SysPulse.Models;
using SysPulse.Sensors;
using SysPulse.Support;
using SysPulse.Ui;

namespace SysPulse;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private SensorHub? _hub;
    private TrayIcon? _tray;
    private MainWindow? _widget;
    private TaskbarBarWindow? _taskbarBar;
    private SensorSnapshot? _lastSnapshot;

    public AppSettings Settings { get; private set; } = new();
    public string SettingsPath { get; private set; } = "";
    public SensorHub? Hub => _hub;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\SysPulse.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // 小窗口 + 逐像素透明：软件渲染更稳定，也避免混合显卡切换时分层窗口整块空白
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        SettingsPath = AppSettings.DefaultPath;
        Settings = AppSettings.Load(SettingsPath);

        DispatcherUnhandledException += OnUnhandledException;

        // 启动时清理一次性能日志（只保留最近 48 小时）
        PerfProbe.Initialize();

        // 开机自启：首次运行默认开启；之后以「任务管理器 → 启动应用」里的实际状态为准
        if (!StartupTask.HasConfiguration())
            StartupTask.Set(true);
        Settings.StartWithWindows = StartupTask.IsEnabled();

        _widget = new MainWindow();
        MainWindow = _widget;
        _widget.Show();

        ApplyDisplayMode();

        _hub = new SensorHub();
        _hub.Updated += OnSnapshot;
        _hub.Start(Settings);

        if (Settings.ShowTrayIcon)
            CreateTrayIcon();

        if (!SensorHub.IsElevated)
        {
            // 非管理员运行时温度项不可用，给出一次说明
            _widget.ToolTip = "以普通权限运行：CPU / 主板 / 硬盘温度需要管理员权限才能读取。";
        }

        if (e.Args.Contains("--dump-sensors"))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    string path = Path.Combine(AppContext.BaseDirectory, "sensors.txt");
                    File.WriteAllText(path, SensorDiagnostics.Dump(), System.Text.Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "error.log"), ex + "\r\n");
                }

                Shutdown();
            }));
        }


#if DEBUG
        if (e.Args.Contains("--settings"))
            Dispatcher.BeginInvoke(new Action(ShowSettings));
        if (e.Args.Contains("--diag"))
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(DumpDiagnostics));
        if (e.Args.Contains("--testwin"))
            Dispatcher.BeginInvoke(new Action(ShowTestWindow));
        if (e.Args.Contains("--testwf"))
            Dispatcher.BeginInvoke(new Action(ShowTestWinForms));
        if (e.Args.Contains("--menu"))
            Dispatcher.BeginInvoke(new Action(() => ShowContextMenu(new Point(2400, 1425))));
#endif
    }

#if DEBUG
    private void ShowTestWinForms()
    {
        var form = new System.Windows.Forms.Form
        {
            Text = "WinForms 测试",
            Width = 470,
            Height = 640,
            StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen,
            BackColor = System.Drawing.Color.FromArgb(19, 27, 39),
            ForeColor = System.Drawing.Color.White
        };
        form.Controls.Add(new System.Windows.Forms.Label
        {
            Text = "WinForms Window 470x640\n测试渲染是否正常",
            ForeColor = System.Drawing.Color.White,
            Location = new System.Drawing.Point(30, 30),
            Size = new System.Drawing.Size(400, 120),
            Font = new System.Drawing.Font("Microsoft YaHei UI", 14)
        });
        form.Controls.Add(new System.Windows.Forms.CheckBox
        {
            Text = "测试复选框",
            ForeColor = System.Drawing.Color.White,
            Location = new System.Drawing.Point(30, 180),
            Size = new System.Drawing.Size(200, 30)
        });
        form.Show();
    }
#endif

#if DEBUG
    private void ShowTestWindow()
    {
        var win = new Window
        {
            Width = 470,
            Height = 650,
            Left = 1200,
            Top = 300,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            Content = new System.Windows.Controls.Border
            {
                Background = new SolidColorBrush(Color.FromRgb(30, 40, 60)),
                BorderBrush = Brushes.Red,
                BorderThickness = new Thickness(3),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = "TEST WINDOW 470x650",
                    Foreground = Brushes.White,
                    FontSize = 30,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        win.Show();
    }
#endif

#if DEBUG
    private void DumpDiagnostics()
    {
        var log = Path.Combine(AppContext.BaseDirectory, "diag.txt");
        try
        {
            foreach (Window w in Windows)
            {
                var content = w.Content as FrameworkElement;
                File.AppendAllText(log,
                    $"{w.GetType().Name}: Visible={w.IsVisible} Width={w.Width} Height={w.Height} " +
                    $"Actual={w.ActualWidth}x{w.ActualHeight} Dpi={VisualTreeHelper.GetDpi(w).DpiScaleX} " +
                    $"Left={w.Left} Top={w.Top} Content={(content?.ActualWidth ?? -1)}x{(content?.ActualHeight ?? -1)}\n");
            }
            File.AppendAllText(log, "---\n");
        }
        catch (Exception ex)
        {
            File.AppendAllText(log, "DIAG FAIL: " + ex + "\n");
        }
    }
#endif

    private void OnSnapshot(SensorSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (Settings.DisplayMode == DisplayMode.Taskbar)
            {
                _taskbarBar?.Apply(snapshot);
                if (_widget?.IsVisible == true)
                    _widget.ApplySnapshot(snapshot);
            }
            else
            {
                _widget?.ApplySnapshot(snapshot);
            }
        }));
    }

    private void EnsureTaskbarBar()
    {
        if (_taskbarBar != null)
            return;

        _taskbarBar = new TaskbarBarWindow(Settings);
        _taskbarBar.SpaceAvailableChanged += OnTaskbarSpaceChanged;
        _taskbarBar.StartMonitoring();
        if (_lastSnapshot != null)
            _taskbarBar.Apply(_lastSnapshot);
    }

    /// <summary>任务栏条放不下时自动回退到悬浮窗，空间恢复后再切回来。</summary>
    private void OnTaskbarSpaceChanged(bool available)
    {
        if (Settings.DisplayMode != DisplayMode.Taskbar)
            return;

        if (available)
        {
            _widget?.Hide();
        }
        else
        {
            if (_lastSnapshot != null && _widget != null)
                _widget.ApplySnapshot(_lastSnapshot);
            _widget?.Show();
        }
    }

    /// <summary>托盘左键：悬浮窗 ⇄ 任务栏条；任务栏没空间时不响应。</summary>
    private void OnTrayClick()
    {
        if (Settings.DisplayMode == DisplayMode.Taskbar)
        {
            Settings.DisplayMode = DisplayMode.Floating;
        }
        else
        {
            EnsureTaskbarBar();
            if (!_taskbarBar!.CheckSpaceNow())
                return; // 任务栏空间不足，忽略这次切换

            Settings.DisplayMode = DisplayMode.Taskbar;
        }

        Persist();
        ApplyDisplayMode();
    }

    /// <summary>在「悬浮窗」和「任务栏内嵌条」之间切换。</summary>
    public void ApplyDisplayMode()
    {
        EnsureTaskbarBar();

        if (Settings.DisplayMode == DisplayMode.Taskbar)
        {
            _taskbarBar!.UpdateSettings(Settings);
            _taskbarBar.AutoShow = true;
            if (_lastSnapshot != null)
                _taskbarBar.Apply(_lastSnapshot);

            if (_taskbarBar.SpaceAvailable)
                _widget?.Hide();
        }
        else
        {
            _taskbarBar!.AutoShow = false;
            _taskbarBar.Hide();
            _widget?.Show();
            if (_lastSnapshot != null)
                _widget?.ApplySnapshot(_lastSnapshot);
        }
    }

    private void CreateTrayIcon()
    {
        _tray = new TrayIcon(OnTrayClick, point =>
        {
            double scale = _widget != null ? VisualTreeHelper.GetDpi(_widget).DpiScaleX : 1.0;
            ShowContextMenu(new Point(point.X / scale, point.Y / scale));
        });
    }

    public void ShowContextMenu(Point screenPoint)
    {
        var entries = new List<MenuEntry>
        {
            MenuEntry.Item("置顶显示", () =>
            {
                Settings.AlwaysOnTop = !Settings.AlwaysOnTop;
                Persist();
                _widget?.ApplySettings();
            }, Settings.AlwaysOnTop),

            MenuEntry.Item("锁定位置", () =>
            {
                Settings.LockPosition = !Settings.LockPosition;
                Persist();
            }, Settings.LockPosition),

            MenuEntry.Item(_widget?.IsVisible == true ? "隐藏悬浮窗" : "显示悬浮窗", () => _widget?.ToggleVisibility()),
            MenuEntry.Item(Settings.DisplayMode == DisplayMode.Taskbar ? "切换为悬浮窗" : "切换为任务栏条", () =>
            {
                Settings.DisplayMode = Settings.DisplayMode == DisplayMode.Taskbar
                    ? DisplayMode.Floating
                    : DisplayMode.Taskbar;
                Persist();
                ApplyDisplayMode();
            }),
            MenuEntry.Separator,
            MenuEntry.Item("设置…", ShowSettings),
            MenuEntry.Item("任务管理器", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "taskmgr.exe",
                UseShellExecute = true
            })),
            MenuEntry.Separator,
            MenuEntry.Item("退出", ExitApp)
        };

        var menu = new MenuWindow(entries);
        menu.ShowAt(screenPoint);
    }

    public void ShowSettings()
    {
        if (_widget == null)
            return;

        using var form = new SettingsForm(Settings.Clone());
        if (form.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            Settings = form.Result;
            Settings.Normalize();
            Persist();
            _widget.ApplySettings();
            _hub?.UpdateSettings(Settings);
            _taskbarBar?.UpdateSettings(Settings);
            ApplyDisplayMode();

            if (Settings.ShowTrayIcon && _tray == null)
                CreateTrayIcon();
            else if (!Settings.ShowTrayIcon && _tray != null)
            {
                _tray.Dispose();
                _tray = null;
            }
        }
    }

    public void Persist() => Settings.Save(SettingsPath);

    public void ExitApp()
    {
        _hub?.Stop();
        _hub?.Dispose();
        _hub = null;
        _tray?.Dispose();
        _tray = null;

        if (_widget != null)
        {
            _widget.SavePosition();
            Persist();
            _widget.Close();
        }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hub?.Dispose();
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            string log = Path.Combine(AppContext.BaseDirectory, "error.log");
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e.Exception}\r\n");
        }
        catch
        {
            // ignore
        }

        e.Handled = true;
    }
}









