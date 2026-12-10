using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Localization;

namespace Pulsar.App.ViewModels;

public sealed class LabTileViewModel
{
    public LabTileViewModel(string title, string glyph, string description, Action open) { Title = title; Glyph = glyph; Description = description; OpenCommand = new RelayCommand(_ => open()); }
    public string Title { get; }
    public string Glyph { get; }
    public string Description { get; }
    public ICommand OpenCommand { get; }
}

/// <summary>Laboratoire : modules optionnels en tuiles. Certaines tuiles ouvrent l'outil correspondant ailleurs dans PULSAR, d'autres un module intégré.</summary>
public sealed class LabViewModel : PageViewModel
{
    private object? _current;
    private string _currentTitle = "";

    public LabViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        var crosshair = new CrosshairViewModel(new CrosshairService());
        var color = new ColorFilterViewModel(new ColorFilterService());
        var uninstaller = new UninstallerViewModel();
        void Go(string page) => ctx.NavigateTo?.Invoke(page);
        void Open(string name, object module) { CurrentTitle = name; Current = module; }
        Tiles = new[]
        {
            new LabTileViewModel("Diagnostic PC", "", "Analyse de votre machine, score de santé et rapport.", () => Go("Dashboard")),
            new LabTileViewModel("Filtre de couleur", "", "Couleurs vives, contraste, niveaux de gris, lumière chaude.", () => Open("Filtre de couleur", color)),
            new LabTileViewModel("Désinstallateur profond", "", "Désinstalle un programme puis retrouve les dossiers qu'il a laissés.", () => Open("Désinstallateur profond", uninstaller)),
            new LabTileViewModel("Test de latence", "", "Ping, gigue et pertes vers des serveurs de référence.", () => Go("Network")),
            new LabTileViewModel("Speed test", "", "Débit de votre connexion et bufferbloat.", () => Go("Network")),
            new LabTileViewModel("Crosshair", "", "Un viseur au centre de l'écran, personnalisable.", () => Open("Crosshair", crosshair)),
            new LabTileViewModel("Optimisation du son", "", "Volumes, micro et niveaux de vos périphériques audio.", () => Go("Périphériques")),
            new LabTileViewModel("Compteur FPS", "", "FPS, frametime et 1 % low dans vos jeux, avec l'overlay.", () => Go("Gaming")),
            new LabTileViewModel("Mise à jour pilote", "", "État de vos pilotes (information uniquement).", () => Go("Advanced Tools")),
        };
        BackCommand = new RelayCommand(_ => { Current = null; CurrentTitle = ""; });
    }

    public IReadOnlyList<LabTileViewModel> Tiles { get; }
    public ICommand BackCommand { get; }
    public object? Current { get => _current; private set { if (Set(ref _current, value)) { OnPropertyChanged(nameof(InModule)); OnPropertyChanged(nameof(ShowTiles)); } } }
    public string CurrentTitle { get => _currentTitle; private set => Set(ref _currentTitle, value); }
    public bool InModule => _current is not null;
    public bool ShowTiles => _current is null;
}

public sealed class CrosshairViewModel : ViewModelBase
{
    private readonly CrosshairService _svc;
    private bool _loading = true;
    private bool _enabled;
    private double _size, _thickness, _gap, _opacity;

    public CrosshairViewModel(CrosshairService svc)
    {
        _svc = svc;
        var s = svc.Settings;
        _enabled = s.Enabled; _size = s.Size; _thickness = s.Thickness; _gap = s.Gap; _opacity = s.Opacity;
        StyleChoice = new ChoiceGroup(new (string, object)[] { ("Croix", "cross"), ("Croix + point", "crossdot"), ("Point", "dot"), ("Cercle", "circle") }, s.Style);
        ColorChoice = new ChoiceGroup(new (string, object)[] { ("Vert", "#00FF88"), ("Rouge", "#FF3B3B"), ("Cyan", "#00E5FF"), ("Jaune", "#FFE14D"), ("Rose", "#FF4DDB"), ("Blanc", "#FFFFFF") }, s.Color);
        StyleChoice.Changed += _ => Push();
        ColorChoice.Changed += _ => Push();
        _loading = false;
        if (_enabled) Push();   // viseur déjà activé au dernier lancement
    }

