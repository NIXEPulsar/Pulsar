using System.Collections.ObjectModel;
using System.Net;
using System.Windows;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Localization;
using Pulsar.Core.Models;
using Pulsar.Core.Network;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class NetworkFindingViewModel
{
    public NetworkFindingViewModel(NetworkFinding f)
    {
        Title = f.Title; Explanation = f.Explanation; Advice = f.Advice;
        switch (f.Severity)
        {
            case FindingSeverity.Ok: Glyph = "\uE73E"; Color = "#3DDC97"; break;
            case FindingSeverity.Info: Glyph = "\uE946"; Color = "#00E5FF"; break;
            case FindingSeverity.Warning: Glyph = "\uE7BA"; Color = "#FFB454"; break;
            default: Glyph = "\uEA39"; Color = "#FF6B6B"; break;
        }
    }
    public string Title { get; }
    public string Explanation { get; }
    public string Advice { get; }
    public string Glyph { get; }
    public string Color { get; }
}

public sealed class DnsRowViewModel
{
    public DnsRowViewModel(DnsResult r, bool best)
    {
        Name = r.Name + (r.IsCurrent ? " " + Loc.T("(actuel)") : "");
        Address = r.Address;
        Median = r.MedianMs is { } m ? m.ToString("0", Loc.Culture) + " ms" : Loc.T("Pas de réponse");
        Answered = $"{r.Answered}/{r.Asked}";
        Badge = best ? Loc.T("Le plus rapide") : "";
    }
    public string Name { get; }
    public string Address { get; }
    public string Median { get; }
    public string Answered { get; }
    public string Badge { get; }
}

public sealed class ConnectionRowViewModel
{
    public ConnectionRowViewModel(NetworkSystem.ProcessConnections c)
    {
        Name = c.Name;
        Count = c.Connections.ToString();
        Note = c.KnownTransferApp ? Loc.T("Synchronisation ou téléchargement connu") : "";
    }
    public string Name { get; }
    public string Count { get; }
    public string Note { get; }
}

/// <summary>Page Network : mesures en direct, diagnostic expliqué, DNS, profils Gaming Network / Balanced Network.</summary>
public sealed class NetworkViewModel : PageViewModel
{
    private static readonly string[] ProbeHosts = { "www.microsoft.com", "www.wikipedia.org", "www.cloudflare.com" };
    private static readonly (string Name, string Primary, string Secondary)[] PublicDns =
    {
        ("Cloudflare", "1.1.1.1", "1.0.0.1"), ("Google", "8.8.8.8", "8.8.4.4"), ("Quad9", "9.9.9.9", "149.112.112.112"),
    };
    private const string PremiumOnly = "Fonction réservée à PULSAR Premium : activez votre licence dans « Boutique et licence ».";

    private readonly PulsarContext _ctx;
    private readonly NetworkMonitorService _net;
    private readonly System.Windows.Threading.Dispatcher _ui;
    private readonly List<double?> _pingSeries = new(), _downSeries = new();
    private IReadOnlyList<DnsResult> _dns = Array.Empty<DnsResult>();
    private string _internetPing = Na, _gatewayPing = Na, _jitter = Na, _loss = Na, _down = Na, _up = Na;
    private string _connection = Loc.T("Détection de la carte réseau…"), _adapterDetail = "", _wifi = "", _quality = Loc.T("Mesure en cours…"), _qualityColor = "#9AA7B5";
    private string _message = "", _diagnosisTime = "", _busyText = "";
    private bool _busy;
    private IReadOnlyList<double?> _pingValues = Array.Empty<double?>(), _downValues = Array.Empty<double?>();
    private bool _wifiVisible;
    private BloatResult? _bloat;
    private NetworkInputs? _lastInputs;
    private string _bloatText = "", _bloatColor = "#9AA7B5";

    private static string Na => SensorValue.UnavailableText;

