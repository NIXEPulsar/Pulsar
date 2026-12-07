using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;

namespace Pulsar.App.ViewModels;

public sealed class ToolRowViewModel
{
    public ToolRowViewModel(string title, string detail, string right = "", string? actionLabel = null, ICommand? command = null)
    {
        Title = title; Detail = detail; Right = right; ActionLabel = actionLabel ?? ""; Command = command;
    }
    public string Title { get; }
    public string Detail { get; }
    public string Right { get; }
    public string ActionLabel { get; }
    public ICommand? Command { get; }
    public bool HasAction => Command is not null;
}

public sealed record ToolLink(string Label, ICommand Command);

public abstract class ToolSectionViewModel : ViewModelBase
{
    private string _message = "";
    private bool _isLoading;

    protected ToolSectionViewModel(string title, string intro)
    {
        Title = title; Intro = intro;
        RefreshCommand = new RelayCommand(_ => _ = LoadAsync());
    }

    public string Title { get; }
    public string Intro { get; }
    public ObservableCollection<ToolRowViewModel> Rows { get; } = new();
    public IReadOnlyList<ToolLink> Links { get; protected init; } = Array.Empty<ToolLink>();
    public ICommand RefreshCommand { get; }
    public string Message { get => _message; protected set => Set(ref _message, value); }
    public bool IsLoading { get => _isLoading; protected set => Set(ref _isLoading, value); }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try { Fill(await Build()); }
        catch (Exception ex)
        {
            App.Log($"Section {Title} : {ex}");
            Message = "Impossible de charger cette section : " + ex.Message;
        }
        finally { IsLoading = false; }
    }

    protected abstract Task<IReadOnlyList<ToolRowViewModel>> Build();

    private void Fill(IReadOnlyList<ToolRowViewModel> rows)
    {
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
    }

    protected static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception ex) { App.Log("Ouverture du lien : " + ex.Message); }
    }
}

// ---------------- Processus ----------------
public sealed class ProcessesSection : ToolSectionViewModel
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm",
        "explorer", "fontdrvhost", "MsMpEng", "SecurityHealthService", "NisSrv", "MemCompression", "audiodg", "sihost",
        "ctfmon", "RuntimeBroker", "taskhostw", "WmiPrvSE", "spoolsv", "SearchIndexer", "Pulsar"
    };

    private readonly PulsarContext _ctx;

    public ProcessesSection(PulsarContext ctx) : base("Processus",
        "Les 60 processus qui utilisent le plus de mémoire. Les processus système et de sécurité sont protégés : PULSAR refuse de les terminer.")
        => _ctx = ctx;

    private sealed record Snap(int Pid, string Name, long Memory, TimeSpan? Cpu);

    private static Dictionary<int, Snap> Snapshot()
    {
        var map = new Dictionary<int, Snap>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                TimeSpan? cpu = null;
                try { cpu = p.TotalProcessorTime; } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                try { map[p.Id] = new Snap(p.Id, p.ProcessName, p.WorkingSet64, cpu); } catch (InvalidOperationException) { }
            }
        }
        return map;
    }

    protected override async Task<IReadOnlyList<ToolRowViewModel>> Build()
    {
        var first = await Task.Run(Snapshot);
        await Task.Delay(1000);
        var second = await Task.Run(Snapshot);

        return second.Values.OrderByDescending(s => s.Memory).Take(60).Select(s =>
        {
            string cpuText = "CPU n/d";
            if (s.Cpu is { } c2 && first.TryGetValue(s.Pid, out var f) && f.Cpu is { } c1)
                cpuText = $"CPU {Math.Max(0, (c2 - c1).TotalMilliseconds) / (1000.0 * Environment.ProcessorCount) * 100:0.0} %";
            var isProtected = Protected.Contains(s.Name);
            return new ToolRowViewModel($"{s.Name}  (PID {s.Pid})", $"RAM {ByteFormat.Format(s.Memory)} · {cpuText}",
                isProtected ? "Protégé" : "", isProtected ? null : "Terminer",
                isProtected ? null : new RelayCommand(_ => Kill(s)));
        }).ToList();
    }

    private void Kill(Snap s)
    {
        if (Protected.Contains(s.Name)) return;
        if (!_ctx.Confirm("Terminer le processus",
                $"Terminer « {s.Name} » (PID {s.Pid}) ?\nLes données non enregistrées de ce programme seront perdues.")) return;
        try
        {
            using var p = Process.GetProcessById(s.Pid);
            // Le PID a pu être réutilisé depuis l'affichage : on revérifie le nom et la session avant d'agir.
            if (!p.ProcessName.Equals(s.Name, StringComparison.OrdinalIgnoreCase) || p.SessionId != Process.GetCurrentProcess().SessionId)
            {
                Message = "Ce processus a changé : action annulée.";
                return;
            }
            p.Kill();
            Message = $"« {s.Name} » a été terminé.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Message = "Impossible de terminer ce processus : " + ex.Message;
        }
        _ = LoadAsync();
    }
}

