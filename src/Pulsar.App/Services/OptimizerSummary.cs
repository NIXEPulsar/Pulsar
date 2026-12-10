namespace Pulsar.App.Services;

/// <summary>Combien de réglages sont déjà appliqués / restent à faire d'après la dernière analyse (accueil : compteurs).</summary>
public sealed class OptimizerSummary
{
    public bool Analyzed { get; private set; }
    public int Applied { get; private set; }
    public int Pending { get; private set; }
    public event Action? Changed;

    public void Set(int applied, int pending)
    {
        Analyzed = true; Applied = applied; Pending = pending;
        var ui = System.Windows.Application.Current?.Dispatcher;
        if (ui is null || ui.CheckAccess()) Changed?.Invoke(); else ui.BeginInvoke(new Action(() => Changed?.Invoke()));
    }
}
