using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SysPulse.Models;
using SysPulse.Sensors;

namespace SysPulse.Ui;

/// <summary>
/// 任务栏内嵌条。按可用横向空间四级自适应：
///   3 列（6 项）→ 2 列（CPU/内存/上下行）→ 1 列（只显示上下行）→ 放不下就隐藏。
/// 窗口无边框、背景透明、鼠标穿透，内容始终右对齐贴着托盘。
/// </summary>
public sealed class TaskbarBarWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const double ColumnGap = 8;
    private const double BarPadding = 18;
    private const double GapTolerance = 6;

    private AppSettings _settings;
    private readonly List<(StackPanel Cell, TextBlock Value)> _allItems = new();
    private readonly List<FrameworkElement> _shown = new();

    private StackPanel? _cpuCell, _memoryCell, _upCell, _downCell;

    private readonly TextBlock _cpu = NewValue(), _memory = NewValue(), _gpu = NewValue();
    private readonly TextBlock _up = NewValue(), _down = NewValue();
    private readonly TextBlock _cpuTemp = NewValue(), _gpuTemp = NewValue(), _diskTemp = NewValue(), _boardTemp = NewValue();
    private readonly TextBlock _cpuFreq = NewValue(), _vram = NewValue(), _gpuClock = NewValue();
    private readonly Grid _grid;
    private readonly Border _shell;
    private readonly DispatcherTimer _positionTimer;

    private int _tier = 3;              // 当前档位列数：3 / 2 / 1；0 表示放不下
    private bool _uiaRunning;
    private int _uiaTick;
    private int _buttonRightLimit = -1;

    // 各档位宽度（预计算，用于判断空间）
    private double _width3 = 195, _width2 = 132, _width1 = 80;

    /// <summary>是否允许自动显示（悬浮窗模式下由外部置 false）。</summary>
    public bool AutoShow { get; set; } = true;

    /// <summary>最近一次测量：任务栏是否有空间显示至少一列。</summary>
    public bool SpaceAvailable { get; private set; }

    /// <summary>空间可用性变化。</summary>
    public event Action<bool>? SpaceAvailableChanged;

    public TaskbarBarWindow(AppSettings settings)
    {
        _settings = settings;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        ShowActivated = false;
        Width = 195;
        Height = 42;

        _grid = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        for (int c = 0; c < 3; c++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < 2; r++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _shell = new Border
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 3, 6, 3),
            Child = _grid
        };

        Content = _shell;

_positionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _positionTimer.Tick += (_, _) =>
        {
            // 悬浮窗模式下任务栏条不显示，没必要每次都查，降一半频率
            if (!AutoShow && (_uiaTick++ & 1) == 0)
                return;
            RefreshTaskbarAvoidance();
        };
        Closed += (_, _) => _positionTimer.Stop();
    }

    /// <summary>创建窗口句柄并开始后台测量（不显示窗口）。</summary>
    public void StartMonitoring()
    {
        new WindowInteropHelper(this).EnsureHandle();
        BuildItems();
        RefreshTaskbarAvoidance();
        _positionTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
    }

    private static TextBlock NewValue() => new()
    {
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Brushes.White
    };

    private static TextBlock NewLabel(string text) => new()
    {
        Text = text,
        FontSize = 9.5,
        Margin = new Thickness(0, 0, 3, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 0xE8, 0xEE, 0xF8))
    };

    private double MeasureText(string text, double fontSize, FontWeight weight)
    {
        try
        {
            var typeface = new Typeface(FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, fontSize, Brushes.White, 1.0);
            return formatted.WidthIncludingTrailingWhitespace;
        }
        catch
        {
            return text.Length * fontSize * 0.6;
        }
    }

    private StackPanel AddItem(string label, TextBlock value, string capacity)
    {
        var cell = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var labelBlock = NewLabel(label);
        cell.Children.Add(labelBlock);
        cell.Children.Add(value);

        // 按“最宽可能的数值”预留宽度，数字变化时列宽不变
        cell.MinWidth = MeasureText(label, labelBlock.FontSize, FontWeights.Normal)
                        + labelBlock.Margin.Right
                        + MeasureText(capacity, value.FontSize, value.FontWeight);

        _allItems.Add((cell, value));
        return cell;
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        BuildItems();
        Rebuild();
        RefreshTaskbarAvoidance();
    }

    private void BuildItems()
    {
        // 先把旧单元格里的控件摘下来，避免“元素已经是另一个父元素的子元素”
        foreach (var (cell, _) in _allItems)
            cell.Children.Clear();
        _grid.Children.Clear();
        _shown.Clear();
        _allItems.Clear();
        _cpuCell = _memoryCell = _upCell = _downCell = null;

        if (_settings.ShowCpu) _cpuCell = AddItem("CPU", _cpu, "100%");
        if (_settings.ShowMemory) _memoryCell = AddItem("内存", _memory, "100%");
        if (_settings.ShowGpu) AddItem("显卡", _gpu, "100%");
        if (_settings.ShowNetUp) _upCell = AddItem("↑", _up, "99.9M/s");
        if (_settings.ShowNetDown) _downCell = AddItem("↓", _down, "99.9M/s");
        if (_settings.ShowCpuFreq) AddItem("CPU", _cpuFreq, "5.40G");
        if (_settings.ShowVram) AddItem("显存", _vram, "16.0G");
        if (_settings.ShowGpuClock) AddItem("GPU", _gpuClock, "2500M");
        if (_settings.ShowCpuTemp) AddItem("CPU温", _cpuTemp, "100°C");
        if (_settings.ShowGpuTemp) AddItem("显卡温", _gpuTemp, "100°C");
        if (_settings.ShowDiskTemp) AddItem("硬盘温", _diskTemp, "100°C");
        if (_settings.ShowBoardTemp) AddItem("主板温", _boardTemp, "100°C");

        ComputeWidths();
        _shown.Clear();
        _grid.Children.Clear();
    }

    private double MinWidthOf(StackPanel? cell)
    {
        if (cell == null)
            return 0;
        foreach (var item in _allItems)
            if (ReferenceEquals(item.Cell, cell))
                return item.Cell.MinWidth;
        return cell.MinWidth;
    }

    /// <summary>预计算三档宽度。</summary>
    private void ComputeWidths()
    {
        var displayed = _allItems.Where(i => i.Value.Text != "--").ToList();

        // 3 列：前 6 项按行优先进列
        var w3 = new double[3];
        for (int i = 0; i < displayed.Count && i < 6; i++)
            w3[i % 3] = Math.Max(w3[i % 3], displayed[i].Cell.MinWidth);
        _width3 = BarPadding + w3[0] + ColumnGap + w3[1] + ColumnGap + w3[2];

        // 2 列：CPU / 内存 / ↑ / ↓
        double c0 = Math.Max(MinWidthOf(_cpuCell), MinWidthOf(_upCell));
        double c1 = Math.Max(MinWidthOf(_memoryCell), MinWidthOf(_downCell));
        _width2 = BarPadding + c0 + ColumnGap + c1;

        // 1 列：只放上下行
        _width1 = BarPadding + Math.Max(MinWidthOf(_upCell), MinWidthOf(_downCell));
    }

    public void Apply(SensorSnapshot s)
    {
        _cpu.Text = $"{s.CpuUsage:0}%";
        _cpu.Foreground = MainViewModel.BrushForApp(_settings.CpuColor);
        _memory.Text = $"{s.MemoryUsage:0}%";
        _memory.Foreground = MainViewModel.BrushForApp(_settings.MemoryColor);
        _gpu.Text = $"{s.GpuUsage:0}%";
        _gpu.Foreground = MainViewModel.BrushForApp(_settings.GpuColor);
        _up.Text = MainViewModel.FormatSpeedShort(s.UpBytesPerSec);
        _up.Foreground = MainViewModel.BrushForApp(_settings.NetUpColor);
        _down.Text = MainViewModel.FormatSpeedShort(s.DownBytesPerSec);
        _down.Foreground = MainViewModel.BrushForApp(_settings.NetDownColor);

        _cpuFreq.Text = s.CpuFrequencyMhz is { } f && f > 0 ? $"{f / 1000:0.00}G" : "--";
        _cpuFreq.Foreground = MainViewModel.BrushForApp(_settings.CpuColor);
        _vram.Text = s.VramTotalMB > 0 ? $"{s.VramUsedMB / 1024.0:0.0}G" : "--";
        _vram.Foreground = MainViewModel.BrushForApp(_settings.GpuColor);
        _gpuClock.Text = s.GpuClockMHz > 0 ? $"{s.GpuClockMHz}M" : "--";
        _gpuClock.Foreground = MainViewModel.BrushForApp(_settings.GpuColor);

        _cpuTemp.Text = MainViewModel.FormatTemp(s.CpuTemperature);
        _cpuTemp.Foreground = MainViewModel.TempBrushForApp(s.CpuTemperature, _settings.CpuTempWarn, _settings.HeatColorForTemp);
        _gpuTemp.Text = MainViewModel.FormatTemp(s.GpuTemperature);
        _gpuTemp.Foreground = MainViewModel.TempBrushForApp(s.GpuTemperature, _settings.GpuTempWarn, _settings.HeatColorForTemp);
        _diskTemp.Text = MainViewModel.FormatTemp(s.DiskTemperature);
        _diskTemp.Foreground = MainViewModel.TempBrushForApp(s.DiskTemperature, 70, _settings.HeatColorForTemp);
        _boardTemp.Text = MainViewModel.FormatTemp(s.BoardTemperature);
        _boardTemp.Foreground = MainViewModel.TempBrushForApp(s.BoardTemperature, 70, _settings.HeatColorForTemp);

        ComputeWidths();
        // 分层窗口（AllowsTransparency）对“纯文本变化”的增量重绘并不可靠，
        // 切到任务栏条后可能只画出标签、数值不刷新；每次应用时强制重建子元素即可。
        Rebuild(force: true);
        UpdatePosition();
    }

    /// <summary>按当前档位重建网格内容。</summary>
    private void Rebuild(bool force = false)
    {
        List<StackPanel> wanted = SelectCells(_tier);
        if (!force && wanted.Count == _shown.Count && wanted.Zip(_shown).All(p => ReferenceEquals(p.First, p.Second)))
        {
            Relayout();
            return;
        }

        _shown.Clear();
        _grid.Children.Clear();
        int cols = Math.Max(1, _tier);
        for (int i = 0; i < wanted.Count; i++)
        {
            int row = i / cols;
            int col = i % cols;
            var cell = wanted[i];
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            cell.HorizontalAlignment = HorizontalAlignment.Left;
            cell.Margin = new Thickness(0, 0, col == cols - 1 ? 0 : ColumnGap, 0);
            _grid.Children.Add(cell);
            _shown.Add(cell);
        }

        Relayout();
    }

    private List<StackPanel> SelectCells(int columns)
    {
        bool Available(StackPanel? cell) =>
            cell != null && _allItems.Any(i => ReferenceEquals(i.Cell, cell) && i.Value.Text != "--");

        if (columns >= 3)
            return _allItems.Where(i => i.Value.Text != "--").Take(6).Select(i => i.Cell).ToList();

        if (columns == 2)
        {
            var preferred = new List<StackPanel?> { _cpuCell, _memoryCell, _upCell, _downCell };
            var list = preferred.Where(Available).Cast<StackPanel>().Take(4).ToList();
            foreach (var item in _allItems)
            {
                if (list.Count >= 4)
                    break;
                if (item.Value.Text != "--" && !list.Contains(item.Cell))
                    list.Add(item.Cell);
            }
            return list;
        }

        var compact = new List<StackPanel?>();
        if (Available(_upCell)) compact.Add(_upCell);
        if (Available(_downCell)) compact.Add(_downCell);
        if (compact.Count == 0)
            return _allItems.Where(i => i.Value.Text != "--").Take(1).Select(i => i.Cell).ToList();
        return compact.Cast<StackPanel>().ToList();
    }

    private void Relayout()
    {
        _grid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        int cols = Math.Max(1, _tier);
        int rows = Math.Max(1, (int)Math.Ceiling(_shown.Count / (double)cols));
        double width = Math.Clamp(_grid.DesiredSize.Width + BarPadding, 60, 420);
        if (Math.Abs(Width - width) > 0.5)
            Width = width;

        double height = Math.Clamp(rows * 16 + 10, 26, 42);
        if (Math.Abs(Height - height) > 0.5)
            Height = height;
    }

    private void RefreshTaskbarAvoidance()
    {
        // 悬浮窗模式下任务栏条不显示，可以完全不查 UIA
        if (!AutoShow && _settings.AvoidOnlyInTaskbarMode)
            return;

        if (!_settings.TaskbarAutoAvoid
            || Environment.GetEnvironmentVariable("SYSPULSE_NO_UIA") == "1")
        {
            // 关闭避让：不查 UIA，固定用完整版贴托盘（可能压住任务栏按钮）
            _buttonRightLimit = -1;
            ApplyAvoidance();
            return;
        }

        if (_uiaRunning)
            return;
        _uiaRunning = true;

        Task.Run(() =>
        {
            int limit;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                limit = QueryTaskbarButtonsRight();
            }
            catch
            {
                limit = -1;
            }

            PerfProbe.Log("UIA.Query", sw.Elapsed.TotalMilliseconds, 100);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                _uiaRunning = false;
                _buttonRightLimit = limit;
                ApplyAvoidance();
            }));
        });
    }

    /// <summary>同步测量一次空间（托盘点击切模式前用，约 100ms）。</summary>
    public bool CheckSpaceNow()
    {
        if (_uiaRunning)
            return SpaceAvailable;

        try
        {
            _buttonRightLimit = QueryTaskbarButtonsRight();
        }
        catch
        {
            _buttonRightLimit = -1;
        }

        ApplyAvoidance();
        return SpaceAvailable;
    }

    /// <summary>根据可用横向空间选择档位。</summary>
    private void ApplyAvoidance()
    {
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out RECT barRect))
            return;

        int rightLimit = barRect.Right - 12;
        IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out RECT trayRect) && trayRect.Left > 200)
            rightLimit = trayRect.Left - 8;

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double available = _buttonRightLimit > 0
            ? (rightLimit - (_buttonRightLimit + GapTolerance)) / dpi
            : double.MaxValue;
