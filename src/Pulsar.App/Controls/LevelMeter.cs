using System.Windows;
using System.Windows.Media;

namespace Pulsar.App.Controls;

/// <summary>Vumètre vertical à segments (vert, jaune, rouge), comme sur une console de mixage. Valeur de 0 à 100.</summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private const int Segments = 32;
    private static readonly Brush Off = Frozen(0x22, 0xFF, 0xFF, 0xFF);
    private static readonly Brush Green = Frozen(0xFF, 0x3D, 0xDC, 0x97);
    private static readonly Brush Yellow = Frozen(0xFF, 0xFF, 0xD1, 0x66);
    private static readonly Brush Red = Frozen(0xFF, 0xFF, 0x6B, 0x7A);

    private static Brush Frozen(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double gap = 2, seg = (h - gap * (Segments - 1)) / Segments;
        if (seg < 1) return;
        double v = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 100);
        int lit = (int)Math.Round(v / 100.0 * Segments);
        for (int i = 0; i < Segments; i++)
        {
            double y = h - (i + 1) * seg - i * gap;
            Brush b = i >= lit ? Off : i < Segments * 0.62 ? Green : i < Segments * 0.86 ? Yellow : Red;
            dc.DrawRoundedRectangle(b, null, new Rect(0, y, w, seg), 1.5, 1.5);
        }
    }
}
