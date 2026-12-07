using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>
/// Mode Gaming : prépare Windows avant de jouer avec les réglages déjà documentés (mode Jeu, capture en arrière-plan,
/// plan d'alimentation). Même chaîne que Pulsar Boost : confirmation explicite listant les conséquences, sauvegarde,
/// application, vérification, journal, restauration possible dans Security &amp; Recovery. Rien n'est modifié sans validation.
/// </summary>
public sealed class GamingModeService
{
    private static readonly string[] Ids = { "gaming.game-mode", "gaming.background-capture", "power.high-performance" };
    private readonly PulsarContext _ctx;
    private bool _busy;

    public GamingModeService(PulsarContext ctx) => _ctx = ctx;

    public Guid? LastSession { get; private set; }

    public async Task<string> PrepareAsync(string? game)
    {
        if (_busy) return "Une préparation est déjà en cours.";
        _busy = true;
        try
        {
            var results = await Task.Run(() => _ctx.Engine.AnalyzeAsync());
            var todo = results.Where(r => Ids.Contains(r.Optimization.Id) && !r.Result.AlreadyApplied &&
                    (r.Result.IsRecommended || (r.Optimization.Id == "power.high-performance" && r.Result.Reason.Contains("convient"))))
                .Select(r => r.Optimization).ToList();
            if (todo.Count == 0) return "Windows est déjà prêt pour jouer : aucun réglage à modifier.";

            var text = (game is null ? "" : $"Jeu : {game}\n\n") +
                       string.Join("\n\n", todo.Select(o => $"• {o.Title}\n  {o.Consequences}")) +
                       "\n\nChaque état d'origine est sauvegardé avant modification ; tout est réversible dans Security & Recovery.";
            if (!_ctx.Confirm("Mode Gaming : préparer Windows", text)) return "Aucune modification effectuée.";

            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(todo, UserConfirmation.For(todo)));
            LastSession = report.SessionId;
            return $"Mode Gaming : {report.AppliedCount} réglage(s) appliqué(s) et vérifié(s), {report.ProblemCount} problème(s). " +
                   "Pour tout annuler : Security & Recovery.";
        }
        catch (Exception ex)
        {
            App.Log("Mode Gaming : " + ex);
            return "Le Mode Gaming a échoué : " + ex.Message;
        }
        finally { _busy = false; }
    }

    public async Task<string> UndoAsync()
    {
        if (LastSession is not { } id) return "Aucun Mode Gaming appliqué pendant cette session : utilisez Security & Recovery.";
        try
        {
            var restored = await Task.Run(() => _ctx.Engine.RestoreSessionAsync(id));
            LastSession = null;
            return $"{restored.Count(e => e.Status == OperationStatus.Restored)} réglage(s) restauré(s).";
        }
        catch (Exception ex)
        {
            App.Log("Annulation Mode Gaming : " + ex);
            return "Restauration impossible : " + ex.Message;
        }
    }
}