#if DEBUG
        if (int.TryParse(Environment.GetEnvironmentVariable("SYSPULSE_FAKE_AVAILABLE"), out int fake))
            available = fake;
#endif

        int tier;
        if (available >= _width3 + 1) tier = 3;
        else if (available >= _width2 + 1) tier = 2;
        else if (available >= _width1 + 1) tier = 1;
        else tier = 0;

        bool had = SpaceAvailable;
        SpaceAvailable = tier > 0;

        if (_tier != tier)
        {
            _tier = tier;
            _shown.Clear();
            _grid.Children.Clear();
        }

        if (tier == 0)
        {
            if (IsVisible)
                Hide();
        }
        else
        {
            Rebuild();
            if (AutoShow)
                UpdatePosition();
            else if (IsVisible)
                Hide();
        }

        if (had != SpaceAvailable)
            SpaceAvailableChanged?.Invoke(SpaceAvailable);
    }

    public void UpdatePosition()
    {
        if (!AutoShow || _tier == 0)
        {
            if (IsVisible)
                Hide();
            return;
        }

        try
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero)
                return;
            if (!GetWindowRect(taskbar, out RECT barRect))
                return;

            int taskbarHeight = barRect.Bottom - barRect.Top;
            if (taskbarHeight <= 4)
            {
                if (IsVisible)
                    Hide();
                return;
            }

            int rightLimit = barRect.Right - 12;
            IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray != IntPtr.Zero && GetWindowRect(tray, out RECT trayRect) && trayRect.Left > 200)
                rightLimit = trayRect.Left - 8;

            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double height = Math.Min(Height, taskbarHeight - 6);

            double left = Math.Max(0, (rightLimit - Width) / dpi);
            double top = (barRect.Top + (taskbarHeight - height) / 2.0) / dpi;

            // 位置没变就不要重复移动窗口（每次移动都会触发一次 DWM 合成）
            if (Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5)
            {
                Left = left;
                Top = top;
            }

            if (!IsVisible)
                Show();
        }
        catch
        {
            // 任务栏结构变化时忽略
        }
    }

    private static int QueryTaskbarButtonsRight()
    {
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out RECT barRect))
            return -1;

        int trayLeft = barRect.Right;
        IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out RECT trayRect) && trayRect.Left > 200)
            trayLeft = trayRect.Left;

        var root = AutomationElement.RootElement;
        if (root == null)
            return -1;

        var taskbarElement = root.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
        if (taskbarElement == null)
            return -1;

        var buttons = taskbarElement.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        if (buttons == null || buttons.Count == 0)
            return -1;

        double maxRight = 0;
        foreach (AutomationElement button in buttons)
        {
            Rect rect;
            try
            {
                rect = button.Current.BoundingRectangle;
            }
            catch
            {
                continue;
            }

            if (rect.IsEmpty || rect.Width < 8)
                continue;
            if (rect.Bottom <= barRect.Top + 2)
                continue;
            if (rect.Right >= trayLeft - 2)
                continue;
            if (rect.Right > maxRight)
                maxRight = rect.Right;
        }

        return maxRight > 0 ? (int)Math.Round(maxRight) : -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
}
