using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pulsar.App.Controls;

/// <summary>
/// Fond de particules reliées, comme sur le site : quelques dizaines de points qui dérivent lentement, reliés par des
/// traits fins quand ils sont proches, légèrement attirés par la souris. Très léger (30 images/s, une centaine d'éléments
/// dessinés) et surtout <b>à l'arrêt</b> dès que PULSAR n'est pas au premier plan, réduit ou masqué : aucun coût pendant une partie.
/// Désactivable dans Réglages (« Fond animé »).
/// </summary>
public sealed class ParticleBackground : FrameworkElement
{
    private struct P { public double X, Y, Vx, Vy, R; }

    private const double LinkDistance = 150;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Random _rng = new(7);
    private readonly Pen[] _pens;
    private readonly Brush _dot;
    private P[] _p = Array.Empty<P>();
    private double _w, _h;
    private DateTime _last = DateTime.UtcNow;
    private Window? _window;

    /// <summary>Réglage « Fond animé » (lu à chaque image ; changeable à chaud depuis Réglages).</summary>
    public static bool Enabled { get; private set; } = true;
    private static event Action? EnabledChanged;
    /// <summary>Active ou coupe le fond animé (immédiat, sans redémarrage).</summary>
    public static void SetEnabled(bool value) { Enabled = value; EnabledChanged?.Invoke(); }

    public ParticleBackground()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
        _pens = new Pen[5];
        for (var i = 0; i < _pens.Length; i++)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(14 + i * 14), 60, 190, 235)); b.Freeze();
            var pen = new Pen(b, 1); pen.Freeze(); _pens[i] = pen;
        }
        _dot = new SolidColorBrush(Color.FromArgb(120, 90, 215, 255)); _dot.Freeze();
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            EnabledChanged += UpdateRunning;
            if (_window is not null) { _window.Activated += OnWindowChanged; _window.Deactivated += OnWindowChanged; _window.StateChanged += OnWindowChanged; _window.IsVisibleChanged += OnVisibleChanged; }
            UpdateRunning();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            EnabledChanged -= UpdateRunning;
            if (_window is not null) { _window.Activated -= OnWindowChanged; _window.Deactivated -= OnWindowChanged; _window.StateChanged -= OnWindowChanged; _window.IsVisibleChanged -= OnVisibleChanged; }
        };
    }

    private void OnWindowChanged(object? s, EventArgs e) => UpdateRunning();
    private void OnVisibleChanged(object s, DependencyPropertyChangedEventArgs e) => UpdateRunning();

    private bool ShouldRun => Enabled && SystemParameters.ClientAreaAnimation && _window is { IsVisible: true, IsActive: true } w && w.WindowState != WindowState.Minimized;

    private void UpdateRunning()
    {
        if (ShouldRun) { _last = DateTime.UtcNow; if (!_timer.IsEnabled) _timer.Start(); }
        else { _timer.Stop(); InvalidateVisual(); } // arrêt total : la dernière image reste, rien n'est recalculé
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        _w = info.NewSize.Width; _h = info.NewSize.Height;
        var n = (int)Math.Clamp(_w * _h / 26000, 20, 80);
        if (_p.Length != n)
        {
            _p = new P[n];
            for (var i = 0; i < n; i++) _p[i] = New(true);
        }
    }

    private P New(bool anywhere)
    {
        var a = _rng.NextDouble() * Math.PI * 2; var s = 6 + _rng.NextDouble() * 14;
        return new P { X = _rng.NextDouble() * _w, Y = anywhere ? _rng.NextDouble() * _h : _rng.NextDouble() * _h, Vx = Math.Cos(a) * s, Vy = Math.Sin(a) * s, R = 1 + _rng.NextDouble() * 1.4 };
    }

    private void Step()
    {
        if (!ShouldRun) { UpdateRunning(); return; }
        var now = DateTime.UtcNow; var dt = Math.Min(0.1, (now - _last).TotalSeconds); _last = now;
        Point? m = null;
        try { var mp = Mouse.GetPosition(this); if (mp.X >= 0 && mp.Y >= 0 && mp.X <= _w && mp.Y <= _h) m = mp; } catch (InvalidOperationException) { }
        for (var i = 0; i < _p.Length; i++)
        {
            ref var p = ref _p[i];
            if (m is { } mm)
            {
                var dx = mm.X - p.X; var dy = mm.Y - p.Y; var d2 = dx * dx + dy * dy;
                if (d2 < 180 * 180 && d2 > 1) { var d = Math.Sqrt(d2); var f = (1 - d / 180) * 22 * dt; p.Vx += dx / d * f; p.Vy += dy / d * f; }
            }
            // la vitesse revient doucement vers sa valeur de croisière
            var sp = Math.Sqrt(p.Vx * p.Vx + p.Vy * p.Vy);
            if (sp > 22) { p.Vx *= 1 - 1.5 * dt; p.Vy *= 1 - 1.5 * dt; }
            p.X += p.Vx * dt; p.Y += p.Vy * dt;
            if (p.X < -10) p.X = _w + 10; else if (p.X > _w + 10) p.X = -10;
            if (p.Y < -10) p.Y = _h + 10; else if (p.Y > _h + 10) p.Y = -10;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!Enabled || _p.Length == 0) return;
        var maxD2 = LinkDistance * LinkDistance;
        for (var i = 0; i < _p.Length; i++)
            for (var j = i + 1; j < _p.Length; j++)
            {
                var dx = _p[i].X - _p[j].X; var dy = _p[i].Y - _p[j].Y; var d2 = dx * dx + dy * dy;
                if (d2 >= maxD2) continue;
                var k = (int)((1 - d2 / maxD2) * (_pens.Length - 1) + 0.5);
                dc.DrawLine(_pens[k], new Point(_p[i].X, _p[i].Y), new Point(_p[j].X, _p[j].Y));
            }
        for (var i = 0; i < _p.Length; i++) dc.DrawEllipse(_dot, null, new Point(_p[i].X, _p[i].Y), _p[i].R, _p[i].R);
    }
}
