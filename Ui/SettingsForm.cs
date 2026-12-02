using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SysPulse.Models;
using SysPulse.Support;

namespace SysPulse.Ui;

/// <summary>
/// 设置窗口用 WinForms 实现：这台机器上 WPF 分层窗口在 DWM 合成时有渲染异常，
/// GDI 窗口则完全正常，所以设置面板走 WinForms，外观仍然按深色主题绘制。
/// </summary>
public sealed class SettingsForm : Form
{
    private static readonly Color BackColorDark = Color.FromArgb(19, 27, 39);
    private static readonly Color PanelColor = Color.FromArgb(26, 36, 52);
    private static readonly Color TextColor = Color.FromArgb(220, 228, 240);
    private static readonly Color MutedColor = Color.FromArgb(139, 151, 168);
    private static readonly Color AccentColor = Color.FromArgb(94, 234, 212);

    private readonly CheckBox _chkCpu, _chkMemory, _chkGpu, _chkUp, _chkDown, _chkCpuTemp, _chkGpuTemp, _chkDiskTemp, _chkBoardTemp;
    private readonly CheckBox _chkCpuFreq, _chkVram, _chkGpuClock;
    private readonly CheckBox _chkBars, _chkHeat, _chkTopmost, _chkLock, _chkFullscreen, _chkTray, _chkClickThrough, _chkAutoStart;
    private readonly RadioButton _rbFloating, _rbTaskbar;
    private readonly CheckBox _chkAutoAvoid;
    private readonly CheckBox _chkAvoidOnlyTaskbar;
    private readonly RadioButton _rb1, _rb2, _rb5, _rbAuto, _rbDiscrete, _rbIntegrated;
    private readonly FlatSlider _tbOpacity;
    private readonly FlatSlider _tbFont;
    private readonly Label _lblOpacity, _lblFont;
    private readonly bool _autoStartWas;

    public AppSettings Result { get; private set; } = new();

