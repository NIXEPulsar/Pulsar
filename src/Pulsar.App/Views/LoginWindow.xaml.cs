using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Localization;

namespace Pulsar.App.Views;

/// <summary>Écran de connexion affiché au lancement. DialogResult vrai = continuer (connecté ou sans compte), faux = quitter l'application.</summary>
public partial class LoginWindow : Window
{
    private readonly AccountSessionService _account;
    private readonly string _siteUrl;
    private CancellationTokenSource? _cts;

    public LoginWindow(AccountSessionService account, string siteUrl)
    {
        InitializeComponent();
        Title = Loc.T("PULSAR — Connexion");
        LoginButton.Content = Loc.T("SE CONNECTER");
        GoogleButton.Content = Loc.T("SE CONNECTER AVEC GOOGLE");
        DiscordButton.Content = Loc.T("SE CONNECTER AVEC DISCORD");
        SkipButton.Content = Loc.T("Continuer sans compte (version démo)");
        _account = account; _siteUrl = siteUrl.TrimEnd('/');
        if (!account.SiteAvailable) ShowStatus("Site PULSAR non configuré : seule la version sans compte est disponible.");
        Closing += (_, _) => _cts?.Cancel();
    }

    private void ShowStatus(string message) { StatusText.Text = Loc.T(message); StatusBox.Visibility = Visibility.Visible; }
    private void Busy(bool busy) { LoginButton.IsEnabled = GoogleButton.IsEnabled = DiscordButton.IsEnabled = !busy; }
    private void Finish() { DialogResult = true; Close(); }

    private async void OnLogin(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(EmailBox.Text) || PasswordBox.Password.Length == 0) { ShowStatus("Entre ton email et ton mot de passe."); return; }
        Busy(true); ShowStatus("Authentification en cours…");
        var (ok, message) = await _account.LoginWithPasswordAsync(EmailBox.Text, PasswordBox.Password);
        Busy(false);
        if (ok) Finish(); else ShowStatus(message);
    }

    private void OnPasswordKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && LoginButton.IsEnabled) OnLogin(sender, e); }

    private Task ProviderAsync(string provider) => RunProviderAsync(provider);
    private async Task RunProviderAsync(string provider)
    {
        _cts?.Cancel(); _cts = new CancellationTokenSource();
        Busy(true); ShowStatus("Termine la connexion dans ton navigateur, puis reviens ici…");
        var (ok, message) = await _account.LoginWithProviderAsync(provider, _cts.Token);
        Busy(false);
        if (ok) Finish(); else ShowStatus(message);
    }
    private async void OnGoogle(object sender, RoutedEventArgs e) => await ProviderAsync("google");
    private async void OnDiscord(object sender, RoutedEventArgs e) => await ProviderAsync("discord");

    private void OnSkip(object sender, RoutedEventArgs e) { _cts?.Cancel(); Finish(); }
    private void OnRegister(object sender, RoutedEventArgs e) => OpenSite("/connexion");
    private void OpenSite(string path)
    {
        if (!_account.SiteAvailable) return;
        try { Process.Start(new ProcessStartInfo(_siteUrl + path) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log("Navigateur : " + ex.Message); ShowStatus("Impossible d'ouvrir le navigateur."); }
    }
}
