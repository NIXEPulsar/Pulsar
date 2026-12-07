using System.Windows.Threading;

namespace Pulsar.App.Services;

/// <summary>
/// Fait « monter » un compteur jusqu'à sa valeur RÉELLE (mesurée) : la valeur finale affichée est toujours exactement la mesure,
/// l'animation ne fait qu'interpoler vers elle. Le minuteur n'existe que pendant l'animation (aucun coût au repos).
/// </summary>
public sealed class CounterAnimator
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private DateTime _start;
    private double _from, _to;
    private TimeSpan _duration;
    private Action<double>? _set;
    private Action? _done;

    public CounterAnimator() => _timer.Tick += (_, _) => Tick();

    /// <summary>Vers <paramref name="to"/> depuis <paramref name="from"/> ; <paramref name="set"/> reçoit chaque valeur intermédiaire puis la valeur exacte.</summary>
    public void Run(double from, double to, Action<double> set, TimeSpan? duration = null, Action? done = null)
    {
        _timer.Stop();
        _from = from; _to = to; _set = set; _done = done; _duration = duration ?? TimeSpan.FromMilliseconds(800); _start = DateTime.UtcNow;
        if (!System.Windows.SystemParameters.ClientAreaAnimation || _duration <= TimeSpan.Zero) { set(to); done?.Invoke(); return; }
        _timer.Start();
    }

    private void Tick()
    {
        var t = Math.Min(1.0, (DateTime.UtcNow - _start) / _duration);
        var eased = 1 - Math.Pow(1 - t, 3); // décélération douce
        if (t >= 1.0) { _timer.Stop(); _set?.Invoke(_to); _done?.Invoke(); return; }
        _set?.Invoke(_from + (_to - _from) * eased);
    }
}
