using System.Text;
using System.Text.Json;
using Pulsar.Core.Analysis;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>Plan « Performances élevées » : change uniquement le plan actif, restaure l'ancien plan à la demande.</summary>
public sealed class PowerPlanOptimization : IOptimization
{
    public string Id => "power.high-performance";
    public string Title => "Plan d'alimentation « Performances élevées »";
    public string Description => "Active le plan Performances élevées (ou Ultimate si présent) à la place du plan actuel.";
    public string Consequences => "Le processeur reste plus souvent à haute fréquence : meilleures performances constantes, mais plus de chaleur et de consommation" +
                                  (PowerPlans.HasBattery() ? ". Sur ce portable, l'autonomie sur batterie diminuera." : ".");
    public string Justification => "Le plan Économie d'énergie bride le processeur ; le plan actif est restauré à l'identique par PULSAR (Security & Recovery).";
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    private static Guid? Target(IReadOnlyList<PowerPlan> plans) =>
        plans.Any(p => p.Id == PowerPlans.Ultimate) ? PowerPlans.Ultimate
        : plans.Any(p => p.Id == PowerPlans.HighPerformance) ? PowerPlans.HighPerformance : null;

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        var plans = PowerPlans.List();
        var active = plans.FirstOrDefault(p => p.IsActive);
        if (Target(plans) is not { } target)
            return Task.FromResult(InspectionResult.NotNeeded(
                "Aucun plan Performances élevées n'existe sur ce PC (certains PC récents ne l'exposent pas). PULSAR n'en crée pas."));
        if (active is null) return Task.FromResult(InspectionResult.NotNeeded("Plan actif non lisible."));
        if (active.Id == PowerPlans.HighPerformance || active.Id == PowerPlans.Ultimate)
            return Task.FromResult(InspectionResult.Applied($"Plan déjà orienté performances : {active.Name}."));
        if (active.Id == PowerPlans.PowerSaver)
            return Task.FromResult(InspectionResult.Recommended($"Le plan actif est « {active.Name} » : il limite les performances."));
        if (active.Id == PowerPlans.Balanced)
            return Task.FromResult(InspectionResult.NotNeeded(
                $"Le plan « {active.Name} » convient à la plupart des usages. Performances élevées : optionnel, plus de chaleur et de consommation."));
        return Task.FromResult(InspectionResult.NotNeeded($"Plan personnalisé « {active.Name} » : non remplacé automatiquement."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var active = PowerPlans.GetActive() ?? throw new InvalidOperationException("Plan actif illisible : sauvegarde impossible.");
        return Task.FromResult(active.ToString());
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        var target = Target(PowerPlans.List()) ?? throw new InvalidOperationException("Plan Performances élevées introuvable.");
        PowerPlans.SetActive(target);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) =>
        Task.FromResult(PowerPlans.GetActive() is { } a && (a == PowerPlans.HighPerformance || a == PowerPlans.Ultimate));

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        if (!Guid.TryParse(backup, out var id)) throw new InvalidOperationException("Sauvegarde du plan illisible.");
        PowerPlans.SetActive(id);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Nettoyage du dossier temporaire de la session. Garde-fous : uniquement un dossier nommé « Temp »/« Tmp »,
/// uniquement des fichiers de plus de 24 h, jamais de lien symbolique ou point de jonction suivi,
/// aucun fichier personnel (Documents, Bureau, Téléchargements…) n'est concerné. Non réversible.
/// </summary>
public sealed class TempCleanupOptimization : IOptimization
{
    private readonly TimeSpan _minAge;
    private readonly string _dir;
    private (int Count, long Bytes) _before;

    private readonly string[] _allowedNames;
    private readonly long _recommendBytes;

    public TempCleanupOptimization() : this(Path.GetTempPath()) { }
    public TempCleanupOptimization(string tempDirectory) : this(tempDirectory, "cleanup.temp-files",
        "Nettoyage des fichiers temporaires",
        "Supprime les fichiers de plus de 24 h du dossier temporaire de votre session Windows.",
        "Suppression définitive (non réversible) de fichiers temporaires que les programmes recréent au besoin. " +
        "Aucun fichier personnel n'est touché. Les fichiers en cours d'utilisation sont ignorés.",
        "Libère de l'espace disque sans toucher aux données de l'utilisateur.",
        new[] { "Temp", "Tmp" }, 100L * 1024 * 1024) { }

    public TempCleanupOptimization(string directory, string id, string title, string description, string consequences,
        string justification, string[] allowedNames, long recommendBytes, TimeSpan? minAge = null)
    {
        _minAge = minAge ?? TimeSpan.FromHours(24);
        _dir = Path.GetFullPath(directory).TrimEnd('\\', '/');
        Id = id; Title = title; Description = description; Consequences = consequences; Justification = justification;
        _allowedNames = allowedNames; _recommendBytes = recommendBytes;
    }

    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public string Consequences { get; }
    public string Justification { get; }
    public bool RequiresAdministrator => false;
    public bool IsReversible => false;

    private bool IsSafeDirectory()
    {
        var name = Path.GetFileName(_dir);
        var parent = Path.GetDirectoryName(_dir);
        return _allowedNames.Any(n => name.Equals(n, StringComparison.OrdinalIgnoreCase))
               && !string.IsNullOrEmpty(parent) && Directory.Exists(_dir);
    }

    private IEnumerable<FileInfo> EligibleFiles()
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
        };
        var limit = DateTime.UtcNow - _minAge;
        foreach (var path in Directory.EnumerateFiles(_dir, "*", options))
        {
            FileInfo? info = null;
            try { info = new FileInfo(path); if (info.LastWriteTimeUtc >= limit) info = null; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (info is not null) yield return info;
        }
    }

    private (int Count, long Bytes) Scan()
    {
        int count = 0; long bytes = 0;
        foreach (var f in EligibleFiles()) { count++; try { bytes += f.Length; } catch (IOException) { } }
        return (count, bytes);
    }

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_dir))
            return Task.FromResult(InspectionResult.NotNeeded("Dossier absent : rien à nettoyer."));
        if (!IsSafeDirectory())
            return Task.FromResult(InspectionResult.NotNeeded("Dossier personnalisé : nettoyage refusé par sécurité."));
        var (count, bytes) = Scan();
        return Task.FromResult(bytes >= _recommendBytes
            ? InspectionResult.Recommended($"{ByteFormat.Format(bytes)} de fichiers temporaires anciens ({count} fichiers).")
            : InspectionResult.NotNeeded($"{ByteFormat.Format(bytes)} de fichiers temporaires anciens : gain faible."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        if (!IsSafeDirectory()) throw new InvalidOperationException("Dossier temporaire non sûr : opération refusée.");
        _before = Scan();
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            Directory = _dir, _before.Count, _before.Bytes, Note = "Fichiers supprimés définitivement : non restaurables."
        }));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        if (!IsSafeDirectory()) throw new InvalidOperationException("Dossier temporaire non sûr : opération refusée.");
        foreach (var f in EligibleFiles().ToList())
        {
            ct.ThrowIfCancellationRequested();
            try { f.Delete(); }
            catch (IOException) { /* en cours d'utilisation : ignoré */ }
            catch (UnauthorizedAccessException) { }
        }
        // Dossiers devenus vides (Directory.Delete sans récursion : échoue s'il reste un fichier).
        foreach (var d in Directory.EnumerateDirectories(_dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                     .OrderByDescending(x => x.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct)
    {
        var after = Scan();
        return Task.FromResult(_before.Count == 0 || after.Count < _before.Count);
    }

    public Task RestoreAsync(string backup, CancellationToken ct) =>
        throw new InvalidOperationException("Les fichiers temporaires supprimés ne sont pas récupérables.");
}

/// <summary>Catalogue documenté des optimisations proposées. Seules celles-ci peuvent être appliquées.</summary>
public static class OptimizationCatalog
{
    public static IReadOnlyList<IOptimization> Create(IRegistryStore reg, Func<string> backupDirectory)
    {
        void ExportReg(string id, string text)
        {
            var dir = backupDirectory();
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{id}.reg");
            File.WriteAllText(file, text, Encoding.Unicode); // UTF-16 LE : format attendu par regedit
        }

        static bool Is(RegValue? v, int expected) => v is { Kind: RegKind.DWord, Data: int i } && i == expected;

        var build = Environment.OSVersion.Version.Build;

        return new IOptimization[]
        {
            new RegistryOptimization("gaming.game-mode", "Mode Jeu de Windows",
                "Active le mode Jeu, qui donne la priorité au jeu au premier plan.",
                "Windows limite certaines tâches d'arrière-plan (comme les mises à jour de pilotes) pendant que vous jouez. Aucun effet hors jeu.",
                "Valeurs AutoGameModeEnabled/AllowAutoGameMode dans HKCU\\Software\\Microsoft\\GameBar : seul réglage officiel du mode Jeu, propre à l'utilisateur.",
                new[]
                {
                    new RegTweak(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", RegValue.DWord(1)),
                    new RegTweak(@"Software\Microsoft\GameBar", "AllowAutoGameMode", RegValue.DWord(1)),
                }, reg,
                r =>
                {
                    var v = r.Read(@"Software\Microsoft\GameBar", "AutoGameModeEnabled");
                    if (v is null) return InspectionResult.Applied("Aucun réglage personnalisé : Windows active le mode Jeu par défaut.");
                    return Is(v, 1) ? InspectionResult.Applied("Mode Jeu déjà activé.")
                                    : InspectionResult.Recommended("Le mode Jeu de Windows est désactivé sur ce PC.");
                }, ExportReg),

            new RegistryOptimization("gaming.background-capture", "Capture vidéo en arrière-plan (Xbox Game Bar)",
                "Désactive l'enregistrement automatique en arrière-plan de la Game Bar.",
                "Les clips « enregistrer les dernières secondes » ne fonctionneront plus. La capture en arrière-plan peut consommer du processeur, du GPU et du disque pendant les jeux.",
                "Valeurs GameDVR_Enabled (HKCU\\System\\GameConfigStore) et AppCaptureEnabled (HKCU\\...\\GameDVR) : réglages utilisateur officiels de la capture.",
                new[]
                {
                    new RegTweak(@"System\GameConfigStore", "GameDVR_Enabled", RegValue.DWord(0)),
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", RegValue.DWord(0)),
                }, reg,
                r =>
                {
                    var a = r.Read(@"System\GameConfigStore", "GameDVR_Enabled");
                    var b = r.Read(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
                    if (Is(a, 1) || Is(b, 1)) return InspectionResult.Recommended("La capture en arrière-plan est activée.");
                    if (Is(a, 0) || Is(b, 0)) return InspectionResult.Applied("Capture en arrière-plan déjà désactivée.");
                    return InspectionResult.NotNeeded("Aucune capture en arrière-plan activée n'a été détectée.");
                }, ExportReg),

            new RegistryOptimization("system.background-apps", "Applications en arrière-plan (Windows 10)",
                "Empêche les applications du Microsoft Store de s'exécuter en arrière-plan.",
                "Des applications comme Courrier, Météo ou Actualités ne se mettront plus à jour et n'enverront plus de notifications tant qu'elles sont fermées.",
                "Valeur GlobalUserDisabled de HKCU\\...\\BackgroundAccessApplications : interrupteur général officiel de Windows 10, propre à l'utilisateur.",
                new[] { new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", RegValue.DWord(1)) },
                reg,
                r =>
                {
                    if (build >= 22000)
                        return InspectionResult.NotNeeded("Windows 11 gère ce réglage application par application dans Paramètres → Applications.");
                    return Is(r.Read(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled"), 1)
                        ? InspectionResult.Applied("Applications en arrière-plan déjà désactivées.")
                        : InspectionResult.Recommended("Les applications du Store peuvent s'exécuter en arrière-plan.");
                }, ExportReg),

            new RegistryOptimization("visual.transparency", "Effets de transparence de Windows",
                "Désactive la transparence de la barre des tâches et des fenêtres.",
                "Apparence plus sobre. Réduit légèrement la charge graphique du bureau ; le gain en jeu n'est pas démontré.",
                "Valeur EnableTransparency de HKCU\\...\\Themes\\Personalize : réglage officiel de Paramètres → Personnalisation → Couleurs.",
                new[] { new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", RegValue.DWord(0)) },
                reg,
                r => Is(r.Read(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"), 0)
                    ? InspectionResult.Applied("Transparence déjà désactivée.")
                    : InspectionResult.NotNeeded("Optionnel (cosmétique) : non recommandé par défaut."), ExportReg),

            new PowerPlanOptimization(),
            new TempCleanupOptimization(),
            new TempCleanupOptimization(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D3DSCache"),
                "cleanup.shader-cache", "Cache de shaders DirectX",
                "Supprime les fichiers de plus de 24 h du cache de shaders DirectX de votre session.",
                "Suppression définitive. Windows et les jeux recréent ce cache : le prochain lancement d'un jeu peut être un peu plus long (recompilation des shaders). Aucun fichier personnel n'est touché.",
                "Le cache D3DSCache (dans %LOCALAPPDATA%) ne contient que des données recalculables ; il peut devenir volumineux.",
                new[] { "D3DSCache" }, 100L * 1024 * 1024),
            new TempCleanupOptimization(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"),
                "cleanup.crash-dumps", "Rapports de plantage anciens",
                "Supprime les fichiers de plus de 24 h du dossier des rapports de plantage de votre session.",
                "Suppression définitive. Ces fichiers ne servent qu'au diagnostic d'un plantage ; supprimez-les si vous n'enquêtez pas dessus. Aucun fichier personnel n'est touché.",
                "Le dossier CrashDumps (dans %LOCALAPPDATA%) contient uniquement des vidages mémoire de plantages, parfois de plusieurs Go.",
                new[] { "CrashDumps" }, 50L * 1024 * 1024),

            new RegistryOptimization("system.tips-suggestions", "Astuces et suggestions de Windows",
                "Désactive les suggestions et astuces affichées par Windows (menu Démarrer, notifications).",
                "Windows n'affichera plus de conseils ni d'applications suggérées. Aucun effet sur les performances de jeu mesurable ; réduit les distractions et quelques tâches d'arrière-plan.",
                "Valeurs SubscribedContent-338388/338389/310093Enabled et SystemPaneSuggestionsEnabled de HKCU\\...\\ContentDeliveryManager : réglages utilisateur officiels (Paramètres → Personnalisation).",
                new[]
                {
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338388Enabled", RegValue.DWord(0)),
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", RegValue.DWord(0)),
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-310093Enabled", RegValue.DWord(0)),
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", RegValue.DWord(0)),
                }, reg,
                r => Is(r.Read(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled"), 0)
                    ? InspectionResult.Applied("Suggestions déjà désactivées.")
                    : InspectionResult.NotNeeded("Optionnel (confort, pas de gain de performance démontré)."), ExportReg),

            new RegistryOptimization("visual.menu-delay", "Délai d'affichage des menus",
                "Réduit le délai d'ouverture des menus de Windows (de 400 ms à 100 ms).",
                "Les menus s'ouvrent plus vite. Purement visuel : aucun effet sur les FPS. Pris en compte à la prochaine ouverture de session.",
                "Valeur MenuShowDelay de HKCU\\Control Panel\\Desktop : réglage utilisateur standard de Windows.",
                new[] { new RegTweak(@"Control Panel\Desktop", "MenuShowDelay", RegValue.Str("100")) }, reg,
                r => r.Read(@"Control Panel\Desktop", "MenuShowDelay") is { Kind: RegKind.String, Data: string d } && d == "100"
                    ? InspectionResult.Applied("Délai déjà réduit.")
                    : InspectionResult.NotNeeded("Optionnel (confort visuel)."), ExportReg),
            new CloseAppsOptimization(),
            new StartupAppsOptimization(),

            new RegistryOptimization("visual.performance", "Effets visuels de Windows : performances",
                "Réduit les animations de Windows (fenêtres, barre des tâches) pour un bureau plus réactif.",
                "Windows s'affichera avec moins d'animations. Pris en compte à la prochaine ouverture de session ou au redémarrage de l'Explorateur. Aucun effet sur les FPS en jeu démontré.",
                "Valeurs VisualFXSetting (HKCU\\...\\Explorer\\VisualEffects), TaskbarAnimations (HKCU\\...\\Explorer\\Advanced) et MinAnimate (HKCU\\Control Panel\\Desktop\\WindowMetrics) : réglages de Paramètres système avancés → Performances.",
                new[]
                {
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", RegValue.DWord(2)),
                    new RegTweak(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", RegValue.DWord(0)),
                    new RegTweak(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", RegValue.Str("0")),
                }, reg,
                r => Is(r.Read(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting"), 2)
                    ? InspectionResult.Applied("Effets visuels déjà réglés sur performances.")
                    : InspectionResult.Recommended("Les animations de Windows sont actives : les réduire rend le bureau plus réactif."), ExportReg),

            new RegistryOptimization("input.mouse-precision", "Précision du pointeur (sans accélération)",
                "Désactive « Améliorer la précision du pointeur » : le curseur suit exactement le mouvement de la souris.",
                "Le curseur Windows n'est plus accéléré : la distance parcourue ne dépend plus de la vitesse du geste. Plus constant pour viser en jeu. Pris en compte à la prochaine ouverture de session.",
                "Valeurs MouseSpeed, MouseThreshold1 et MouseThreshold2 de HKCU\\Control Panel\\Mouse : case « Améliorer la précision du pointeur » de Paramètres → Souris.",
                new[]
                {
                    new RegTweak(@"Control Panel\Mouse", "MouseSpeed", RegValue.Str("0")),
                    new RegTweak(@"Control Panel\Mouse", "MouseThreshold1", RegValue.Str("0")),
                    new RegTweak(@"Control Panel\Mouse", "MouseThreshold2", RegValue.Str("0")),
                }, reg,
                r => r.Read(@"Control Panel\Mouse", "MouseSpeed") is { Kind: RegKind.String, Data: string d } && d == "0"
                    ? InspectionResult.Applied("Accélération du pointeur déjà désactivée.")
                    : InspectionResult.NotNeeded("Optionnel : change la sensation du curseur ; utile surtout pour les jeux de tir."), ExportReg),

            new TempCleanupOptimization(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data"),
                "cleanup.cache-edge", "Cache du navigateur Edge",
                "Supprime les fichiers du cache d'Edge (profil par défaut) vieux de plus d'une heure.",
                "Suppression définitive. Edge recrée son cache : les sites visités récemment se rechargeront un peu moins vite la première fois. Mots de passe, favoris et historique ne sont pas touchés.",
                "Le dossier Cache_Data d'Edge ne contient que des copies de pages web, recréées automatiquement.",
                new[] { "Cache_Data" }, 300L * 1024 * 1024, TimeSpan.FromHours(1)),
            new TempCleanupOptimization(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data", "Default", "Cache", "Cache_Data"),
                "cleanup.cache-chrome", "Cache du navigateur Chrome",
                "Supprime les fichiers du cache de Chrome (profil par défaut) vieux de plus d'une heure.",
                "Suppression définitive. Chrome recrée son cache : les sites visités récemment se rechargeront un peu moins vite la première fois. Mots de passe, favoris et historique ne sont pas touchés.",
                "Le dossier Cache_Data de Chrome ne contient que des copies de pages web, recréées automatiquement.",
                new[] { "Cache_Data" }, 300L * 1024 * 1024, TimeSpan.FromHours(1)),
        };
    }
}