    public ChoiceGroup StyleChoice { get; }
    public ChoiceGroup ColorChoice { get; }
    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) Push(); } }
    public double Size { get => _size; set { if (Set(ref _size, value)) Push(); } }
    public double Thickness { get => _thickness; set { if (Set(ref _thickness, value)) Push(); } }
    public double Gap { get => _gap; set { if (Set(ref _gap, value)) Push(); } }
    public double Opacity { get => _opacity; set { if (Set(ref _opacity, value)) Push(); } }
    public string Note => Loc.T("Le viseur est une simple fenêtre transparente posée par PULSAR : il ne touche pas au jeu. Il s'affiche en fenêtré ou plein écran fenêtré (pas en plein écran exclusif). Certains jeux en ligne interdisent les viseurs externes : vérifiez leur règlement.");

    private void Push()
    {
        if (_loading) return;
        _svc.Apply(new CrosshairSettings((string)(StyleChoice.SelectedValue ?? "cross"), (string)(ColorChoice.SelectedValue ?? "#00FF88"), _size, _thickness, _gap, _opacity, _enabled));
    }
}

public sealed class ColorFilterViewModel : ViewModelBase
{
    private readonly ColorFilterService _svc;
    private string _message = "";

    public ColorFilterViewModel(ColorFilterService svc)
    {
        _svc = svc;
        Preset = new ChoiceGroup(new (string, object)[]
        {
            ("Normal", "normal"), ("Couleurs vives", "vivid"), ("Contraste renforcé", "contrast"),
            ("Niveaux de gris", "gray"), ("Lumière chaude (nuit)", "warm"), ("Inversé", "invert"),
        }, "normal");
        Preset.Changed += v => Apply((string)v);
        // Le filtre est celui de Windows : on le retire proprement à la fermeture de PULSAR.
        Application.Current.Exit += (_, _) => _svc.Reset();
    }

    public ChoiceGroup Preset { get; }
    public string Message { get => _message; private set => Set(ref _message, value); }

    private void Apply(string preset)
    {
        if (preset == "normal") { _svc.Reset(); Message = Loc.T("Filtre retiré : couleurs normales."); return; }
        var matrix = preset switch
        {
            "vivid" => ColorFilterService.Saturation(1.6f),
            "contrast" => ColorFilterService.Contrast(1.3f),
            "gray" => ColorFilterService.Saturation(0f),
            "warm" => ColorFilterService.Tint(1f, 0.86f, 0.62f),
            "invert" => ColorFilterService.Invert(),
            _ => ColorFilterService.Identity,
        };
        Message = _svc.Apply(matrix) ? Loc.T("Filtre appliqué. Il s'arrête tout seul quand vous fermez PULSAR ; « Normal » le retire tout de suite.") : _svc.Error ?? "";
    }
}

public sealed class ProgramItemViewModel
{
    public ProgramItemViewModel(InstalledProgram p) { Program = p; }
    public InstalledProgram Program { get; }
    public string Name => Program.Name;
    public string Details => string.Join(" · ", new[] { Program.Publisher, Program.Version, Program.SizeKb > 0 ? FormatSize(Program.SizeKb * 1024L) : "" }.Where(s => s.Length > 0));
    public static string FormatSize(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} Go" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} Mo" : $"{bytes / 1024.0:0} Ko";
}

public sealed class LeftoverItemViewModel
{
    public LeftoverItemViewModel(LeftoverFolder f, Action<LeftoverItemViewModel> recycle)
    {
        Folder = f;
        SizeText = ProgramItemViewModel.FormatSize(f.SizeBytes);
        OpenCommand = new RelayCommand(_ => { try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + f.Path + "\"") { UseShellExecute = true }); } catch (Exception ex) { App.Log("Explorateur : " + ex.Message); } });
        RecycleCommand = new RelayCommand(_ => recycle(this));
    }
    public LeftoverFolder Folder { get; }
    public string Path => Folder.Path;
    public string SizeText { get; }
    public ICommand OpenCommand { get; }
    public ICommand RecycleCommand { get; }
}

