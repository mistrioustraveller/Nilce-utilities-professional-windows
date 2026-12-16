using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Nilce.App.Controls;

/// <summary>Radial gauge from 0 to 100. A null value shows "N/A" and an empty ring, never a made-up number.</summary>
public sealed class CircularGauge : Control
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double?), typeof(CircularGauge), new PropertyMetadata(null, (d, e) => ((CircularGauge)d).OnValueChanged()));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(CircularGauge), new PropertyMetadata(Brushes.DodgerBlue, (d, _) => ((CircularGauge)d).Redraw()));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(CircularGauge), new PropertyMetadata("", (d, _) => ((CircularGauge)d).Redraw()));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(CircularGauge), new PropertyMetadata("", (d, _) => ((CircularGauge)d).Redraw()));
    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(
        nameof(Animate), typeof(bool), typeof(CircularGauge), new PropertyMetadata(true));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(CircularGauge), new PropertyMetadata(0.0, (d, _) => ((CircularGauge)d).Redraw()));

    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public bool Animate { get => (bool)GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
    private double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    public CircularGauge()
    {
        Focusable = false;
        SizeChanged += (_, _) => Redraw();
    }

    private void OnValueChanged()
    {
        double target = Math.Clamp(Value ?? 0, 0, 100);
        if (Animate)
            BeginAnimation(ShownProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(500)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else
        {
            BeginAnimation(ShownProperty, null);
            Shown = target;
        }
        Redraw();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        double size = Math.Min(w, h);
        if (size < 20) return;
        double thickness = Math.Max(8, size * 0.09);
        double radius = (size - thickness) / 2;
        var center = new Point(w / 2, h / 2);

        var track = new Pen(FindBrush("TrackBrush", Brushes.DimGray), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawEllipse(null, track, center, radius, radius);

        if (Value is not null && Shown > 0.2)
        {
            double sweep = Math.Min(Shown, 99.99) / 100 * 360;
            var start = new Point(center.X, center.Y - radius);
            double rad = (sweep - 90) * Math.PI / 180;
            var end = new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
            var fig = new PathFigure(start, new[] { new ArcSegment(end, new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true) }, false);
            var pen = new Pen(Accent, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, new PathGeometry(new[] { fig }));
        }

        string main = Value is null ? "N/A" : $"{Shown:0}{Unit}";
        var fg = FindBrush("TextPrimary", Brushes.White);
        var mainText = new FormattedText(main, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Bahnschrift SemiBold, Bahnschrift, Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            size * 0.24, fg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var cap = new FormattedText(Caption, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size * 0.095, FindBrush("Muted", Brushes.Gray), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(mainText, new Point(center.X - mainText.Width / 2, center.Y - mainText.Height / 2 - size * 0.03));
        dc.DrawText(cap, new Point(center.X - cap.Width / 2, center.Y + mainText.Height / 2 - size * 0.03));
    }

    private void Redraw() => InvalidateVisual();
    public void Refresh() => InvalidateVisual();

    private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
