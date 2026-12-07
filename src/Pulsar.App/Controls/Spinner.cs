using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pulsar.App.Controls;

/// <summary>
/// Anneau de chargement : un arc lumineux qui tourne sur une piste discrète. L'animation ne tourne que tant que
/// le contrôle est visible (aucun coût au repos).
/// </summary>
public sealed class Spinner : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Spinner),
        new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RotateTransform _rotation = new();

    public Spinner()
    {
        RenderTransform = _rotation;
        RenderTransformOrigin = new Point(0.5, 0.5);
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => _rotation.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    private void Update()
    {
        if (IsVisible && IsLoaded)
            _rotation.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100)) { RepeatBehavior = RepeatBehavior.Forever });
        else _rotation.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 48 : Math.Min(48, availableSize.Width), double.IsInfinity(availableSize.Height) ? 48 : Math.Min(48, availableSize.Height));

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 4) return;
        var thickness = Math.Max(3, size / 11);
        var radius = (size - thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);

        var track = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), thickness);
        dc.DrawEllipse(null, track, center, radius, radius);

        // Arc de 100° avec une tête arrondie.
        var start = new Point(center.X + radius, center.Y);
        const double sweep = 100 * Math.PI / 180;
        var end = new Point(center.X + radius * Math.Cos(sweep), center.Y + radius * Math.Sin(sweep));
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        var pen = new Pen(Stroke, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, geometry);
    }
}
