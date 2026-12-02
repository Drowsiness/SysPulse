using System.Windows;
using System.Windows.Media;

namespace SysPulse.Controls;

/// <summary>CPU / 内存 / 显卡 下方的细进度条。</summary>
public sealed class MeterBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MeterBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
            FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush Track
    {
        get => (Brush)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0)
            return;

        double radius = h / 2;
        drawingContext.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), radius, radius);

        double value = Math.Clamp(Value, 0, 1);
        if (value <= 0.001)
            return;

        double fillWidth = Math.Max(h, w * value);
        drawingContext.DrawRoundedRectangle(Fill, null, new Rect(0, 0, fillWidth, h), radius, radius);
    }
}