    public NetworkViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _net = ctx.Network;
        _ui = System.Windows.Application.Current.Dispatcher;
        _net.Updated += () => { if (IsActive) _ui.BeginInvoke(new Action(Refresh)); };
        DiagnoseCommand = new RelayCommand(_ => _ = DiagnoseAsync(), _ => !_busy);
        RefreshAppsCommand = new RelayCommand(_ => _ = LoadConnectionsAsync());
        GamingProfileCommand = new RelayCommand(_ => _ = ApplyGamingProfileAsync(), _ => !_busy);
        BalancedProfileCommand = new RelayCommand(_ => _ = RestoreBalancedAsync(), _ => !_busy);
        BloatCommand = new RelayCommand(_ => _ = RunBloatAsync(), _ => !_busy);
        ApplyTweaksCommand = new RelayCommand(_ => _ = ApplyTweaksAsync(), _ => !_busy && TweakItems.Any(i => i.IsSelected && i.CanSelect));
        ReloadTweaksCommand = new RelayCommand(_ => _ = LoadTweaksAsync(), _ => !_busy);
        UpgradeCommand = new RelayCommand(_ => _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            OnPropertyChanged(nameof(IsDemo));
            if (_tweaksLoaded && !_busy) _ = LoadTweaksAsync();
        }));
    }

    public ICommand DiagnoseCommand { get; }
    public ICommand RefreshAppsCommand { get; }
    public ICommand GamingProfileCommand { get; }
    public ICommand BalancedProfileCommand { get; }
    public ICommand BloatCommand { get; }
    public ICommand ApplyTweaksCommand { get; }
    public ICommand ReloadTweaksCommand { get; }
    public ICommand UpgradeCommand { get; }
    public bool IsDemo => !_ctx.License.IsPremium;

    /// <summary>Réglages de connexion à cocher (Premium) : carte réseau, pile TCP et Windows. Le DNS reste dans Gaming Network, après le diagnostic.</summary>
    public ObservableCollection<OptimizationItemViewModel> TweakItems { get; } = new();
    private static readonly string[] TweakIds =
    {
        "network.throttling", "network.nagle", "network.delivery-optimization", "network.wifi-power", "network.ethernet-eee",
        "network.lso", "network.interrupt-moderation", "network.flow-control",
    };
    private bool _tweaksLoaded;
    private string _tweakMessage = "";
    public string TweakMessage { get => _tweakMessage; private set => Set(ref _tweakMessage, value); }
    public string TweakSelectionText => Loc.F("{0} réglage(s) sélectionné(s)", TweakItems.Count(i => i.IsSelected && i.CanSelect));

    public ObservableCollection<NetworkFindingViewModel> Findings { get; } = new();
    public ObservableCollection<DnsRowViewModel> DnsRows { get; } = new();
    public ObservableCollection<ConnectionRowViewModel> Connections { get; } = new();

    public string InternetPing { get => _internetPing; private set => Set(ref _internetPing, value); }
    public string GatewayPing { get => _gatewayPing; private set => Set(ref _gatewayPing, value); }
    public string Jitter { get => _jitter; private set => Set(ref _jitter, value); }
    public string Loss { get => _loss; private set => Set(ref _loss, value); }
    public string Down { get => _down; private set => Set(ref _down, value); }
    public string Up { get => _up; private set => Set(ref _up, value); }
    public string Connection { get => _connection; private set => Set(ref _connection, value); }
    public string AdapterDetail { get => _adapterDetail; private set => Set(ref _adapterDetail, value); }
    public string WifiText { get => _wifi; private set => Set(ref _wifi, value); }
    public Visibility WifiVisibility => _wifiVisible ? Visibility.Visible : Visibility.Collapsed;
    public string Quality { get => _quality; private set => Set(ref _quality, value); }
    public string QualityColor { get => _qualityColor; private set => Set(ref _qualityColor, value); }
    public IReadOnlyList<double?> PingSeries { get => _pingValues; private set => Set(ref _pingValues, value); }
    public IReadOnlyList<double?> DownSeries { get => _downValues; private set => Set(ref _downValues, value); }
    public string BloatText { get => _bloatText; private set { if (Set(ref _bloatText, value)) OnPropertyChanged(nameof(BloatVisibility)); } }
    public string BloatColor { get => _bloatColor; private set => Set(ref _bloatColor, value); }
    public Visibility BloatVisibility => string.IsNullOrEmpty(_bloatText) ? Visibility.Collapsed : Visibility.Visible;
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string DiagnosisTime { get => _diagnosisTime; private set => Set(ref _diagnosisTime, value); }
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    public bool Busy
    {
        get => _busy;
        private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(BusyVisibility)); CommandManager.InvalidateRequerySuggested(); } }
    }
    public Visibility BusyVisibility => Busy ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DnsVisibility => DnsRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ConnectionsVisibility => Connections.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string TargetNote => Loc.F("Référence « Internet » : {0} (Cloudflare), un serveur public stable. Ce n'est pas le serveur de votre jeu.", NetworkMonitorService.InternetTarget.ToString());

    protected override void OnActiveChanged()
    {
        if (IsActive) { _net.Start(); _ = LoadConnectionsAsync(); if (!_tweaksLoaded && !_busy) _ = LoadTweaksAsync(); }
        else _net.Stop();
    }

    private static string Ms(double? v, string format = "0") => v is { } x ? x.ToString(format, Loc.Culture) + " ms" : Na;
    private static string Mbps(double v) => v.ToString(v < 10 ? "0.0" : "0", Loc.Culture) + " Mbit/s";

    private void Refresh()
    {
        var net = _net.Internet.Stats();
        var gw = _net.Gateway.Stats();
        InternetPing = Ms(net.LastMs);
        GatewayPing = gw.HasData ? Ms(gw.LastMs) : Na;
        Jitter = Ms(net.JitterMs, "0.#");
        Loss = net.HasData ? net.LossPercent.ToString("0.#", Loc.Culture) + " %" : Na;
        Down = _net.Throughput is { } t ? Mbps(t.DownMbps) : Na;
        Up = _net.Throughput is { } t2 ? Mbps(t2.UpMbps) : Na;

        _pingSeries.Clear(); _pingSeries.AddRange(_net.Internet.Samples());
        PingSeries = _pingSeries.ToList();
        _downSeries.Add(_net.Throughput?.DownMbps);
        if (_downSeries.Count > 60) _downSeries.RemoveAt(0);
        DownSeries = _downSeries.ToList();

        (Quality, QualityColor) = NetworkQualityRules.Classify(net) switch
        {
            NetworkQuality.Excellent => (Loc.T("Excellente"), "#3DDC97"),
            NetworkQuality.Good => (Loc.T("Bonne"), "#3DDC97"),
            NetworkQuality.Fair => (Loc.T("Moyenne"), "#FFB454"),
            NetworkQuality.Poor => (Loc.T("Mauvaise"), "#FF6B6B"),
            _ => (Loc.T("Mesure en cours…"), "#9AA7B5"),
        };

        if (_net.Adapter is { } a)
        {
            var kind = a.Kind switch { AdapterKind.Ethernet => "Ethernet", AdapterKind.WiFi => "Wi-Fi", _ => Loc.T("Autre") };
            var speed = a.SpeedBitsPerSecond > 0 ? " · " + Mbps(a.SpeedBitsPerSecond / 1_000_000.0) : "";
            Connection = $"{kind}{speed}";
            AdapterDetail = $"{a.Description}\n" +
                            $"IPv4 : {a.IPv4 ?? Na} · {Loc.T("Passerelle")} : {a.Gateway ?? Na}\n" +
                            $"DNS : {(a.DnsServers.Count == 0 ? Na : string.Join(", ", a.DnsServers))}";
        }
        else { Connection = Loc.T("Aucune connexion active détectée"); AdapterDetail = ""; }

        _wifiVisible = _net.Adapter?.Kind == AdapterKind.WiFi && _net.Wifi is not null;
        OnPropertyChanged(nameof(WifiVisibility));
        if (_net.Wifi is { } w)
            WifiText = $"{w.Ssid ?? Na} · {Loc.T("Signal")} : {(w.SignalPercent is { } s ? s + " %" : Na)} · {Loc.T("Canal")} : {(w.Channel?.ToString() ?? Na)} · {w.RadioType ?? Na}\n" +
                       $"{Loc.T("Débit négocié")} : ↓ {(w.ReceiveMbps is { } r ? Mbps(r) : Na)} · ↑ {(w.TransmitMbps is { } x ? Mbps(x) : Na)}";
    }

    private async Task RunBloatAsync()
    {
        Busy = true;
        try
        {
            _net.Start();
            BusyText = Loc.T("Ping sous charge : mesure au repos…");
            var result = await BufferbloatTest.RunAsync(t => _ui.BeginInvoke(new Action(() => BusyText = t)), default);
            if (result is null)
            {
                BloatText = Loc.T("Le test n'a pas pu s'achever : trop peu de réponses de ping. Vérifiez la connexion et réessayez.");
                BloatColor = "#FFB454";
                return;
            }
            _bloat = result;
            BloatText = BufferbloatRules.Describe(result);
            BloatColor = result.Grade switch { BloatGrade.None => "#3DDC97", BloatGrade.Mild => "#00E5FF", BloatGrade.Moderate => "#FFB454", _ => "#FF6B6B" };
            if (_lastInputs is { } last)   // met à jour le diagnostic déjà affiché
            {
                Findings.Clear();
                foreach (var f in NetworkDiagnosis.Analyze(last with { Bloat = result })) Findings.Add(new NetworkFindingViewModel(f));
            }
        }
        catch (Exception ex)
        {
            App.Log("Ping sous charge : " + ex);
            BloatText = Loc.T("Le test a échoué : ") + ex.Message;
            BloatColor = "#FF6B6B";
        }
        finally { Busy = false; BusyText = ""; }
    }

    private async Task LoadConnectionsAsync()
    {
        try
        {
            var list = await Task.Run(NetworkSystem.ReadConnectionsByProcess);
            Connections.Clear();
            foreach (var c in list.Take(8)) Connections.Add(new ConnectionRowViewModel(c));
            OnPropertyChanged(nameof(ConnectionsVisibility));
        }
        catch (Exception ex) { App.Log("Connexions : " + ex.Message); }
    }

    private async Task DiagnoseAsync()
    {
        Busy = true;
        try
        {
            _net.Start();
            BusyText = Loc.T("Mesure des pings…");
            for (var i = 0; i < 10 && _net.Internet.Stats().Sent < 8; i++) await Task.Delay(1000);   // quelques secondes de pings réels d'abord

            BusyText = Loc.T("Mesure des serveurs DNS…");
            var adapter = _net.Adapter;
            var servers = new List<(string Name, IPAddress Ip, bool Current)>();
            foreach (var d in adapter?.DnsServers ?? Array.Empty<string>())
                if (IPAddress.TryParse(d, out var ip)) servers.Add((Loc.T("DNS actuel") + " (" + d + ")", ip, true));
            foreach (var (name, primary, _) in PublicDns)
                if (!servers.Any(s => s.Ip.ToString() == primary)) servers.Add((name, IPAddress.Parse(primary), false));
            var results = await Task.WhenAll(servers.Select(s =>
                DnsProbe.MeasureServerAsync(s.Name, s.Ip, s.Current, ProbeHosts, 2, TimeSpan.FromMilliseconds(1000))));
            // Plusieurs DNS actuels (ex. principal + secondaire) : on retient le plus rapide comme « actuel » pour la comparaison.
            var current = results.Where(r => r.IsCurrent).OrderBy(r => r.MedianMs ?? double.MaxValue).FirstOrDefault();
            _dns = results.Where(r => !r.IsCurrent || r == current).ToList();

            BusyText = Loc.T("Lecture des réglages Windows…");
            var (tcp, eee) = await Task.Run(() => (NetworkSystem.ReadTcpAutoTuning(),
                adapter is { Kind: AdapterKind.Ethernet } ? NetworkSystem.ReadEthernetEee(adapter.Name) : null));

            var transferApps = await Task.Run(() => BackgroundTransferService.FindRunning().Select(t => t.Label).ToList());
            var inputs = new NetworkInputs(adapter?.Kind ?? AdapterKind.Other, _net.Gateway.Stats(), _net.Internet.Stats(),
                _net.Wifi?.SignalPercent, _dns, tcp, eee, _net.Throughput, adapter?.SpeedBitsPerSecond ?? 0,
                _bloat, transferApps, _net.Wifi?.Channel);
            _lastInputs = inputs;
            var findings = NetworkDiagnosis.Analyze(inputs);

            Findings.Clear();
            foreach (var f in findings) Findings.Add(new NetworkFindingViewModel(f));
            var best = _dns.Where(d => !d.IsCurrent && d.MedianMs.HasValue).OrderBy(d => d.MedianMs).FirstOrDefault();
            DnsRows.Clear();
            foreach (var d in _dns.OrderBy(d => d.MedianMs ?? double.MaxValue)) DnsRows.Add(new DnsRowViewModel(d, d == best));
            OnPropertyChanged(nameof(DnsVisibility));
            PrepareDnsTarget(adapter, best, current);
            DiagnosisTime = Loc.T("Dernier diagnostic") + " : " + DateTime.Now.ToString("t", Loc.Culture);
            await LoadConnectionsAsync();
            Message = "";
        }
        catch (Exception ex)
        {
            App.Log("Diagnostic réseau : " + ex);
            Message = Loc.T("Le diagnostic a échoué : ") + ex.Message;
        }
        finally { Busy = false; BusyText = ""; }
    }

    /// <summary>Un DNS n'est proposé au profil Gaming Network que si son gain est réel (mêmes seuils que le diagnostic).</summary>
    private void PrepareDnsTarget(AdapterInfo? adapter, DnsResult? best, DnsResult? current)
    {
        _ctx.NetworkPlan.Dns = null;
        if (adapter is null || best?.MedianMs is not { } bm) return;
        var worthIt = current?.MedianMs is { } cm
            ? cm - bm >= NetworkDiagnosis.DnsGainMs && bm <= cm * NetworkDiagnosis.DnsGainRatio
            : current is { Answered: 0 };
        if (!worthIt) return;
        var entry = PublicDns.FirstOrDefault(p => p.Primary == best.Address);
        if (entry.Primary is null) return;
        _ctx.NetworkPlan.Dns = new NetworkPlan.DnsTarget(adapter.Id, adapter.Name, entry.Name, new[] { entry.Primary, entry.Secondary });
    }

    private async Task ApplyGamingProfileAsync()
    {
        if (!_ctx.License.IsPremium) { Message = Loc.T(PremiumOnly); _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle); return; }
        Busy = true;
        BusyText = Loc.T("Analyse des réglages réseau…");
        try
        {
            var results = await Task.Run(() => _ctx.Engine.AnalyzeAsync());
            var todo = results.Where(r => r.Optimization.Id.StartsWith("network.", StringComparison.Ordinal)
                                          && r.Result.IsRecommended && !r.Result.AlreadyApplied).Select(r => r.Optimization).ToList();
            var pausable = await Task.Run(BackgroundTransferService.FindRunning);
            if (todo.Count == 0 && pausable.Count == 0)
            {
                Message = Loc.T("Rien à modifier : votre réseau est déjà réglé, et aucune synchronisation ne tourne. Lancez d'abord le diagnostic pour comparer les serveurs DNS.");
                return;
            }
            var lines = todo.Select(o => $"• {o.Title}\n  {o.Consequences}").ToList();
            if (pausable.Count > 0)
                lines.Add("• " + Loc.F("Mise en pause : {0}", string.Join(", ", pausable.Select(t => t.Label))) + "\n  " +
                          Loc.T("Ces applications sont gelées (rien n'est fermé ni perdu) et reprennent avec « Balanced Network » ou à la fermeture de PULSAR."));
            var text = string.Join("\n\n", lines) +
                       "\n\nChaque état d'origine est sauvegardé avant modification ; vous pouvez tout annuler avec « Balanced Network » ou dans Security & Recovery.";
            if (!_ctx.Confirm("Gaming Network : appliquer ces réglages ?", text)) { Message = Loc.T("Aucune modification effectuée."); return; }

            BusyText = Loc.T("Application des réglages…");
            var report = todo.Count > 0 ? await Task.Run(() => _ctx.Engine.ApplyAsync(todo, UserConfirmation.For(todo))) : null;
            var paused = pausable.Count > 0 ? await Task.Run(() => BackgroundTransferService.Pause(pausable)) : 0;
            Message = Loc.F("Gaming Network : {0} réglage(s) appliqué(s) et vérifié(s), {1} problème(s), {2} processus mis en pause. Pour annuler : « Balanced Network ».",
                report?.AppliedCount ?? 0, report?.ProblemCount ?? 0, paused);
        }
        catch (Exception ex)
        {
            App.Log("Gaming Network : " + ex);
            Message = Loc.T("Gaming Network a échoué : ") + ex.Message;
        }
        finally { Busy = false; BusyText = ""; }
    }

    private async Task LoadTweaksAsync()
    {
        _tweaksLoaded = true;
        TweakMessage = Loc.T("Analyse des réglages de connexion…");
        try
        {
            var premium = _ctx.License.IsPremium;
            var results = await Task.Run(() => _ctx.Engine.AnalyzeAsync());
            foreach (var old in TweakItems) old.PropertyChanged -= OnTweakChanged;
            TweakItems.Clear();
            foreach (var id in TweakIds)
            {
                var r = results.FirstOrDefault(x => x.Optimization.Id == id);
                if (r.Optimization is null) continue;
                var item = new OptimizationItemViewModel(r.Optimization, r.Result, null, locked: !premium);
                item.IsSelected = item.CanSelect && item.IsRecommended;
                item.PropertyChanged += OnTweakChanged;
                TweakItems.Add(item);
            }
            var todo = TweakItems.Count(i => i.IsRecommended);
            TweakMessage = premium ? Loc.F("{0} réglage(s) recommandé(s) sur ce PC.", todo)
                                   : Loc.F("Version démo : {0} réglage(s) recommandé(s) sur ce PC. Les appliquer demande PULSAR Premium.", todo);
        }
        catch (Exception ex)
        {
            App.Log("Réglages de connexion (analyse) : " + ex);
            TweakMessage = Loc.T("L'analyse des réglages de connexion a échoué : ") + ex.Message;
        }
        OnPropertyChanged(nameof(TweakSelectionText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnTweakChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OptimizationItemViewModel.IsSelected)) return;
        OnPropertyChanged(nameof(TweakSelectionText));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ApplyTweaksAsync()
    {
        if (!_ctx.License.IsPremium) { TweakMessage = Loc.T(PremiumOnly); _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle); return; }
        var chosen = TweakItems.Where(i => i.IsSelected && i.CanSelect).Select(i => i.Optimization).ToList();
        if (chosen.Count == 0) return;
        var text = string.Join("\n\n", chosen.Select(o => $"• {o.Title}\n  {o.Consequences}")) +
                   "\n\nChaque état d'origine est sauvegardé avant modification ; vous pouvez tout annuler avec « Balanced Network » ou dans Security & Recovery.";
        if (!_ctx.Confirm("Réglages de connexion : appliquer ces réglages ?", text)) { TweakMessage = Loc.T("Aucune modification effectuée."); return; }
        Busy = true;
        BusyText = Loc.T("Application des réglages…");
        try
        {
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(chosen, UserConfirmation.For(chosen)));
            TweakMessage = Loc.F("Réglages de connexion : {0} appliqué(s) et vérifié(s), {1} problème(s). Pour annuler : « Balanced Network ».", report.AppliedCount, report.ProblemCount);
        }
        catch (Exception ex)
        {
            App.Log("Réglages de connexion : " + ex);
            TweakMessage = Loc.T("L'application des réglages a échoué : ") + ex.Message;
        }
        finally { Busy = false; BusyText = ""; }
        var keep = TweakMessage;
        await LoadTweaksAsync();
        TweakMessage = keep;
    }

    /// <summary>« Balanced Network » : restaure les réglages d'origine sauvegardés par Gaming Network (même après un redémarrage de PULSAR).</summary>
    private async Task RestoreBalancedAsync()
    {
        Busy = true;
        BusyText = Loc.T("Restauration des réglages réseau…");
        try
        {
            var resumed = await Task.Run(BackgroundTransferService.ResumeAll);
            var all = await _ctx.Journal.ReadAllAsync();
            var entries = all.Where(e => e.OptimizationId.StartsWith("network.", StringComparison.Ordinal) && _ctx.Engine.IsRestorable(e, all))
                .OrderByDescending(e => e.Timestamp).ToList();
            if (entries.Count == 0)
            {
                Message = resumed > 0 ? Loc.F("{0} processus repris. Aucun autre réglage réseau de PULSAR à restaurer.", resumed)
                                      : Loc.T("Aucun réglage réseau de PULSAR à restaurer : votre réseau est déjà à l'état d'origine.");
                return;
            }
            var done = 0;
            foreach (var e in entries)
            {
                try { await _ctx.Engine.RestoreAsync(e); done++; }
                catch (Exception ex) { App.Log("Restauration réseau : " + ex.Message); }
            }
            Message = done == entries.Count
                ? Loc.F("Balanced Network : {0} réglage(s) restauré(s) à leur état d'origine.", done)
                : Loc.F("Balanced Network : {0} réglage(s) restauré(s) sur {1}. Détails dans Security & Recovery.", done, entries.Count);
        }
        catch (Exception ex)
        {
            App.Log("Balanced Network : " + ex);
            Message = Loc.T("La restauration a échoué : ") + ex.Message;
        }
        finally { Busy = false; BusyText = ""; }
    }
}
