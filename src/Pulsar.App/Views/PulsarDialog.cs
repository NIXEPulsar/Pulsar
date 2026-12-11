using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Pulsar.App.Controls;
using Pulsar.Core.Localization;

namespace Pulsar.App.Views;

/// <summary>
/// Fenêtre de confirmation au style de PULSAR (fond sombre, boutons du thème), à la place de la boîte blanche de Windows.
/// Entrée valide, Échap annule. Le texte est traduit et défile s'il est long.
/// </summary>
public static class PulsarDialog
{
    public static bool Confirm(string title, string message, string yes = "Confirmer", string no = "Annuler")
    {
        var app = Application.Current;
        if (app?.Dispatcher is { } d && !d.CheckAccess()) return d.Invoke(() => Confirm(title, message, yes, no));
        var owner = app?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible) ?? app?.MainWindow;
        if (owner is not { IsVisible: true }) owner = null;

        var result = false;
        var win = new Window
        {
            Title = "PULSAR",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 520,
            ShowInTaskbar = owner is null,
            Topmost = owner is null,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
        };

        Brush Res(string key, Brush fallback) => app?.TryFindResource(key) as Brush ?? fallback;
        Style? StyleOf(string key) => app?.TryFindResource(key) as Style;

        var titleText = new LTextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Res("AccentBrush", Brushes.Cyan), TextWrapping = TextWrapping.Wrap };
        var body = new LTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextBrush", Brushes.White), FontSize = 13.5, LineHeight = 20 };
        var scroll = new ScrollViewer { Content = body, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 0, 18) };

        var ok = new Button { Content = yes, IsDefault = true, MinWidth = 120, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(10, 0, 0, 0) };
        if (StyleOf("PrimaryButton") is { } ps) ok.Style = ps;
        var cancel = new Button { Content = no, IsCancel = true, MinWidth = 110, Padding = new Thickness(18, 8, 18, 8) };
        if (StyleOf("GhostButton") is { } gs) cancel.Style = gs;
        ok.Click += (_, _) => { result = true; win.Close(); };
        cancel.Click += (_, _) => win.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel();
        panel.Children.Add(titleText);
        panel.Children.Add(scroll);
        panel.Children.Add(buttons);

        var card = new Border
        {
            Child = panel,
            Padding = new Thickness(26, 22, 26, 22),
            Margin = new Thickness(18),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x14, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0xA6, 0xC4)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
        };
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { win.DragMove(); } catch (InvalidOperationException) { } } };
        win.Content = card;
        if (app?.TryFindResource("UiFont") is FontFamily f) win.FontFamily = f;

        if (SystemParameters.ClientAreaAnimation)
        {
            win.Opacity = 0;
            win.Loaded += (_, _) => win.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }
        win.ShowDialog();
        return result;
    }
}
