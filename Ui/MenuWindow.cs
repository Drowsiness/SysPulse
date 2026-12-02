using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SysPulse.Ui;

public sealed class MenuEntry
{
    public string Text { get; init; } = "";
    public bool? Checked { get; init; }
    public Action? Click { get; init; }
    public bool IsSeparator { get; init; }

    public static MenuEntry Separator => new() { IsSeparator = true };
    public static MenuEntry Item(string text, Action click, bool? check = null) =>
        new() { Text = text, Click = click, Checked = check };
}

/// <summary>深色圆角弹出菜单（替代系统自带的浅色菜单）。</summary>
public sealed class MenuWindow : Window
{
    public MenuWindow(IEnumerable<MenuEntry> entries)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        Width = 176;

        var panel = new StackPanel();
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                panel.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 5, 8, 5),
                    Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255))
                });
                continue;
            }
            panel.Children.Add(BuildItem(entry));
        }

        Content = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF7, 0x16, 0x20, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.55, Color = Colors.Black },
            Child = panel
        };

        Deactivated += (_, _) =>
        {
            if (!_closing)
                Close();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private UIElement BuildItem(MenuEntry entry)
    {
        var text = new TextBlock
        {
            Text = entry.Text,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xED, 0xF7)),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        if (entry.Checked.HasValue)
        {
            var check = new TextBlock
            {
                Text = "✓",
                Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0xEA, 0xD4)),
                FontSize = 12.5,
                Margin = new Thickness(12, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = entry.Checked.Value ? Visibility.Visible : Visibility.Collapsed
            };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Background = Brushes.Transparent,
            Child = grid,
            Cursor = Cursors.Hand
        };

        border.MouseEnter += (_, _) => border.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonUp += (_, _) =>
        {
            Close();
            Application.Current.Dispatcher.BeginInvoke(new Action(() => entry.Click?.Invoke()));
        };

        return border;
    }

    private bool _closing;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    public void ShowAt(Point screenPoint)
    {
        // 先量出菜单实际大小，再决定摆放位置，保证整块都落在屏幕工作区内
        var root = Content as FrameworkElement;
        double width = 176, height = 240;
        if (root != null)
        {
            root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (root.DesiredSize.Width > 1) width = root.DesiredSize.Width;
            if (root.DesiredSize.Height > 1) height = root.DesiredSize.Height;
        }

        Rect area = SystemParameters.WorkArea;
        if (!area.Contains(screenPoint))
        {
            // 鼠标在主屏之外时，用整个虚拟屏幕兜底
            area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        }

        double x = screenPoint.X;
        double y = screenPoint.Y;

        // 右边放不下就往左挪，下边放不下就向上翻
        if (x + width > area.Right - 6) x = area.Right - width - 6;
        if (x < area.Left + 6) x = area.Left + 6;
        if (y + height > area.Bottom - 6) y = screenPoint.Y - height - 4;
        if (y < area.Top + 6) y = area.Top + 6;

        Left = x;
        Top = y;
        Show();
        Activate();
    }
}