    public SettingsForm(AppSettings settings)
    {
        _autoStartWas = settings.StartWithWindows;

        Text = "SysPulse 设置";
        ClientSize = new Size(470, 772);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BackColorDark;
        ForeColor = TextColor;
        Font = new Font("Microsoft YaHei UI", 9F);
        ShowInTaskbar = false;
        TopMost = true;

        int y = 16;
        AddSection("显示项目", 8, ref y);

        _chkCpu = AddCheck("CPU 使用率", 8, y);
        _chkMemory = AddCheck("内存使用率", 158, y);
        _chkGpu = AddCheck("显卡使用率", 308, y);
        y += 28;
        _chkUp = AddCheck("上传速度", 8, y);
        _chkDown = AddCheck("下载速度", 158, y);
        _chkCpuTemp = AddCheck("CPU 温度", 308, y);
        y += 28;
        _chkGpuTemp = AddCheck("显卡温度", 8, y);
        _chkDiskTemp = AddCheck("硬盘温度", 158, y);
        _chkBoardTemp = AddCheck("主板温度", 308, y);
        y += 28;
        _chkCpuFreq = AddCheck("CPU 频率", 8, y);
        _chkVram = AddCheck("显存占用", 158, y);
        _chkGpuClock = AddCheck("显卡频率", 308, y);
        y += 34;

        AddSection("外观", 8, ref y);

        AddLabel("背景不透明度", 8, y + 4);
        _tbOpacity = new FlatSlider
        {
            Minimum = 25,
            Maximum = 100,
            Location = new Point(104, y + 4),
            Size = new Size(240, 20)
        };
        Controls.Add(_tbOpacity);
        _lblOpacity = AddValueLabel(354, y + 6);
        y += 36;

        AddLabel("字号缩放", 8, y + 4);
        _tbFont = new FlatSlider
        {
            Minimum = 80,
            Maximum = 150,
            Location = new Point(104, y + 4),
            Size = new Size(240, 20)
        };
        Controls.Add(_tbFont);
        _lblFont = AddValueLabel(354, y + 6);
        y += 40;

        _chkBars = AddCheck("显示占用进度条", 8, y);
        _chkHeat = AddCheck("温度按热度变色", 158, y);
        y += 34;

        AddSection("采样", 8, ref y);

        AddLabel("刷新间隔", 8, y + 4);
        _rb1 = AddRadio("1 秒", 104, y);
        _rb2 = AddRadio("2 秒", 186, y);
        _rb5 = AddRadio("5 秒", 268, y);
        y += 30;

        AddLabel("显卡选择", 8, y + 4);
        _rbAuto = AddRadio("自动（跟随负载）", 104, y);
        _rbDiscrete = AddRadio("独显", 258, y);
        _rbIntegrated = AddRadio("核显", 330, y);
        y += 34;

        AddSection("显示模式", 8, ref y);
        _rbFloating = AddRadio("悬浮窗", 104, y);
        _rbTaskbar = AddRadio("任务栏内嵌条", 186, y);
        y += 34;

        AddSection("行为", 8, ref y);

        _chkTopmost = AddCheck("窗口置顶", 8, y);
        _chkLock = AddCheck("锁定位置", 158, y);
        _chkFullscreen = AddCheck("全屏时自动隐藏", 308, y);
        y += 28;
        _chkTray = AddCheck("显示托盘图标", 8, y);
        _chkClickThrough = AddCheck("鼠标穿透", 158, y);
        _chkAutoStart = AddCheck("开机自动启动", 308, y);
        y += 28;
        _chkAutoAvoid = AddCheck("任务栏自动避让（关闭后不做 UIA 查询）", 8, y);
        y += 28;
        _chkAvoidOnlyTaskbar = AddCheck("避让检测只在任务栏模式启用", 8, y);
        y += 34;

        var hint = new Label
        {
            Text = "提示：CPU / 主板 / 硬盘温度需要管理员权限；显卡占用率来自 Windows 性能计数器，显卡温度来自 NVIDIA NVML。" +
                   "开机自启会出现在「任务管理器 → 启动应用」里，可在那里关闭。",
            ForeColor = Color.FromArgb(111, 123, 140),
            Location = new Point(8, y),
            Size = new Size(452, 50),
            AutoSize = false
        };
        Controls.Add(hint);

        // 底部按钮
        var btnReset = MakeButton("恢复默认", 8, 718, 100, false);
        var btnCancel = MakeButton("取消", 258, 718, 90, false);
        var btnSave = MakeButton("保存", 358, 718, 90, true);
        Controls.AddRange(new Control[] { btnReset, btnCancel, btnSave });

        btnReset.Click += (_, _) => LoadValues(new AppSettings());
        btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        btnSave.Click += (_, _) => Save();

        _tbOpacity.ValueChanged += (_, _) => _lblOpacity.Text = _tbOpacity.Value + "%";
        _tbFont.ValueChanged += (_, _) => _lblFont.Text = _tbFont.Value + "%";

        LoadValues(settings);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        }
        catch
        {
            // ignore
        }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ---------------- 小工具 ----------------

    private void AddSection(string text, int x, ref int y)
    {
        Controls.Add(new Label
        {
            Text = text,
            ForeColor = AccentColor,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Location = new Point(x, y),
            AutoSize = true
        });
        y += 26;
    }

    private void AddLabel(string text, int x, int y)
    {
        Controls.Add(new Label
        {
            Text = text,
            ForeColor = MutedColor,
            Location = new Point(x, y),
            AutoSize = true
        });
    }

    private Label AddValueLabel(int x, int y)
    {
        var label = new Label
        {
            Text = "",
            ForeColor = TextColor,
            Location = new Point(x, y),
            AutoSize = true
        };
        Controls.Add(label);
        return label;
    }

    private CheckBox AddCheck(string text, int x, int y)
    {
        var box = new CheckBox
        {
            Text = text,
            ForeColor = TextColor,
            BackColor = BackColorDark,
            FlatStyle = FlatStyle.Flat,
            AutoSize = true,
            Location = new Point(x, y)
        };
        Controls.Add(box);
        return box;
    }

