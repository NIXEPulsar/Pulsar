using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pulsar.App.Services;

public sealed record CrosshairSettings(string Style = "cross", string Color = "#00FF88", double Size = 24, double Thickness = 2, double Gap = 4, double Opacity = 0.9, bool Enabled = false);

/// <summary>Viseur affiché au centre de l'écran : fenêtre transparente, au-dessus, insensible aux clics (la souris passe à travers).
/// Ne lit ni n'injecte rien dans les jeux ; ne fonctionne qu'en fenêtré / plein écran fenêtré (comme l'overlay).</summary>
public sealed class CrosshairService
{
    private const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private static string FilePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "crosshair.json");
    private Window? _window;

    public CrosshairSettings Settings { get; private set; } = Load();
    public bool IsVisible => _window is { IsVisible: true };

    private static CrosshairSettings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<CrosshairSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { App.Log("Viseur : réglages illisibles : " + ex.Message); }
        return new();
    }

    public void Apply(CrosshairSettings s)
    {
        Settings = s with { Size = Math.Clamp(s.Size, 6, 120), Thickness = Math.Clamp(s.Thickness, 1, 10), Gap = Math.Clamp(s.Gap, 0, 40), Opacity = Math.Clamp(s.Opacity, 0.2, 1) };
        try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, JsonSerializer.Serialize(Settings)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Viseur : réglages non enregistrés : " + ex.Message); }
        if (Settings.Enabled) Show(); else Hide();
    }

    public void Hide() { _window?.Hide(); }

    private void Show()
    {
        var s = Settings;
        var box = s.Size * 2 + 8;
        if (_window is null)
        {
            _window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Topmost = true, ShowActivated = false, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false, Focusable = false,
            };
            _window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            };
        }
        _window.Width = box; _window.Height = box;
        _window.Left = (SystemParameters.PrimaryScreenWidth - box) / 2;
        _window.Top = (SystemParameters.PrimaryScreenHeight - box) / 2;
        _window.Content = Build(s, box);
        if (!_window.IsVisible) _window.Show();
    }

    private static UIElement Build(CrosshairSettings s, double box)
    {
        Brush brush;
        try { brush = (Brush)new BrushConverter().ConvertFromString(s.Color)!; } catch (FormatException) { brush = Brushes.Lime; }
        var canvas = new Canvas { Width = box, Height = box, Opacity = s.Opacity, IsHitTestVisible = false };
        var c = box / 2; var t = s.Thickness;
        void Line(double x1, double y1, double x2, double y2) => canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = t, SnapsToDevicePixels = true });
        void Dot(double r) => canvas.Children.Add(new Ellipse { Width = r * 2, Height = r * 2, Fill = brush, Margin = new Thickness(c - r, c - r, 0, 0) });
        switch (s.Style)
        {
            case "dot": Dot(Math.Max(t, 2)); break;
            case "circle":
                canvas.Children.Add(new Ellipse { Width = s.Size, Height = s.Size, Stroke = brush, StrokeThickness = t, Margin = new Thickness(c - s.Size / 2, c - s.Size / 2, 0, 0) });
                Dot(Math.Max(t / 2, 1)); break;
            default: // « cross » et « crossdot » : quatre branches avec un vide au centre
                Line(c - s.Size, c, c - s.Gap, c); Line(c + s.Gap, c, c + s.Size, c);
                Line(c, c - s.Size, c, c - s.Gap); Line(c, c + s.Gap, c, c + s.Size);
                if (s.Style == "crossdot") Dot(Math.Max(t / 2, 1));
                break;
        }
        return canvas;
    }
}
