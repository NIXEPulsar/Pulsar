using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    // ---- Messages qui s'effacent seuls ----

    /// <summary>
    /// Message de résultat (« 3 réglages appliqués… ») : bien visible, puis s'efface doucement après quelques secondes.
    /// Un message en cours (qui finit par « … ») reste affiché ; tout nouveau message réapparaît immédiatement.
    /// </summary>
    public static readonly DependencyProperty AutoFadeProperty =
        DependencyProperty.RegisterAttached("AutoFade", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAutoFadeChanged));
    public static bool GetAutoFade(DependencyObject o) => (bool)o.GetValue(AutoFadeProperty);
    public static void SetAutoFade(DependencyObject o, bool v) => o.SetValue(AutoFadeProperty, v);

    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private static void OnAutoFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Loaded -= OnFadeLoaded; tb.Unloaded -= OnFadeUnloaded;
        TextDescriptor.RemoveValueChanged(tb, OnFadeTextChanged);
        if (!(bool)e.NewValue) return;
        tb.Loaded += OnFadeLoaded; tb.Unloaded += OnFadeUnloaded;
        if (tb.IsLoaded) OnFadeLoaded(tb, new RoutedEventArgs());
    }

    private static void OnFadeLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock tb) return;
        TextDescriptor.RemoveValueChanged(tb, OnFadeTextChanged);
        TextDescriptor.AddValueChanged(tb, OnFadeTextChanged);
        // Retour sur la page : un ancien message ne réapparaît pas.
        tb.BeginAnimation(UIElement.OpacityProperty, null);
        tb.Opacity = string.IsNullOrEmpty(tb.Text) || IsOngoing(tb.Text) ? 1 : 0;
    }

    private static void OnFadeUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb) TextDescriptor.RemoveValueChanged(tb, OnFadeTextChanged);
    }

    private static bool IsOngoing(string text) => text.TrimEnd().EndsWith("…", StringComparison.Ordinal) || text.TrimEnd().EndsWith("...", StringComparison.Ordinal);

    private static void OnFadeTextChanged(object? sender, EventArgs e)
    {
        if (sender is not TextBlock tb) return;
        tb.BeginAnimation(UIElement.OpacityProperty, null);
        tb.Opacity = 1;
        if (string.IsNullOrEmpty(tb.Text) || IsOngoing(tb.Text)) return;
        // Plus le message est long, plus il reste affiché (12 s minimum).
        var hold = TimeSpan.FromSeconds(Math.Clamp(tb.Text.Length / 12.0, 12, 30));
        tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(700))
        { BeginTime = hold, FillBehavior = FillBehavior.HoldEnd });
    }

    // ---- Survol des cartes ----

    /// <summary>La carte se soulève légèrement au survol de la souris.</summary>
    public static readonly DependencyProperty HoverLiftProperty =
        DependencyProperty.RegisterAttached("HoverLift", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnHoverLiftChanged));
    public static bool GetHoverLift(DependencyObject o) => (bool)o.GetValue(HoverLiftProperty);
    public static void SetHoverLift(DependencyObject o, bool v) => o.SetValue(HoverLiftProperty, v);

    private static void OnHoverLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.MouseEnter -= OnLiftEnter; fe.MouseLeave -= OnLiftLeave;
        if (!(bool)e.NewValue) return;
        fe.MouseEnter += OnLiftEnter; fe.MouseLeave += OnLiftLeave;
    }

    private static void Lift(FrameworkElement fe, double to)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        if (fe.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            if (fe.RenderTransform is not null && fe.RenderTransform != Transform.Identity) return;   // cascade d'apparition en cours
            tt = new TranslateTransform();
            fe.RenderTransform = tt;
        }
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void OnLiftEnter(object sender, MouseEventArgs e) { if (sender is FrameworkElement fe) Lift(fe, -3); }
    private static void OnLiftLeave(object sender, MouseEventArgs e) { if (sender is FrameworkElement fe) Lift(fe, 0); }
}