// ---------------- Démarrage ----------------
public sealed class StartupSection : ToolSectionViewModel
{
    private readonly PulsarContext _ctx;

    public StartupSection(PulsarContext ctx) : base("Démarrage Windows",
        "Programmes lancés à l'ouverture de session. Désactiver n'en supprime aucun : vous pouvez le réactiver ici à tout moment. Les composants de sécurité Windows sont protégés.")
        => _ctx = ctx;

    protected override Task<IReadOnlyList<ToolRowViewModel>> Build() => Task.Run<IReadOnlyList<ToolRowViewModel>>(() =>
        StartupManager.List().Select(i =>
        {
            var source = i.Source switch
            {
                StartupSource.RegistryUser => "Registre (utilisateur)",
                StartupSource.RegistryMachine => "Registre (tous les utilisateurs)",
                _ => "Dossier Démarrage"
            };
            return new ToolRowViewModel(i.Name, $"{source} · {i.Command}", i.Enabled ? "Activé" : "Désactivé",
                i.IsProtected ? null : i.Enabled ? "Désactiver" : "Activer",
                i.IsProtected ? null : new RelayCommand(_ => Toggle(i)));
        }).ToList());

    private void Toggle(StartupItem item)
    {
        var enable = !item.Enabled;
        if (!_ctx.Confirm(enable ? "Activer au démarrage" : "Désactiver au démarrage",
                $"{(enable ? "Activer" : "Désactiver")} « {item.Name} » au démarrage de Windows ?")) return;
        try
        {
            StartupManager.SetEnabled(item, enable);
            App.Log($"Démarrage : {item.Name} {(enable ? "activé" : "désactivé")}");
            Message = $"« {item.Name} » est maintenant {(enable ? "activé" : "désactivé")} au démarrage.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Message = "Modification impossible : " + ex.Message;
        }
        _ = LoadAsync();
    }
}

// ---------------- Informations matérielles ----------------
public sealed class HardwareDetailsSection : ToolSectionViewModel
{
    private readonly PulsarContext _ctx;
    public HardwareDetailsSection(PulsarContext ctx) : base("Matériel détaillé",
        "Informations détectées sur ce PC. « Non disponible » signifie que Windows n'a pas fourni la donnée : rien n'est supposé.") => _ctx = ctx;

    protected override async Task<IReadOnlyList<ToolRowViewModel>> Build()
    {
        var p = await _ctx.DetectAsync(force: true);
        var na = SensorValue.UnavailableText;
        string V(object? o) => o?.ToString() ?? na;
        var rows = new List<ToolRowViewModel>
        {
            new("Processeur", $"{V(p.Cpu.Model)}\nFabricant : {V(p.Cpu.Manufacturer)} · Cœurs : {V(p.Cpu.Cores)} · Threads : {V(p.Cpu.Threads)} · Fréquence max. connue : {(p.Cpu.MaxFrequencyMhz is { } f ? f + " MHz" : na)}"),
            new("Mémoire", $"{ByteFormat.Format(p.Ram.TotalBytes)} · Fréquence : {(p.Ram.FrequencyMhz is { } r ? r + " MHz" : na)} · Barrettes : {V(p.Ram.ModuleCount)} · Canaux : {V(p.Ram.ChannelConfiguration)}"),
            new("Carte mère", $"{V(p.Motherboard.Manufacturer)} {V(p.Motherboard.Model)}\nBIOS : {V(p.Motherboard.BiosVersion)} ({(p.Motherboard.BiosDate is { } d ? d.ToString("d") : na)})"),
            new("Windows", $"{V(p.Os.Version)} · build {V(p.Os.Build)} · {p.Os.Architecture}"),
        };
        rows.AddRange(p.Gpus.Select(g => new ToolRowViewModel("Carte graphique",
            $"{V(g.Model)}\nFabricant : {V(g.Manufacturer)} · VRAM : {ByteFormat.Format(g.VramTotalBytes)} · Pilote : {V(g.DriverVersion)} ({(g.DriverDate is { } gd ? gd.ToString("d") : na)})")));
        rows.AddRange(p.Displays.Select(d => new ToolRowViewModel("Écran",
            $"{d.Name} · {d.Width}×{d.Height} · {(d.RefreshRateHz is { } hz ? hz + " Hz" : na)}")));
        return rows;
    }
}