    private RadioButton AddRadio(string text, int x, int y)
    {
        var radio = new RadioButton
        {
            Text = text,
            ForeColor = TextColor,
            BackColor = BackColorDark,
            FlatStyle = FlatStyle.Flat,
            AutoSize = true,
            Location = new Point(x, y)
        };
        Controls.Add(radio);
        return radio;
    }

    private Button MakeButton(string text, int x, int y, int width, bool primary)
    {
        var button = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? AccentColor : PanelColor,
            ForeColor = primary ? Color.FromArgb(6, 32, 36) : TextColor,
            Font = new Font("Microsoft YaHei UI", 9F, primary ? FontStyle.Bold : FontStyle.Regular)
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    // ---------------- 数据 ----------------

    private void LoadValues(AppSettings s)
    {
        _chkCpu.Checked = s.ShowCpu;
        _chkMemory.Checked = s.ShowMemory;
        _chkGpu.Checked = s.ShowGpu;
        _chkUp.Checked = s.ShowNetUp;
        _chkDown.Checked = s.ShowNetDown;
        _chkCpuTemp.Checked = s.ShowCpuTemp;
        _chkGpuTemp.Checked = s.ShowGpuTemp;
        _chkDiskTemp.Checked = s.ShowDiskTemp;
        _chkBoardTemp.Checked = s.ShowBoardTemp;
        _chkCpuFreq.Checked = s.ShowCpuFreq;
        _chkVram.Checked = s.ShowVram;
        _chkGpuClock.Checked = s.ShowGpuClock;

        _tbOpacity.Value = Math.Clamp((int)Math.Round(s.Opacity * 100), 25, 100);
        _tbFont.Value = Math.Clamp((int)Math.Round(s.FontScale * 100), 80, 150);
        _lblOpacity.Text = _tbOpacity.Value + "%";
        _lblFont.Text = _tbFont.Value + "%";

        _chkBars.Checked = s.ShowBars;
        _chkHeat.Checked = s.HeatColorForTemp;

        _rb1.Checked = s.UpdateIntervalMs <= 1500;
        _rb2.Checked = s.UpdateIntervalMs is > 1500 and <= 3000;
        _rb5.Checked = s.UpdateIntervalMs > 3000;

        _rbAuto.Checked = s.GpuMode == GpuSelectionMode.Auto;
        _rbDiscrete.Checked = s.GpuMode == GpuSelectionMode.Discrete;
        _rbIntegrated.Checked = s.GpuMode == GpuSelectionMode.Integrated;

        _chkTopmost.Checked = s.AlwaysOnTop;
        _chkLock.Checked = s.LockPosition;
        _chkFullscreen.Checked = s.HideWhenFullscreen;
        _chkTray.Checked = s.ShowTrayIcon;
        _chkClickThrough.Checked = s.ClickThrough;
        _chkAutoStart.Checked = s.StartWithWindows;
        _chkAutoAvoid.Checked = s.TaskbarAutoAvoid;
        _chkAvoidOnlyTaskbar.Checked = s.AvoidOnlyInTaskbarMode;
        _rbFloating.Checked = s.DisplayMode == DisplayMode.Floating;
        _rbTaskbar.Checked = s.DisplayMode == DisplayMode.Taskbar;

        _x = s.X;
        _y = s.Y;
    }

    private double _x;
    private double _y;

    private void Save()
    {
        var original = ((App)System.Windows.Application.Current).Settings;

        Result = new AppSettings
        {
            ShowCpu = _chkCpu.Checked,
            ShowMemory = _chkMemory.Checked,
            ShowGpu = _chkGpu.Checked,
            ShowNetUp = _chkUp.Checked,
            ShowNetDown = _chkDown.Checked,
            ShowCpuTemp = _chkCpuTemp.Checked,
            ShowGpuTemp = _chkGpuTemp.Checked,
            ShowDiskTemp = _chkDiskTemp.Checked,
            ShowBoardTemp = _chkBoardTemp.Checked,
            ShowCpuFreq = _chkCpuFreq.Checked,
            ShowVram = _chkVram.Checked,
            ShowGpuClock = _chkGpuClock.Checked,
            DisplayMode = _rbTaskbar.Checked ? DisplayMode.Taskbar : DisplayMode.Floating,
            Opacity = _tbOpacity.Value / 100.0,
            FontScale = _tbFont.Value / 100.0,
            ShowBars = _chkBars.Checked,
            HeatColorForTemp = _chkHeat.Checked,
            UpdateIntervalMs = _rb2.Checked ? 2000 : _rb5.Checked ? 5000 : 1000,
            GpuMode = _rbDiscrete.Checked ? GpuSelectionMode.Discrete
                : _rbIntegrated.Checked ? GpuSelectionMode.Integrated
                : GpuSelectionMode.Auto,
            AlwaysOnTop = _chkTopmost.Checked,
            LockPosition = _chkLock.Checked,
            HideWhenFullscreen = _chkFullscreen.Checked,
            ShowTrayIcon = _chkTray.Checked,
            ClickThrough = _chkClickThrough.Checked,
            StartWithWindows = _chkAutoStart.Checked,
            TaskbarAutoAvoid = _chkAutoAvoid.Checked,
            AvoidOnlyInTaskbarMode = _chkAvoidOnlyTaskbar.Checked,
            X = _x,
            Y = _y,
            CpuColor = original.CpuColor,
            MemoryColor = original.MemoryColor,
            GpuColor = original.GpuColor,
            NetUpColor = original.NetUpColor,
            NetDownColor = original.NetDownColor,
            LabelColor = original.LabelColor,
            CpuTempWarn = original.CpuTempWarn,
            GpuTempWarn = original.GpuTempWarn
        };

        Result.Normalize();

        if (Result.StartWithWindows != _autoStartWas)
            StartupTask.Set(Result.StartWithWindows);

        DialogResult = DialogResult.OK;
        Close();
    }
}



/// <summary>自绘的深色滑块（系统 TrackBar 在深色背景上几乎看不见）。</summary>
internal sealed class FlatSlider : Control
{
    private int _minimum;
    private int _maximum = 100;
    private int _value;

