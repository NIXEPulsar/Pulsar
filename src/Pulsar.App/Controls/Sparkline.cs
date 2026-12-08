using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pulsar.App.Controls;

/// <summary>
/// Courbe d'historique légère (dessin direct, sans dépendance). Les valeurs null créent des trous :
/// une mesure absente n'est jamais tracée comme un zéro. Sans aucune valeur : « Non disponible ».
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double?>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnValuesChanged));

    // Apparition de la courbe : un balayage unique de gauche à droite à la première série réelle (aucune animation continue).
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        nameof(Reveal), typeof(double), typeof(Sparkline), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private double Reveal { get => (double)GetValue(RevealProperty); set => SetValue(RevealProperty, value); }
    private bool _revealed;

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (Sparkline)d;
        if (g._revealed || e.NewValue is not IReadOnlyList<double?> v || v.Count(x => x.HasValue) < 2) return;
        g._revealed = true;
        if (!SystemParameters.ClientAreaAnimation) return;
        g.BeginAnimation(RevealProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(550))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Borne basse fixe (ex. 0 pour un pourcentage). NaN = automatique.</summary>
    public static readonly DependencyProperty MinValueProperty = DependencyProperty.Register(
        nameof(MinValue), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double?>? Values { get => (IReadOnlyList<double?>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double MinValue { get => (double)GetValue(MinValueProperty); set => SetValue(MinValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 4 || h < 4) return;

        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), null, new Rect(0, 0, w, h));
        var values = Values;
        var real = values?.Where(v => v.HasValue && double.IsFinite(v.Value)).Select(v => v!.Value).ToList();

        if (values is null || real is null || real.Count == 0)
        {
            var text = new FormattedText(Pulsar.Core.Localization.Loc.T("N/A"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, new SolidColorBrush(Color.FromRgb(0x8A, 0x94, 0xA0)),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point((w - text.Width) / 2, (h - text.Height) / 2));
            return;
        }

        var autoMin = double.IsNaN(MinValue);
        var autoMax = double.IsNaN(MaxValue);
        var lo = autoMin ? real.Min() : MinValue;
        var hi = autoMax ? real.Max() : MaxValue;
        if (hi - lo < 1e-9) { hi = lo + 1; }
        if (autoMin) lo -= (hi - lo) * 0.05;
        if (autoMax) hi += (hi - lo) * 0.05;

        const double pad = 3;
        double X(int i) => values.Count == 1 ? w / 2 : pad + (w - 2 * pad) * i / (values.Count - 1);
        double Y(double v) => pad + (h - 2 * pad) * (1 - Math.Clamp((v - lo) / (hi - lo), 0, 1));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var open = false;
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is not { } v || !double.IsFinite(v)) { open = false; continue; }
                var p = new Point(X(i), Y(v));
                if (!open) { ctx.BeginFigure(p, false, false); open = true; }
                else ctx.LineTo(p, true, true);
            }
        }
        geometry.Freeze();
        if (real.Count == 1)
        {
            // Une seule mesure : un point, pas une ligne.
            var i1 = values.ToList().FindIndex(x => x.HasValue);
            dc.DrawEllipse(Stroke, null, new Point(X(i1), Y(real[0])), 2.5, 2.5);
        }
        var color = (Stroke as SolidColorBrush)?.Color ?? Colors.Cyan;
        // Aire sous la courbe : dégradé translucide (même donnée, aucun point ajouté).
        var area = new StreamGeometry();
        using (var ac = area.Open())
        {
            int first = -1, last = -1;
            void Close() { if (first >= 0 && last > first) { ac.LineTo(new Point(X(last), h - pad), false, false); } first = last = -1; }
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is not { } v || !double.IsFinite(v)) { Close(); continue; }
                if (first < 0) { ac.BeginFigure(new Point(X(i), h - pad), true, true); ac.LineTo(new Point(X(i), Y(v)), false, false); first = i; }
                else ac.LineTo(new Point(X(i), Y(v)), false, false);
                last = i;
            }
            Close();
        }
        area.Freeze();
        var fill = new LinearGradientBrush(Color.FromArgb(70, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        fill.Freeze();
        var revealing = Reveal < 1;
        if (revealing) dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * Reveal, h)));
        dc.DrawGeometry(fill, null, area);
        var pen = new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
        // Point lumineux sur la dernière mesure réelle.
        var li = values.ToList().FindLastIndex(x => x.HasValue && double.IsFinite(x.Value));
        if (li >= 0 && real.Count > 1)
        {
            var c = new Point(X(li), Y(values[li]!.Value));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B)), null, c, 6, 6);
            dc.DrawEllipse(Stroke, null, c, 2.6, 2.6);
        }
        if (revealing) dc.Pop();
    }
}
