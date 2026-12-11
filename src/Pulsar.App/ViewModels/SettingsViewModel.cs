using System.Windows.Input;
using Microsoft.Win32;
using Pulsar.App.Services;
using Pulsar.Core.Settings;

namespace Pulsar.App.ViewModels;

public sealed class SettingsViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private string _message = "";
    private string _hotkeyText;
    private string _backupDirectory;

    public SettingsViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        var s = ctx.Settings.Current;
        _hotkeyText = s.OverlayHotkey;
        _backupDirectory = s.BackupDirectory ?? DefaultBackupDirectory;

        // Les noms de langue restent dans leur propre langue ; le changement s'applique au redémarrage.
        _startLanguage = Pulsar.Core.Localization.Loc.IsEnglish ? "en" : "fr";
        Language = new ChoiceGroup(new (string, object)[] { ("Français", "fr"), ("English", "en") }, _startLanguage);
        Language.Changed += v =>
        {
            Save(() => ctx.Settings.Current.Language = (string)v);
            RestartNeeded = (string)v != _startLanguage;
            if (RestartNeeded) Message = "Redémarrez PULSAR pour appliquer la langue.";
        };
        RestartCommand = new RelayCommand(_ => RestartApp());
        Theme = new ChoiceGroup(new (string, object)[] { ("Sombre", "Dark") }, "Dark") { IsEnabled = false };

        // L'état du démarrage automatique est lu dans Windows (source de vérité), pas dans un fichier.
        var startup = false;
        try { startup = StartupRegistration.IsEnabled(); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { App.Log("Lecture démarrage auto : " + ex.Message); }
        StartWithWindows = OnOff(startup);
        StartWithWindows.Changed += v => SetStartup((bool)v);

        CloseBehavior = new ChoiceGroup(new (string, object)[]
            { ("Réduire dans la zone de notification", AppSettings.CloseToTray), ("Fermer l'application", AppSettings.CloseExit) }, s.CloseBehavior);
        CloseBehavior.Changed += v => Save(() => ctx.Settings.Current.CloseBehavior = (string)v);

        AnimatedBackground = OnOff(s.AnimatedBackground);
        AnimatedBackground.Changed += v => Save(() => { ctx.Settings.Current.AnimatedBackground = (bool)v; Controls.ParticleBackground.SetEnabled((bool)v); });

        ThermalAlert = OnOff(s.ThermalAlert);
        ThermalAlert.Changed += v => Save(() => ctx.Settings.Current.ThermalAlert = (bool)v);

        AutoUpdateCheck = OnOff(s.AutoUpdateCheck);
        AutoUpdateCheck.Changed += v => Save(() => ctx.Settings.Current.AutoUpdateCheck = (bool)v);

        Notifications = OnOff(s.NotificationsEnabled);
        Notifications.Changed += v => Save(() => ctx.Settings.Current.NotificationsEnabled = (bool)v);

        AutoGamingMode = OnOff(ctx.EffectiveAutoGamingMode);
        AutoGamingMode.Changed += v =>
        {
            if ((bool)v && !ctx.License.IsPremium) { AutoGamingMode.SetSilently(false); Message = PremiumOnly; return; }
            Save(() => { ctx.Settings.Current.AutoGamingMode = (bool)v; ctx.UpdateWatcher(); ctx.NotifyAutoModesChanged(); });
        };

        ScheduledCheckup = OnOff(s.ScheduledCheckup && ctx.License.IsPremium);
        ScheduledCheckup.Changed += v =>
        {
            if ((bool)v && !ctx.License.IsPremium) { ScheduledCheckup.SetSilently(false); Message = PremiumOnly; return; }
            Save(() => ctx.Settings.Current.ScheduledCheckup = (bool)v);
            OnPropertyChanged(nameof(ScheduledCheckupText));
        };

        AutoFps = OnOff(ctx.EffectiveAutoFps);
        ctx.AutoModesChanged += () =>
        {
            AutoGamingMode.SetSilently(ctx.EffectiveAutoGamingMode); AutoFps.SetSilently(ctx.EffectiveAutoFps);
            OnPropertyChanged(nameof(OverlayNote));
        };
        AutoFps.Changed += v =>
        {
            if ((bool)v && !ctx.License.IsPremium) { AutoFps.SetSilently(false); Message = PremiumOnly; return; }
            Save(() => { ctx.Settings.Current.AutoFps = (bool)v; ctx.UpdateWatcher(); ctx.NotifyAutoModesChanged(); });
        };

        Refresh = new ChoiceGroup(new (string, object)[]
            { ("0,25 s", 250), ("0,5 s", 500), ("1 s", 1000), ("2 s", 2000), ("5 s", 5000) }, s.RefreshIntervalMs);
        Refresh.Changed += v => Save(() => ctx.Settings.Current.RefreshIntervalMs = (int)v);

        Retention = new ChoiceGroup(new (string, object)[]
            { ("7 jours", 7), ("30 jours", 30), ("90 jours", 90), ("1 an", 365) }, s.HistoryRetentionDays);
        Retention.Changed += v => Save(() => ctx.Settings.Current.HistoryRetentionDays = (int)v);

        BrowseCommand = new RelayCommand(_ => Browse());
        ResetBackupCommand = new RelayCommand(_ =>
        {
            BackupDirectory = DefaultBackupDirectory;
            Save(() => ctx.Settings.Current.BackupDirectory = null);
        });
    }

    public static string DefaultBackupDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "Backups");

    private readonly string _startLanguage;
    private bool _restartNeeded;
    public ChoiceGroup Language { get; }
    public ICommand RestartCommand { get; }
    public bool RestartNeeded { get => _restartNeeded; private set { if (Set(ref _restartNeeded, value)) OnPropertyChanged(nameof(RestartVisibility)); } }
    public System.Windows.Visibility RestartVisibility => RestartNeeded ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    private void RestartApp()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--restarted") { UseShellExecute = true });
            App.Quit();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            App.Log("Redémarrage : " + ex.Message);
            Message = "Impossible de redémarrer : fermez puis relancez PULSAR.";
        }
    }
    public ChoiceGroup Theme { get; }
    public ChoiceGroup StartWithWindows { get; }
    public ChoiceGroup CloseBehavior { get; }
    public ChoiceGroup Notifications { get; }
    public ChoiceGroup AnimatedBackground { get; }
    public ChoiceGroup AutoUpdateCheck { get; }
    public ChoiceGroup ThermalAlert { get; }
    public ChoiceGroup ScheduledCheckup { get; }
    public string ScheduledCheckupText => _ctx.Settings.Current.LastScheduledCheckup is { } last
        ? Pulsar.Core.Localization.Loc.F("Dernier check-up automatique : {0}", last.LocalDateTime.ToString("g", Pulsar.Core.Localization.Loc.Culture))
        : Pulsar.Core.Localization.Loc.T("Aucun check-up automatique pour l'instant.");
    /// <summary>Version installée, affichée dans la carte des mises à jour.</summary>
    public string VersionText => Pulsar.Core.Localization.Loc.F("Version installée : {0}", Services.UpdateService.CurrentVersion);
    public ChoiceGroup AutoGamingMode { get; }
    public ChoiceGroup AutoFps { get; }
    public ChoiceGroup Refresh { get; }
    public ChoiceGroup Retention { get; }

    /// <summary>L'overlay arrive avec le module Gaming ; tant qu'il n'existe pas, son réglage n'est pas proposé.</summary>
    public bool OverlayAvailable => true;
    private const string PremiumOnly = "Fonction réservée à PULSAR Premium : activez votre licence dans « Boutique et licence ».";
    public string OverlayNote => _ctx.License.IsPremium
        ? "Le raccourci bascule l'overlay (configurable dans le Gaming). Il est pris en compte immédiatement."
        : "L'overlay est une fonction PULSAR Premium : activez votre licence dans « Boutique et licence » pour l'utiliser.";

    protected override void OnActiveChanged()
    {
        if (IsActive) Refresh.SetSilently(_ctx.Settings.Current.RefreshIntervalMs);
    }

    public ICommand BrowseCommand { get; }
    public ICommand ResetBackupCommand { get; }

    public string Message { get => _message; private set => Set(ref _message, value); }

    public string HotkeyText
    {
        get => _hotkeyText;
        set
        {
            if (!Hotkey.TryParse(value, out var hk) || hk is null)
            {
                Message = "Raccourci invalide : utilisez au moins un modificateur et une touche, par ex. Ctrl+Shift+F10.";
                OnPropertyChanged();
                return;
            }
            Set(ref _hotkeyText, hk.ToString());
            Save(() => _ctx.Settings.Current.OverlayHotkey = hk.ToString());
            _ctx.Overlay.RegisterConfiguredHotkey();
            Message = _ctx.Overlay.HotkeyStatus;
        }
    }

    public string BackupDirectory { get => _backupDirectory; private set => Set(ref _backupDirectory, value); }

    private static ChoiceGroup OnOff(bool current) =>
        new(new (string, object)[] { ("Activé", true), ("Désactivé", false) }, current);

    private void SetStartup(bool enable)
    {
        try
        {
            StartupRegistration.SetEnabled(enable);
            Message = enable ? "PULSAR démarrera avec Windows, dans la zone de notification." : "Le démarrage automatique est désactivé.";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or InvalidOperationException)
        {
            App.Log("Démarrage automatique : " + ex.Message);
            StartWithWindows.SetSilently(!enable);
            Message = "Impossible de modifier le démarrage automatique : " + ex.Message;
        }
    }

    private void Browse()
    {
        var dialog = new OpenFolderDialog { Title = "Dossier des sauvegardes PULSAR", InitialDirectory = BackupDirectory };
        if (dialog.ShowDialog() != true) return;
        BackupDirectory = dialog.FolderName;
        Save(() => _ctx.Settings.Current.BackupDirectory = dialog.FolderName);
    }

    private void Save(Action change)
    {
        try
        {
            change();
            _ctx.Settings.Save();
            Message = "Réglage enregistré.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Log("Enregistrement des réglages : " + ex.Message);
            Message = "Impossible d'enregistrer le réglage : " + ex.Message;
        }
    }
}
