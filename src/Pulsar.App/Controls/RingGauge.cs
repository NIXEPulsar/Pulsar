using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pulsar.App.Controls;

/// <summary>
/// Jauge circulaire. <see cref="Value"/> NaN = donnée indisponible : l'anneau reste vide et affiche « N/A »,
/// jamais une valeur inventée. Les changements sont animés (court) pour un rendu fluide.
/// </summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge), new PropertyMetadata(double.NaN, OnValueChanged));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DisplayTextProperty = DependencyProperty.Register(
        nameof(DisplayText), typeof(string), typeof(RingGauge), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(RingGauge), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Seuil (dans l'unité de Value) au-delà duquel l'anneau passe à l'orange ; NaN = jamais.</summary>
    public static readonly DependencyProperty WarnAboveProperty = DependencyProperty.Register(
        nameof(WarnAbove), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DangerAboveProperty = DependencyProperty.Register(
        nameof(DangerAbove), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string DisplayText { get => (string)GetValue(DisplayTextProperty); set => SetValue(DisplayTextProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public double WarnAbove { get => (double)GetValue(WarnAboveProperty); set => SetValue(WarnAboveProperty, value); }
    public double DangerAbove { get => (double)GetValue(DangerAboveProperty); set => SetValue(DangerAboveProperty, value); }
    private double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (RingGauge)d;
        var v = (double)e.NewValue;
        if (!double.IsFinite(v)) { g.BeginAnimation(ShownProperty, null); g.Shown = 0; g.InvalidateVisual(); return; }
        g.BeginAnimation(ShownProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(350))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? 140 : Math.Min(availableSize.Width, 160), 150);

    private static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0x29, 0x32)));
    private static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromRgb(0x8A, 0x94, 0xA0)));
    private static readonly Brush Light = Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF2)));
    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight - 4);
        if (size < 20) return;
        var cx = ActualWidth / 2;
        var cy = size / 2 + 2;
        const double thickness = 11;
        var r = size / 2 - thickness;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Arc de 270° (de 135° à 405°), ouvert vers le bas.
        const double start = 135, sweep = 270;
        dc.DrawGeometry(null, new Pen(Track, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(cx, cy, r, start, sweep));

        var available = double.IsFinite(Value);
        if (available)
        {
            var frac = Math.Clamp(Shown / (Maximum <= 0 ? 100 : Maximum), 0, 1);
            if (frac > 0.004)
            {
                var color = ColorFor(Value);
                var pen = new Pen(new SolidColorBrush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, pen, Arc(cx, cy, r, start, sweep * frac));
            }
        }

        var main = Pulsar.Core.Localization.Loc.T(available ? DisplayText : "N/A");
        var ft = new FormattedText(main, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            size * 0.20, available ? Light : Muted, dpi);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, cy - ft.Height / 2 - 4));
        if (!string.IsNullOrEmpty(Caption))
        {
            var cap = new FormattedText(Pulsar.Core.Localization.Loc.T(Caption), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 12, Muted, dpi);
            dc.DrawText(cap, new Point(cx - cap.Width / 2, cy + r * 0.62));
        }
    }

    private Color ColorFor(double v)
    {
        if (double.IsFinite(DangerAbove) && v >= DangerAbove) return Color.FromRgb(0xFF, 0x5C, 0x6C);
        if (double.IsFinite(WarnAbove) && v >= WarnAbove) return Color.FromRgb(0xFF, 0xB4, 0x54);
        return Color.FromRgb(0x00, 0xE5, 0xFF);
    }

    private static Geometry Arc(double cx, double cy, double r, double startDeg, double sweepDeg)
    {
        Point P(double deg) => new(cx + r * Math.Cos(deg * Math.PI / 180), cy + r * Math.Sin(deg * Math.PI / 180));
        var end = startDeg + Math.Min(sweepDeg, 359.9);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(P(startDeg), false, false);
            c.ArcTo(P(end), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
