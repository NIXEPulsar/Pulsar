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

        // Le français est la seule langue livrée : on l'affiche tel quel au lieu de simuler un choix.
        Language = new ChoiceGroup(new (string, object)[] { ("Français", "fr") }, "fr") { IsEnabled = false };
        Theme = new ChoiceGroup(new (string, object)[] { ("Sombre", "Dark") }, "Dark") { IsEnabled = false };

        // L'état du démarrage automatique est lu dans Windows (source de vérité), pas dans un fichier.
        var startup = false;
        try { startup = StartupRegistration.IsEnabled(); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { App.Log("Lecture démarrage auto : " + ex.Message); }
        StartWithWindows = OnOff(startup);
        StartWithWindows.Changed += v => SetStartup((bool)v);

        Notifications = OnOff(s.NotificationsEnabled);
        Notifications.Changed += v => Save(() => ctx.Settings.Current.NotificationsEnabled = (bool)v);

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

    public ChoiceGroup Language { get; }
    public ChoiceGroup Theme { get; }
    public ChoiceGroup StartWithWindows { get; }
    public ChoiceGroup Notifications { get; }
    public ChoiceGroup Refresh { get; }
    public ChoiceGroup Retention { get; }

    /// <summary>L'overlay arrive avec le module Gaming ; tant qu'il n'existe pas, son réglage n'est pas proposé.</summary>
    public bool OverlayAvailable => true;
    public string OverlayNote => "Le raccourci bascule l'overlay (configurable dans le Gaming Center). Il est pris en compte immédiatement.";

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
            Message = enable ? "PULSAR démarrera avec Windows." : "Le démarrage automatique est désactivé.";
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
