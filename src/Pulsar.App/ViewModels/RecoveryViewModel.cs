using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class JournalRowViewModel
{
    public JournalRowViewModel(JournalEntry e, bool canRestore, ICommand restore, ICommand restoreSession)
    {
        Entry = e;
        When = e.Timestamp.ToLocalTime().ToString("g");
        Title = e.Title;
        StatusText = e.Status switch
        {
            OperationStatus.Applied => "Appliquée",
            OperationStatus.VerifyFailed => "Appliquée (vérification échouée)",
            OperationStatus.Failed => "Échec",
            OperationStatus.SkippedNoBackup => "Non appliquée (sauvegarde impossible)",
            OperationStatus.Restored => "Restaurée",
            _ => e.Status.ToString()
        };
        Error = e.Error;
        CanRestore = canRestore;
        RestoreCommand = restore;
        RestoreSessionCommand = restoreSession;
    }
    public JournalEntry Entry { get; }
    public string When { get; }
    public string Title { get; }
    public string StatusText { get; }
    public string? Error { get; }
    public bool CanRestore { get; }
    public ICommand RestoreCommand { get; }
    public ICommand RestoreSessionCommand { get; }
}

public sealed class RecoveryViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private string _message = "";
    private bool _isBusy;

    public RecoveryViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        RefreshCommand = new RelayCommand(_ => _ = LoadAsync());
        RestoreCommand = new RelayCommand(p => { if (p is JournalRowViewModel r) _ = RestoreOneAsync(r.Entry); });
        RestoreSessionCommand = new RelayCommand(p => { if (p is JournalRowViewModel r) _ = RestoreSessionAsync(r.Entry); });
        RestorePointCommand = new RelayCommand(_ => _ = CreateRestorePointAsync(), _ => !_isBusy);
        OpenBackupFolderCommand = new RelayCommand(_ => OpenBackupFolder());
    }

    public ObservableCollection<JournalRowViewModel> Rows { get; } = new();
    public ICommand RefreshCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand RestoreSessionCommand { get; }
    public ICommand RestorePointCommand { get; }
    public ICommand OpenBackupFolderCommand { get; }

    public string Message { get => _message; private set => Set(ref _message, value); }
    public string BackupDirectory => _ctx.BackupDirectory;
    public bool IsEmpty => Rows.Count == 0;

    protected override void OnActiveChanged()
    {
        if (IsActive) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var all = await _ctx.Journal.ReadAllAsync();
            Rows.Clear();
            foreach (var e in all.OrderByDescending(e => e.Timestamp))
                Rows.Add(new JournalRowViewModel(e, _ctx.Engine.IsRestorable(e, all), RestoreCommand, RestoreSessionCommand));
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception ex)
        {
            App.Log("Lecture du journal : " + ex);
            Message = "Impossible de lire le journal : " + ex.Message;
        }
    }

    private async Task RestoreOneAsync(JournalEntry entry)
    {
        if (!_ctx.Confirm("Restaurer", $"Restaurer « {entry.Title} » à son état d'avant l'optimisation ?")) return;
        try
        {
            await _ctx.Engine.RestoreAsync(entry);
            Message = $"« {entry.Title} » a été restaurée.";
        }
        catch (Exception ex)
        {
            App.Log("Restauration : " + ex);
            Message = "Restauration impossible : " + ex.Message;
        }
        await LoadAsync();
    }

    private async Task RestoreSessionAsync(JournalEntry entry)
    {
        if (!_ctx.Confirm("Restaurer l'ensemble", "Restaurer toutes les optimisations restaurables appliquées lors de cette session ?")) return;
        try
        {
            var restored = await _ctx.Engine.RestoreSessionAsync(entry.SessionId);
            Message = restored.Count == 0 ? "Rien à restaurer pour cet ensemble." : $"{restored.Count} optimisation(s) restaurée(s).";
        }
        catch (Exception ex)
        {
            App.Log("Restauration de session : " + ex);
            Message = "Restauration impossible : " + ex.Message;
        }
        await LoadAsync();
    }

    private async Task CreateRestorePointAsync()
    {
        if (!_ctx.Confirm("Point de restauration Windows",
                "PULSAR va demander les droits administrateur uniquement pour créer un point de restauration Windows. Continuer ?")) return;
        _isBusy = true;
        Message = "Création du point de restauration…";
        var result = await RestorePointService.CreateAsync();
        Message = result.Message;
        _isBusy = false;
    }

    private void OpenBackupFolder()
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + BackupDirectory + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Message = "Impossible d'ouvrir le dossier : " + ex.Message;
        }
    }
}
