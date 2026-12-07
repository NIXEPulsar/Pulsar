using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>
/// Overlay : fenêtre WPF indépendante, transparente et toujours au-dessus. Aucune injection dans le jeu.
/// Elle ne vole jamais le focus au jeu et laisse passer les clics (sauf en « mode déplacement »).
/// Limite : par-dessus un jeu en plein écran EXCLUSIF, Windows peut la masquer ; le mode fenêtré sans bordure fonctionne.
/// </summary>
public sealed class OverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly StackPanel _panel = new();
    private readonly Border _frame = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8) };
    private OverlayProfile _profile = new();
    private bool _moveMode;

    public event Action<double, double>? Moved;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        Content = _frame;
        _frame.Child = _panel;
        _frame.MouseLeftButtonDown += (_, e) =>
        {
            if (!_moveMode) return;
            try { DragMove(); Moved?.Invoke(Left, Top); } catch (InvalidOperationException) { }
            e.Handled = true;
        };
        SourceInitialized += (_, _) => ApplyStyles();
    }

    public bool MoveMode
    {
        get => _moveMode;
        set { _moveMode = value; ApplyStyles(); _frame.Cursor = value ? Cursors.SizeAll : Cursors.Arrow; }
    }

    private void ApplyStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        ex = _moveMode ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT; // transparent aux clics hors mode déplacement
        SetWindowLong(hwnd, GWL_EXSTYLE, ex);
    }

    public void ApplyProfile(OverlayProfile p)
    {
        _profile = p;
        _frame.Background = p.ShowBackground ? new SolidColorBrush(Color.FromRgb(8, 11, 15)) : Brushes.Transparent;
        _frame.Opacity = p.Opacity;
        _frame.LayoutTransform = new ScaleTransform(p.Scale, p.Scale);
        Place();
    }

    private void Place()
    {
        if (_profile.Left is { } l && _profile.Top is { } t) { Left = l; Top = t; return; }
        var wa = SystemParameters.WorkArea;
        const double m = 16;
        UpdateLayout();
        var w = ActualWidth > 0 ? ActualWidth : 220;
        var h = ActualHeight > 0 ? ActualHeight : 140;
        Left = _profile.Position.Contains("Right") ? wa.Right - w - m : wa.Left + m;
        Top = _profile.Position.Contains("Bottom") ? wa.Bottom - h - m : wa.Top + m;
    }

    public void ResetPosition() { _profile.Left = null; _profile.Top = null; Place(); }

    /// <summary>Met à jour les lignes affichées. Les données absentes s'affichent « N/D », jamais une valeur inventée.</summary>
    public void Render(SensorSnapshot? s, FpsReading? fps, string? gameName)
    {
        var accent = (Color)ColorConverter.ConvertFromString(_profile.AccentColor);
        var accentBrush = new SolidColorBrush(accent);
        _panel.Children.Clear();

        void Row(string label, string value, bool strong = false)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = label + " ", Foreground = accentBrush, FontSize = 13, FontWeight = FontWeights.SemiBold, MinWidth = 88 });
            row.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = value, Foreground = Brushes.White, FontSize = strong ? 16 : 13, FontWeight = strong ? FontWeights.Bold : FontWeights.Normal });
            _panel.Children.Add(row);
        }

        if (gameName is not null)
            _panel.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = gameName, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 3) });

        var live = fps?.Live;
        if (_profile.ShowFps) Row("FPS", live is null ? "N/D" : live.AverageFps.ToString("0"), true);
        if (_profile.ShowFrametime) Row("Frametime", fps?.LastFrameMs is { } f ? $"{f:0.0} ms" : "N/D");
        if (_profile.ShowOnePercentLow) Row("1% low", live is null ? "N/D" : $"{live.OnePercentLowFps:0} FPS");
        if (fps is null && (_profile.ShowFps || _profile.ShowFrametime || _profile.ShowOnePercentLow))
            _panel.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = "FPS : mesure non démarrée (Gaming Center)", Foreground = Brushes.Gray, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 3) });
        if (s is not null)
        {
            if (_profile.ShowCpu) Row("CPU", $"{s.CpuLoad.Display("0")}  {s.CpuTemperature.Display("0")}".Replace("Non disponible", "N/D"));
            if (_profile.ShowGpu) Row("GPU", $"{s.GpuLoad.Display("0")}  {s.GpuTemperature.Display("0")}".Replace("Non disponible", "N/D"));
            if (_profile.ShowRam) Row("RAM", MonitoringService.RamPercent(s) is { } r ? $"{r:0} %" : "N/D");
            if (_profile.ShowVram) Row("VRAM", s.VramUsedBytes.IsAvailable ? ByteFormat.Format(s.VramUsedBytes.Value) : "N/D");
        }
        if (_panel.Children.Count == 0)
            _panel.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = "Aucune métrique sélectionnée", Foreground = Brushes.Gray, FontSize = 12 });
    }
}
