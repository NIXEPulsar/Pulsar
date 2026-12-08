using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Licensing;
using Pulsar.Core.Localization;

namespace Pulsar.App.ViewModels;

/// <summary>Page « Boutique et licence » : édition en cours, achat, activation, vérification et informations de licence.</summary>
public sealed class StoreViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private readonly System.Windows.Threading.Dispatcher _ui;
    private string _keyInput = "";
    private string _message = "";
    private bool _busy;

    public StoreViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _ui = System.Windows.Application.Current.Dispatcher;
        ctx.License.Changed += () => _ui.BeginInvoke(new Action(RaiseAll));

        BuyCommand = new RelayCommand(_ => OpenSite("/acheter-premium"), _ => SiteAvailable);
        SiteCommand = new RelayCommand(_ => OpenSite("/"), _ => SiteAvailable);
        ManageCommand = new RelayCommand(_ => OpenSite("/licence"), _ => StoreConfigured);
        DownloadCommand = new RelayCommand(_ => OpenSite("/telecharger"), _ => SiteAvailable);
        PasteCommand = new RelayCommand(_ => Paste());
        ActivateCommand = new RelayCommand(async _ => await RunAsync(() => _ctx.License.ActivateAsync(KeyInput), clearKeyOnSuccess: true), _ => !Busy && StoreConfigured);
        RefreshCommand = new RelayCommand(async _ => await RunAsync(() => _ctx.License.RefreshAsync()), _ => !Busy && HasLicenseInfo);
        DeactivateCommand = new RelayCommand(async _ =>
        {
            if (!_ctx.Confirm("Libérer cet appareil ?", "PULSAR repassera en version Démo sur cet ordinateur et une place sera libérée pour activer votre licence ailleurs. Vous pourrez la réactiver avec votre clé.")) return;
            await RunAsync(() => _ctx.License.DeactivateAsync());
        }, _ => !Busy && IsPremium);
    }

    private LicenseInfo Info => _ctx.License.Current;
    public bool StoreConfigured => _ctx.License.Config.IsConfigured;
    public bool SiteAvailable => _ctx.License.Config.SiteAvailable;
    public bool IsPremium => Info.Edition == Edition.Premium;
    public bool HasLicenseInfo => Info.KeyHint is not null;

    public string EditionText => Info.Headline;
    public string DetailText => Info.Detail;
    public string EmailText => Loc.F("E-mail d'achat : {0}", Info.Email ?? "—");
    public string KeyText => Loc.F("Clé : se termine par {0}", Info.KeyHint ?? "—");
    public string DevicesText => Info.MaxActivations > 0 ? Loc.F("Appareils activés : {0} sur {1}", Info.Activations, Info.MaxActivations) : "";
    public string CheckText => Info.LastCheck is { } t ? Loc.F("Dernière vérification en ligne : {0}", t.ToLocalTime().ToString("g", Loc.Culture)) : "";

    public Visibility PremiumVisibility => IsPremium ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DemoVisibility => IsPremium ? Visibility.Collapsed : Visibility.Visible;
    public Visibility InfoVisibility => HasLicenseInfo ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ConfiguredVisibility => StoreConfigured ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NotConfiguredVisibility => SiteAvailable ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SiteVisibility => SiteAvailable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ActivateCardVisibility => !IsPremium && StoreConfigured ? Visibility.Visible : Visibility.Collapsed;

    public string KeyInput { get => _keyInput; set => Set(ref _keyInput, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) OnPropertyChanged(nameof(BusyVisibility)); } }
    public Visibility BusyVisibility => Busy ? Visibility.Visible : Visibility.Collapsed;

    public ICommand BuyCommand { get; }
    public ICommand SiteCommand { get; }
    public ICommand ManageCommand { get; }
    public ICommand DownloadCommand { get; }
    public ICommand PasteCommand { get; }
    public ICommand ActivateCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand DeactivateCommand { get; }

    protected override void OnActiveChanged()
    {
        if (IsActive) RaiseAll();
    }

    private void RaiseAll()
    {
        foreach (var n in new[]
        {
            nameof(StoreConfigured), nameof(IsPremium), nameof(HasLicenseInfo), nameof(EditionText), nameof(DetailText), nameof(EmailText), nameof(KeyText),
            nameof(DevicesText), nameof(CheckText), nameof(PremiumVisibility), nameof(DemoVisibility), nameof(InfoVisibility),
            nameof(ConfiguredVisibility), nameof(NotConfiguredVisibility), nameof(SiteVisibility), nameof(ActivateCardVisibility), nameof(SiteAvailable),
        }) OnPropertyChanged(n);
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RunAsync(Func<Task<LicenseResult>> action, bool clearKeyOnSuccess = false)
    {
        Busy = true; Message = "";
        try
        {
            var r = await action();
            Message = r.Message;
            if (r.Ok && clearKeyOnSuccess) KeyInput = "";
        }
        catch (Exception ex)
        {
            App.Log("Licence : " + ex);
            Message = "Une erreur est survenue pendant la vérification de la licence. Réessayez.";
        }
        finally { Busy = false; RaiseAll(); }
    }

    private void Paste()
    {
        try { if (Clipboard.ContainsText()) KeyInput = Clipboard.GetText().Trim(); }
        catch (System.Runtime.InteropServices.ExternalException) { Message = "Le presse-papiers est occupé : réessayez."; }
    }

    private void OpenSite(string path)
    {
        try
        {
            var url = _ctx.License.Config.Url(path);
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            App.Log("Ouverture du site : " + ex.Message);
            Message = "Impossible d'ouvrir le navigateur. Adresse du site : " + _ctx.License.Config.SiteUrl;
        }
    }
}

/// <summary>Remplace une page Premium tant qu'aucune licence valide n'est active : explique, et mène à la page de licence. Ne simule rien.</summary>
public sealed class LockedPageViewModel : PageViewModel
{
    public LockedPageViewModel(PageViewModel target, PulsarContext ctx)
        : base(target.Title, target.Icon, target.Description, ImplementationState.Implemented)
    {
        OpenStoreCommand = new RelayCommand(_ => ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
    }

    public ICommand OpenStoreCommand { get; }
}