    public event EventHandler? ValueChanged;

    public FlatSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Height = 20;
        Cursor = Cursors.Hand;
        BackColor = Color.FromArgb(19, 27, 39);
    }

    public int Minimum { get => _minimum; set { _minimum = value; Invalidate(); } }
    public int Maximum { get => _maximum; set { _maximum = value; Invalidate(); } }

    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, _minimum, _maximum);
            if (clamped == _value)
                return;
            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.FromArgb(19, 27, 39));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int trackY = Height / 2 - 2;
        using (var track = new SolidBrush(Color.FromArgb(48, 255, 255, 255)))
            g.FillRectangle(track, 0, trackY, Width, 4);

        double pct = _maximum > _minimum ? (_value - _minimum) / (double)(_maximum - _minimum) : 0;
        int filled = (int)Math.Round(pct * Width);
        using (var fill = new SolidBrush(Color.FromArgb(94, 234, 212)))
            g.FillRectangle(fill, 0, trackY, filled, 4);

        int cx = Math.Clamp(filled, 6, Math.Max(6, Width - 6));
        using (var thumb = new SolidBrush(Color.FromArgb(240, 250, 252)))
            g.FillEllipse(thumb, cx - 6, Height / 2 - 6, 12, 12);
        using (var ring = new Pen(Color.FromArgb(94, 234, 212), 1.4f))
            g.DrawEllipse(ring, cx - 6, Height / 2 - 6, 12, 12);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        SetFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.Left)
            SetFromX(e.X);
    }

    private void SetFromX(int x)
    {
        double pct = Math.Clamp(x / (double)Math.Max(1, Width), 0, 1);
        Value = _minimum + (int)Math.Round(pct * (_maximum - _minimum));
    }
}