// ---------------- Pilotes ----------------
public sealed class DriversSection : ToolSectionViewModel
{
    public DriversSection() : base("Pilotes",
        "Pilotes installés (affichage, réseau, audio, stockage, Bluetooth). PULSAR n'installe, ne télécharge ni ne met à jour aucun pilote : utilisez les sites officiels des fabricants.")
    {
        Links = new ToolLink[]
        {
            new("NVIDIA (site officiel)", new RelayCommand(_ => OpenUrl("https://www.nvidia.com/drivers"))),
            new("AMD (site officiel)", new RelayCommand(_ => OpenUrl("https://www.amd.com/en/support"))),
            new("Intel (site officiel)", new RelayCommand(_ => OpenUrl("https://www.intel.com/content/www/us/en/download-center/home.html"))),
        };
    }

    protected override Task<IReadOnlyList<ToolRowViewModel>> Build() => Task.Run<IReadOnlyList<ToolRowViewModel>>(() =>
    {
        var rows = new List<ToolRowViewModel>();
        const string wql = "SELECT DeviceName, Manufacturer, DriverVersion, DriverDate, DeviceClass FROM Win32_PnPSignedDriver " +
                           "WHERE DeviceClass='DISPLAY' OR DeviceClass='NET' OR DeviceClass='MEDIA' OR DeviceClass='HDC' OR DeviceClass='SCSIADAPTER' OR DeviceClass='BLUETOOTH'";
        using var searcher = new ManagementObjectSearcher(wql);
        foreach (var o in searcher.Get())
        {
            var name = o["DeviceName"]?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;
            string date = SensorValue.UnavailableText;
            try { if (o["DriverDate"]?.ToString() is { } raw) date = ManagementDateTimeConverter.ToDateTime(raw).ToString("d"); }
            catch (ArgumentOutOfRangeException) { }
            rows.Add(new ToolRowViewModel(name,
                $"{o["Manufacturer"] ?? SensorValue.UnavailableText} · version {o["DriverVersion"] ?? SensorValue.UnavailableText} · {date}",
                o["DeviceClass"]?.ToString() ?? ""));
        }
        return rows.OrderBy(r => r.Right).ThenBy(r => r.Title).ToList();
    });
}

// ---------------- Alimentation ----------------
public sealed class PowerSection : ToolSectionViewModel
{
    private readonly PulsarContext _ctx;
    public PowerSection(PulsarContext ctx) : base("Profils d'alimentation",
        "Plans d'alimentation Windows. Le changement est immédiat et réversible : réactivez simplement l'ancien plan.") => _ctx = ctx;

    protected override Task<IReadOnlyList<ToolRowViewModel>> Build() => Task.Run<IReadOnlyList<ToolRowViewModel>>(() =>
        PowerPlans.List().Select(p => new ToolRowViewModel(p.Name, p.Id.ToString(), p.IsActive ? "Actif" : "",
            p.IsActive ? null : "Activer", p.IsActive ? null : new RelayCommand(_ => Activate(p)))).ToList());