public sealed class UninstallerViewModel : ViewModelBase
{
    private IReadOnlyList<InstalledProgram> _all = Array.Empty<InstalledProgram>();
    private string _search = "";
    private ProgramItemViewModel? _selected;
    private string _message = "Chargement des programmes installés…";
    private InstalledProgram? _lastUninstalled;

    public UninstallerViewModel()
    {
        RefreshCommand = new RelayCommand(_ => Load());
        UninstallCommand = new RelayCommand(_ => Uninstall(), _ => _selected is not null);
        LeftoversCommand = new RelayCommand(_ => _ = ScanLeftoversAsync(), _ => _selected is not null || _lastUninstalled is not null);
        Load();
    }

    public ObservableCollection<ProgramItemViewModel> Programs { get; } = new();
    public ObservableCollection<LeftoverItemViewModel> Leftovers { get; } = new();
    public ICommand RefreshCommand { get; }
    public ICommand UninstallCommand { get; }
    public ICommand LeftoversCommand { get; }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string Search { get => _search; set { if (Set(ref _search, value)) ApplyFilter(); } }
    public ProgramItemViewModel? Selected { get => _selected; set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(SelectedText)); CommandManager.InvalidateRequerySuggested(); } } }
    public ICommand SelectCommand => new RelayCommand(p => Selected = p as ProgramItemViewModel);
    public string SelectedText => _selected is null ? Loc.T("Aucun programme sélectionné") : Loc.F("Sélectionné : {0}", _selected.Name);

    private void Load()
    {
        try { _all = InstalledProgramsService.List(); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { App.Log("Programmes : " + ex.Message); _all = Array.Empty<InstalledProgram>(); }
        ApplyFilter();
        Message = Loc.F("{0} programme(s) installé(s). Choisissez-en un pour le désinstaller.", _all.Count);
    }

    private void ApplyFilter()
    {
        Programs.Clear();
        foreach (var p in _all.Where(p => _search.Length == 0 || p.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase) || p.Publisher.Contains(_search, StringComparison.CurrentCultureIgnoreCase)))
            Programs.Add(new ProgramItemViewModel(p));
    }

    private void Uninstall()
    {
        if (_selected is not { } s) return;
        var ask = MessageBox.Show(Loc.F("Lancer le désinstalleur officiel de « {0} » ?\n\nPULSAR ne supprime rien lui-même à cette étape. Après la désinstallation, vous pourrez chercher les dossiers restants.", s.Name),
            "PULSAR", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ask != MessageBoxResult.OK) return;
        if (InstalledProgramsService.Uninstall(s.Program)) { _lastUninstalled = s.Program; Message = Loc.F("Désinstalleur de « {0} » lancé. Quand il a terminé, cliquez sur « Chercher les restes ».", s.Name); }
        else Message = Loc.T("Impossible de lancer le désinstalleur de ce programme.");
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ScanLeftoversAsync()
    {
        var target = _selected?.Program ?? _lastUninstalled;
        if (target is null) return;
        Message = Loc.F("Recherche des restes de « {0} »…", target.Name);
        Leftovers.Clear();
        var found = await Task.Run(() => InstalledProgramsService.FindLeftovers(target));
        foreach (var f in found) Leftovers.Add(new LeftoverItemViewModel(f, Recycle));
        Message = found.Count == 0 ? Loc.F("Aucun dossier restant trouvé pour « {0} ».", target.Name)
            : Loc.F("{0} dossier(s) possiblement laissé(s) par « {1} ». Vérifiez chacun : « Corbeille » est récupérable.", found.Count, target.Name);
    }

    private void Recycle(LeftoverItemViewModel item)
    {
        var ask = MessageBox.Show(Loc.F("Envoyer ce dossier à la Corbeille ?\n\n{0}\n({1})\n\nVous pourrez le restaurer depuis la Corbeille.", item.Path, item.SizeText),
            "PULSAR", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.OK) return;
        if (InstalledProgramsService.SendToRecycleBin(item.Path)) { Leftovers.Remove(item); Message = Loc.T("Dossier envoyé à la Corbeille."); }
        else Message = Loc.T("Ce dossier n'a pas pu être supprimé (protégé ou utilisé).");
    }
}
