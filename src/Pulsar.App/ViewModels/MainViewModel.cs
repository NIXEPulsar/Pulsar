using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;

namespace Pulsar.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly PulsarContext _ctx;
    private PageViewModel _currentPage;
    private string? _notification;
    private DateTimeOffset _lastNotification = DateTimeOffset.MinValue;

    public MainViewModel(PulsarContext ctx)
    {
        _ctx = ctx;
        Pages = PageCatalog.CreateAll(ctx);
        _currentPage = Pages[0];
        _currentPage.IsSelected = true;
        _currentPage.IsActive = true;

        NavigateCommand = new RelayCommand(p => { if (p is PageViewModel page) CurrentPage = page; });
        ctx.NavigateTo = title => { if (Pages.FirstOrDefault(x => x.Title == title) is { } page) CurrentPage = page; };
        ctx.AutoModesChanged += () => { OnPropertyChanged(nameof(GamingModeAuto)); OnPropertyChanged(nameof(GamingModeText)); OnPropertyChanged(nameof(AutoFpsText)); };
        DismissNotificationCommand = new RelayCommand(_ => Notification = null);
        ctx.Monitoring.Updated += s =>
        {
            if (!ctx.Settings.Current.NotificationsEnabled) return;
            if (DateTimeOffset.Now - _lastNotification < TimeSpan.FromMinutes(5)) return;
            if (s.CpuTemperature.Value is { } c && c >= PcAnalyzer.CpuTempWarningC)
                Notify($"Processeur très chaud : {c:0} °C. Vérifiez le refroidissement.");
            else if (s.GpuTemperature.Value is { } g && g >= PcAnalyzer.GpuTempWarningC)
                Notify($"Carte graphique très chaude : {g:0} °C. Vérifiez la ventilation.");
        };
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        private set
        {
            var previous = _currentPage;
            if (!Set(ref _currentPage, value)) return;
            previous.IsSelected = false;
            previous.IsActive = false;
            value.IsSelected = true;
            value.IsActive = true;
        }
    }

    public string? Notification
    {
        get => _notification;
        private set { if (Set(ref _notification, value)) OnPropertyChanged(nameof(HasNotification)); }
    }
    public bool HasNotification => _notification is not null;

    /// <summary>Interrupteur de la barre latérale : prépare Windows (avec confirmation) à la détection d'un jeu.</summary>
    public bool GamingModeAuto
    {
        get => _ctx.Settings.Current.AutoGamingMode;
        set { if (value != _ctx.Settings.Current.AutoGamingMode) _ctx.SetAutoGamingMode(value); }
    }
    public string GamingModeText => GamingModeAuto ? "Actif" : "Inactif";
    public string AutoFpsText => _ctx.Settings.Current.AutoFps ? "FPS en jeu : ON" : "FPS en jeu : OFF";

    public ICommand NavigateCommand { get; }
    public ICommand DismissNotificationCommand { get; }

    private void Notify(string text)
    {
        _lastNotification = DateTimeOffset.Now;
        Notification = text;
    }
}