    private void Activate(PowerPlan plan)
    {
        var previous = PowerPlans.List().FirstOrDefault(p => p.IsActive)?.Name ?? "inconnu";
        if (!_ctx.Confirm("Changer de plan d'alimentation", $"Activer le plan « {plan.Name} » ?\nPlan actuel : {previous}.")) return;
        try
        {
            PowerPlans.SetActive(plan.Id);
            Message = $"Plan « {plan.Name} » activé. Plan précédent : {previous}.";
        }
        catch (InvalidOperationException ex) { Message = "Changement impossible : " + ex.Message; }
        _ = LoadAsync();
    }
}

// ---------------- Réseau ----------------
public sealed class NetworkSection : ToolSectionViewModel
{
    public NetworkSection() : base("Réseau", "Adaptateurs réseau et leur configuration (lecture seule).") { }

    protected override Task<IReadOnlyList<ToolRowViewModel>> Build() => Task.Run<IReadOnlyList<ToolRowViewModel>>(() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n =>
            {
                var props = n.GetIPProperties();
                string Join(IEnumerable<string> v) { var l = v.ToList(); return l.Count == 0 ? SensorValue.UnavailableText : string.Join(", ", l); }
                var ipv4 = props.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address.ToString());
                var gateways = props.GatewayAddresses.Select(g => g.Address.ToString());
                var dns = props.DnsAddresses.Select(d => d.ToString());
                var speed = n.Speed > 0 ? $"{n.Speed / 1_000_000} Mb/s" : SensorValue.UnavailableText;
                var mac = n.GetPhysicalAddress().ToString();
                return new ToolRowViewModel(n.Name,
                    $"{n.Description}\nType : {n.NetworkInterfaceType} · Débit : {speed} · MAC : {(mac.Length == 0 ? SensorValue.UnavailableText : mac)}\nIPv4 : {Join(ipv4)} · Passerelle : {Join(gateways)} · DNS : {Join(dns)}",
                    n.OperationalStatus.ToString());
            }).ToList());
}

// ---------------- Disques ----------------
public sealed class DisksSection : ToolSectionViewModel
{
    private readonly PulsarContext _ctx;
    public DisksSection(PulsarContext ctx) : base("Disques", "Disques physiques et volumes (lecture seule).") => _ctx = ctx;

    protected override async Task<IReadOnlyList<ToolRowViewModel>> Build()
    {
        var p = await _ctx.DetectAsync();
        var rows = new List<ToolRowViewModel>();
        rows.AddRange(p.Disks.Select(d => new ToolRowViewModel(d.Name,
            $"{(d.Kind switch { DiskKind.Ssd => "SSD", DiskKind.Hdd => "HDD", _ => "Type non détecté" })} · {ByteFormat.Format(d.TotalBytes)} · libre : {ByteFormat.Format(d.FreeBytes)} · {d.SmartStatus ?? "Santé : " + SensorValue.UnavailableText}",
            "Disque physique")));
        rows.AddRange(await Task.Run(() => DriveInfo.GetDrives().Where(d => d.IsReady).Select(d =>
            new ToolRowViewModel($"{d.Name} {d.VolumeLabel}".Trim(), $"{d.DriveFormat} · {d.DriveType} · {ByteFormat.Format(d.TotalSize)} · libre : {ByteFormat.Format(d.AvailableFreeSpace)}", "Volume")).ToList()));
        return rows;
    }
}

// ---------------- Page ----------------
public sealed class AdvancedToolsViewModel : PageViewModel
{
    private ToolSectionViewModel _current;

    public AdvancedToolsViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        Sections = new ToolSectionViewModel[]
        {
            new ProcessesSection(ctx), new StartupSection(ctx), new HardwareDetailsSection(ctx), new DriversSection(),
            new PowerSection(ctx), new NetworkSection(), new DisksSection(ctx)
        };
        _current = Sections[0];
        Picker = new ChoiceGroup(Sections.Select(s => (s.Title, (object)s)), _current);
        Picker.Changed += v => { Current = (ToolSectionViewModel)v; _ = Current.LoadAsync(); };
    }

    public IReadOnlyList<ToolSectionViewModel> Sections { get; }
    public ChoiceGroup Picker { get; }
    public ToolSectionViewModel Current { get => _current; private set => Set(ref _current, value); }

    protected override void OnActiveChanged()
    {
        if (IsActive) _ = Current.LoadAsync();
    }
}
