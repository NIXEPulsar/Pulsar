using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulsar.Core.Localization;

namespace Pulsar.App.Controls;

/// <summary>Zone de test du clavier : montre les touches enfoncées en même temps et le maximum atteint (utile pour repérer le « ghosting »). Rien n'est enregistré.</summary>
public sealed class KeyTestBox : Border
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
    private readonly HashSet<Key> _down = new();
    private int _max;

    public KeyTestBox()
    {
        Height = 110;
        Focusable = true;
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        BorderBrush = (Brush?)TryFindResource("BorderBrush") ?? Brushes.DimGray;
        Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
        _text.Foreground = (Brush?)TryFindResource("TextBrush") ?? Brushes.White;
        Child = _text;
        Reset();
        MouseDown += (_, _) => Focus();
        GotKeyboardFocus += (_, _) => { _max = 0; _down.Clear(); Render(); };
        LostKeyboardFocus += (_, _) => { _down.Clear(); Reset(); };
        PreviewKeyDown += (_, e) => { _down.Add(Real(e)); _max = Math.Max(_max, _down.Count); Render(); e.Handled = true; };
        PreviewKeyUp += (_, e) => { _down.Remove(Real(e)); Render(); e.Handled = true; };
    }

    private static Key Real(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;

    private void Reset() => _text.Text = Loc.T("Cliquez ici, puis appuyez sur plusieurs touches en même temps pour tester votre clavier.");

    private void Render() =>
        _text.Text = Loc.F("Touches enfoncées : {0} ({1}) · maximum atteint : {2}",
            _down.Count == 0 ? "—" : string.Join(" + ", _down.Select(k => k.ToString())), _down.Count, _max);
}
