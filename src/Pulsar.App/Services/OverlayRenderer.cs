using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>
/// Construit le contenu de l'overlay. Partagé par l'overlay réel et l'aperçu des réglages : ce qui s'affiche dans l'aperçu
/// est exactement ce qui s'affichera en jeu. Données absentes = « N/D », jamais une valeur inventée.
/// </summary>
public static class OverlayRenderer
{
    private static string Na(string s) => s.Replace(SensorValue.UnavailableText, "N/D");

    public static UIElement Build(OverlayProfile p, SensorSnapshot? s, FpsReading? fps, string? gameName, TimeSpan? session)
    {
        var accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(p.AccentColor));
        var items = new List<(string Label, string Value, bool Strong)>();
        var live = fps?.Live;
        var sess = fps?.Session;
        var minimal = p.Layout == OverlayProfile.LayoutMinimal;

        if (p.ShowFps) items.Add(("FPS", live is null ? "N/D" : live.AverageFps.ToString("0"), true));
        if (!minimal)
        {
            if (p.ShowAvgFps) items.Add(("FPS moy.", sess is null ? "N/D" : sess.AverageFps.ToString("0"), false));
            if (p.ShowMinFps) items.Add(("FPS min", sess is null ? "N/D" : sess.MinFps.ToString("0"), false));
            if (p.ShowFrametime) items.Add(("Frametime", fps?.LastFrameMs is { } f ? $"{f:0.0} ms" : "N/D", false));
        }
        if (p.ShowOnePercentLow) items.Add(("1% low", live is null ? "N/D" : $"{live.OnePercentLowFps:0} FPS", false));
        if (!minimal && p.ShowPointOneLow)
            // 0,1 % low : seulement si assez d'images pour qu'il soit fiable (≥ 1000), sinon N/D.
            items.Add(("0,1% low", sess?.PointOneLowFps is { } z ? $"{z:0} FPS" : "N/D (images insuffisantes)", false));
        if (!minimal)
        {
            if (p.ShowCpu) items.Add(("CPU", Na($"{s?.CpuLoad.Display("0")}  {s?.CpuTemperature.Display("0")}".Trim()) is { Length: > 0 } c ? c : "N/D", false));
            if (p.ShowCpuFreq) items.Add(("CPU MHz", s?.CpuFrequency is { IsAvailable: true } cf ? $"{cf.Value:0}" : "N/D", false));
            if (p.ShowGpu) items.Add(("GPU", Na($"{s?.GpuLoad.Display("0")}  {s?.GpuTemperature.Display("0")}".Trim()) is { Length: > 0 } g ? g : "N/D", false));
            if (p.ShowGpuFreq) items.Add(("GPU MHz", s?.GpuFrequency is { IsAvailable: true } gf ? $"{gf.Value:0}" : "N/D", false));
            if (p.ShowVram) items.Add(("VRAM", s?.VramUsedBytes is { IsAvailable: true } v ? ByteFormat.Format(v.Value) : "N/D", false));
            if (p.ShowRam) items.Add(("RAM", s is not null && MonitoringService.RamPercent(s) is { } r ? $"{r:0} %" : "N/D", false));
            if (p.ShowSession) items.Add(("Session", session is { } t ? $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}" : "N/D", false));
        }

        FrameworkElement Cell((string Label, string Value, bool Strong) i, bool horizontal)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = horizontal ? new Thickness(0, 0, 14, 0) : new Thickness(0) };
            row.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = i.Label + " ", Foreground = accent, FontSize = 13, FontWeight = FontWeights.SemiBold, MinWidth = horizontal ? 0 : 88 });
            row.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = i.Value, Foreground = Brushes.White, FontSize = i.Strong ? 16 : 13, FontWeight = i.Strong ? FontWeights.Bold : FontWeights.Normal });
            return row;
        }

        Panel host = p.Layout == OverlayProfile.LayoutHorizontal
            ? new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 900 }
            : new StackPanel();
        var horiz = p.Layout == OverlayProfile.LayoutHorizontal;

        if (gameName is not null && !horiz && !minimal)
            host.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = gameName, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 3) });
        foreach (var i in items) host.Children.Add(Cell(i, horiz));
        if (fps is null && (p.ShowFps || p.ShowFrametime || p.ShowOnePercentLow) && !minimal && !horiz)
            host.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = "FPS : mesure non démarrée (Gaming Center)", Foreground = Brushes.Gray, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 3) });
        if (host.Children.Count == 0)
            host.Children.Add(new Pulsar.App.Controls.LTextBlock { Text = "Aucune métrique sélectionnée", Foreground = Brushes.Gray, FontSize = 12 });
        return host;
    }
}
