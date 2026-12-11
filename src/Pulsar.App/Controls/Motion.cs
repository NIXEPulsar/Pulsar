using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pulsar.App.Controls;

/// <summary>
/// Apparition en cascade des cartes d'une page : chaque carte monte légèrement en fondu, l'une après l'autre.
/// Joué uniquement juste après un changement de page (jamais au défilement), une seule fois, sans animation continue.
/// Respecte le réglage Windows « effets d'animation ».
/// </summary>
public static class Motion
{
    public static readonly DependencyProperty RevealProperty =
        DependencyProperty.RegisterAttached("Reveal", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnRevealChanged));
    public static bool GetReveal(DependencyObject o) => (bool)o.GetValue(RevealProperty);
    public static void SetReveal(DependencyObject o, bool v) => o.SetValue(RevealProperty, v);

    private static DateTime _pageChangedAt = DateTime.MinValue;
    private static int _index;

    /// <summary>À appeler quand la page affichée change : relance la cascade.</summary>
    public static void PageChanged() { _pageChangedAt = DateTime.UtcNow; _index = 0; }

    private static void OnRevealChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.Loaded -= OnLoaded;
        if ((bool)e.NewValue) fe.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || !SystemParameters.ClientAreaAnimation) return;
        if ((DateTime.UtcNow - _pageChangedAt).TotalMilliseconds > 900) return;
        if (fe.RenderTransform is not null && fe.RenderTransform != Transform.Identity) return;
        var delay = TimeSpan.FromMilliseconds(Math.Min(_index++ * 55, 450));
        var tt = new TranslateTransform(0, 18);
        fe.RenderTransform = tt;
        fe.Opacity = 0; // invisible pendant le délai de la cascade (sinon la carte clignoterait avant son tour)
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(380);
        var fade = new DoubleAnimation(0, 1, dur) { BeginTime = delay, EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
        fade.Completed += (_, _) =>
        {
            fe.BeginAnimation(UIElement.OpacityProperty, null);
            fe.ClearValue(UIElement.OpacityProperty); // rend la main au style (certaines cartes s'atténuent d'elles-mêmes)
            fe.RenderTransform = Transform.Identity;
        };
        fe.BeginAnimation(UIElement.OpacityProperty, fade);
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, dur) { BeginTime = delay, EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
    }
}
