using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulsar.Core.Localization;

namespace Pulsar.App.Controls;

/// <summary>
/// Zone de test du clavier : montre les touches enfoncées en même temps et le maximum atteint (utile pour repérer le « ghosting »). Rien n'est enregistré.
/// Un clic démarre le test, un second clic l'arrête. Les touches sont lues au niveau de la fenêtre, donc le test marche même si le focus est ailleurs.
/// </summary>
public sealed class KeyTestBox : Border
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
    private readonly HashSet<Key> _down = new();
    private readonly KeyEventHandler _onDown, _onUp;
    private Window? _window;
    private bool _armed;
    private int _max;

    public KeyTestBox()
    {
        Height = 110;
        Cursor = Cursors.Hand;
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        BorderBrush = (Brush?)TryFindResource("BorderBrush") ?? Brushes.DimGray;
        Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
        _text.Foreground = (Brush?)TryFindResource("TextBrush") ?? Brushes.White;
        Child = _text;
        Reset();

        _onDown = (_, e) => { if (!_armed) return; _down.Add(Real(e)); _max = Math.Max(_max, _down.Count); Render(); e.Handled = true; };
        _onUp = (_, e) => { if (!_armed) return; _down.Remove(Real(e)); Render(); e.Handled = true; };

        MouseLeftButtonDown += (_, _) => { if (_armed) Stop(); else Start(); };
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is null) return;
            // « handledEventsToo » : on voit la touche même si un autre élément l'a déjà traitée.
            _window.AddHandler(Keyboard.PreviewKeyDownEvent, _onDown, true);
            _window.AddHandler(Keyboard.PreviewKeyUpEvent, _onUp, true);
            _window.Deactivated += OnDeactivated;
        };
        Unloaded += (_, _) =>
        {
            Stop();
            if (_window is null) return;
            _window.RemoveHandler(Keyboard.PreviewKeyDownEvent, _onDown);
            _window.RemoveHandler(Keyboard.PreviewKeyUpEvent, _onUp);
            _window.Deactivated -= OnDeactivated;
            _window = null;
        };
    }

    private void OnDeactivated(object? sender, EventArgs e) { _down.Clear(); if (_armed) Render(); }

    private void Start() { _armed = true; _down.Clear(); _max = 0; BorderBrush = (Brush?)TryFindResource("AccentBrush") ?? Brushes.Cyan; Render(); }

    private void Stop() { _armed = false; _down.Clear(); BorderBrush = (Brush?)TryFindResource("BorderBrush") ?? Brushes.DimGray; Reset(); }

    private static Key Real(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;

    private void Reset() => _text.Text = Loc.T("Cliquez ici, puis appuyez sur plusieurs touches en même temps pour tester votre clavier.");

    private void Render() =>
        _text.Text = Loc.F("Touches enfoncées : {0} ({1}) · maximum atteint : {2}",
            _down.Count == 0 ? "—" : string.Join(" + ", _down.Select(k => k.ToString())), _down.Count, _max)
            + "\n" + Loc.T("Test en cours : appuyez sur plusieurs touches. Cliquez à nouveau ici pour arrêter.");
}
