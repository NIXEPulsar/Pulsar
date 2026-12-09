using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Pulsar.App.Services;
using Pulsar.Core.Localization;
using Pulsar.Core.Optimization;
using Pulsar.Core.Peripherals;

namespace Pulsar.App.ViewModels;

public sealed class AudioRowViewModel : ViewModelBase, IDisposable
{
    private readonly AudioEndpoint _ep;
    private double _volume, _level;
    private bool _muted, _loading = true;

    public AudioRowViewModel(AudioEndpoint ep)
    {
        _ep = ep;
        _volume = ep.Volume ?? 0;
        _muted = ep.Muted;
        Name = ep.Name;
        DefaultText = ep.IsDefault ? Loc.T("Par défaut") : "";
        _loading = false;
    }

    public string Name { get; }
    public string DefaultText { get; }
    public double Volume
    {
        get => _volume;
        set { if (Set(ref _volume, value) && !_loading) { _ep.Volume = (int)Math.Round(value); OnPropertyChanged(nameof(VolumeText)); OnPropertyChanged(nameof(Problem)); OnPropertyChanged(nameof(HasProblem)); } }
    }
    public string VolumeText => ((int)Math.Round(_volume)).ToString(Loc.Culture) + " %";
    public bool Muted { get => _muted; set { if (Set(ref _muted, value) && !_loading) { _ep.Muted = value; OnPropertyChanged(nameof(Problem)); OnPropertyChanged(nameof(HasProblem)); } } }
    public double Level { get => _level; private set => Set(ref _level, value); }
    private string? _shownProblem;
    /// <summary>Texte d'erreur affiché sous le nom quand Windows ou le pilote refuse la lecture ou le réglage de ce périphérique.</summary>
    public string Problem => _ep.Problem is { } p ? Loc.T("Réglage impossible sur ce périphérique : ") + p : "";
    public bool HasProblem => _ep.Problem is not null;
    public void SetListening(bool on) { _ep.SetListening(on); OnPropertyChanged(nameof(Problem)); OnPropertyChanged(nameof(HasProblem)); }
    // Échelle d'affichage : le pic réel est linéaire, la racine rend la barre lisible à voix normale (comme un vumètre de console).
    public void UpdateLevel()
    {
        Level = _muted ? 0 : Math.Sqrt(Math.Clamp(_ep.Level(), 0, 100) / 100.0) * 100.0;
        if (_shownProblem != _ep.Problem) { _shownProblem = _ep.Problem; OnPropertyChanged(nameof(Problem)); OnPropertyChanged(nameof(HasProblem)); }
    }
    public void Dispose() => _ep.Dispose();
}

public sealed class GamepadRowViewModel
{
    public GamepadRowViewModel(Gamepads.Slot s, ICommand vibrate)
    {
        Title = Loc.F("Manette {0}", s.Index);
        Status = s.Connected ? Loc.T("Connectée") + " · " + s.Battery : Loc.T("Aucune manette");
        Connected = s.Connected;
        Low = s.BatteryLow;
        Slot = s.Index;
        VibrateCommand = vibrate;
    }
    public string Title { get; }
    public string Status { get; }
    public bool Connected { get; }
    public bool Low { get; }
    public int Slot { get; }
    public ICommand VibrateCommand { get; }
    public System.Windows.Visibility ButtonVisibility => Connected ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
}

public sealed class DeviceRowViewModel
{
    public DeviceRowViewModel(PeripheralEntry e)
    {
        Kind = Loc.T(PeripheralClassifier.KindLabel(e.Kind));
        Name = e.Count > 1 ? $"{e.Name} ×{e.Count}" : e.Name;
        Status = e.IsOk ? Loc.T("OK") : e.Status;
        Color = e.IsOk ? "#3DDC97" : "#FFB454";
    }
    public string Kind { get; }
    public string Name { get; }
    public string Status { get; }
    public string Color { get; }
}

/// <summary>Onglet Périphériques : micros et sorties audio, souris, clavier, manettes et appareils branchés, avec les réglages que Windows permet vraiment de piloter.</summary>
public sealed class PeripheralsViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private readonly DispatcherTimer _timer;
    private InputSettings.Snapshot _initial;
    private bool _loading;
    private double _mouseSpeed, _wheel, _keyDelay, _keyRate;
    private bool _precision, _swap, _hotkeys;
    private string _message = "", _usbText = "", _usbButton = "";

    public PeripheralsViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _initial = InputSettings.Read();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += (_, _) => { foreach (var r in Microphones) r.UpdateLevel(); foreach (var r in Speakers) r.UpdateLevel(); };
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        ResetInputCommand = new RelayCommand(_ => ResetInput());
        DisableHotkeysCommand = new RelayCommand(_ => DisableHotkeys());
        UsbCommand = new RelayCommand(_ => _ = ToggleUsbAsync());
        VibrateCommand = new RelayCommand(p => { if (p is int slot) _ = VibrateAsync(slot); });
        LoadInput();
    }

    public ObservableCollection<AudioRowViewModel> Microphones { get; } = new();
    public ObservableCollection<AudioRowViewModel> Speakers { get; } = new();
    public ObservableCollection<GamepadRowViewModel> Pads { get; } = new();
    public ObservableCollection<DeviceRowViewModel> Devices { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand ResetInputCommand { get; }
    public ICommand DisableHotkeysCommand { get; }
    public ICommand UsbCommand { get; }
    public ICommand VibrateCommand { get; }

    public string Message { get => _message; private set => Set(ref _message, value); }
    public string UsbText { get => _usbText; private set => Set(ref _usbText, value); }
    public string UsbButton { get => _usbButton; private set => Set(ref _usbButton, value); }
    public bool NoMicrophones => Microphones.Count == 0;
    public bool NoSpeakers => Speakers.Count == 0;
    public bool NoPads => Pads.Count == 0;

    // ---- Souris ----
    public double MouseSpeed
    {
        get => _mouseSpeed;
        set { if (Set(ref _mouseSpeed, Math.Round(value)) && !_loading) { InputSettings.SetMouseSpeed((int)_mouseSpeed); OnPropertyChanged(nameof(MouseSpeedText)); } }
    }
    public string MouseSpeedText => Loc.F("Vitesse du pointeur : {0} sur 20 (10 = réglage par défaut de Windows)", (int)_mouseSpeed);
    public bool Precision { get => _precision; set { if (Set(ref _precision, value) && !_loading) InputSettings.SetPrecision(value); } }
    public double WheelLines
    {
        get => _wheel;
        set { if (Set(ref _wheel, Math.Round(value)) && !_loading) { InputSettings.SetWheelLines((int)_wheel); OnPropertyChanged(nameof(WheelText)); } }
    }
    public string WheelText => Loc.F("Défilement de la molette : {0} ligne(s) par cran", (int)_wheel);
    public bool SwapButtons { get => _swap; set { if (Set(ref _swap, value) && !_loading) InputSettings.SetSwapButtons(value); } }

    // ---- Clavier ----
    public double KeyDelay
    {
        get => _keyDelay;
        set { if (Set(ref _keyDelay, Math.Round(value)) && !_loading) { InputSettings.SetKeyDelay((int)_keyDelay); OnPropertyChanged(nameof(KeyText)); } }
    }
    public double KeyRate
    {
        get => _keyRate;
        set { if (Set(ref _keyRate, Math.Round(value)) && !_loading) { InputSettings.SetKeyRate((int)_keyRate); OnPropertyChanged(nameof(KeyText)); } }
    }
    public string KeyText => KeyboardRepeat.Describe((int)_keyDelay, (int)_keyRate);
    public string HotkeysText => _hotkeys
        ? Loc.T("Les raccourcis d'accessibilité de Windows (Maj ×5, Maj droite maintenue…) sont actifs : leurs fenêtres peuvent surgir en pleine partie.")
        : Loc.T("Les raccourcis d'accessibilité qui interrompent le jeu sont désactivés.");
    public bool HotkeysActive => _hotkeys;

    private void LoadInput()
    {
        _loading = true;
        var s = InputSettings.Read();
        _mouseSpeed = s.MouseSpeed; _precision = s.Precision; _wheel = s.WheelLines; _swap = s.SwapButtons;
        _keyDelay = s.KeyDelay; _keyRate = s.KeyRate; _hotkeys = InputSettings.AnyAccessibilityHotkey(s);
        foreach (var n in new[] { nameof(MouseSpeed), nameof(MouseSpeedText), nameof(Precision), nameof(WheelLines), nameof(WheelText), nameof(SwapButtons),
                                  nameof(KeyDelay), nameof(KeyRate), nameof(KeyText), nameof(HotkeysText), nameof(HotkeysActive) })
            OnPropertyChanged(n);
        _loading = false;
    }

    private void ResetInput()
    {
        InputSettings.Restore(_initial);
        LoadInput();
        Message = Loc.T("Réglages de la souris et du clavier remis comme à l'ouverture de cet onglet.");
    }

    private void DisableHotkeys()
    {
        Message = InputSettings.DisableAccessibilityHotkeys()
            ? Loc.T("Raccourcis d'accessibilité désactivés : plus de fenêtre surprise en jeu. « Rétablir » les remet.")
            : Loc.T("Windows a refusé la modification.");
        LoadInput();
    }

    // ---- Activation ----
    protected override void OnActiveChanged()
    {
        if (IsActive) { _initial = InputSettings.Read(); LoadInput(); _ = RefreshAsync(); _timer.Start(); }
        else { _timer.Stop(); _listen = false; OnPropertyChanged(nameof(ListenMics)); DisposeAudio(); }
    }

    private void DisposeAudio()
    {
        foreach (var r in Microphones) r.Dispose();
        foreach (var r in Speakers) r.Dispose();
        Microphones.Clear(); Speakers.Clear();
    }

    private static T Safe<T>(string what, Func<T> read, T fallback, List<string> errors)
    {
        try { return read(); }
        catch (Exception ex) { App.Log($"Périphériques : lecture « {what} » : {ex}"); errors.Add($"{what} ({ex.GetType().Name} : {ex.Message})"); return fallback; }
    }

    private bool _listen;
    /// <summary>Écoute les micros pour afficher leur niveau en direct. Désactivé en quittant l'onglet.</summary>
    public bool ListenMics { get => _listen; set { if (Set(ref _listen, value)) foreach (var r in Microphones) r.SetListening(value); } }

    private async Task RefreshAsync()
    {
        try
        {
            var errors = new List<string>();
            // Audio : lu sur le fil de l'interface (le même qui règle ensuite le volume), car les objets COM de Windows y restent attachés.
            var mics = Safe("micros", () => AudioEndpoint.List(true), new List<AudioEndpoint>(), errors);
            var outs = Safe("sorties audio", () => AudioEndpoint.List(false), new List<AudioEndpoint>(), errors);
            var (pads, devices) = await Task.Run(() =>
            {
                var errs = new List<string>();
                var r = (Safe("manettes", () => Gamepads.Read(), (IReadOnlyList<Gamepads.Slot>)new List<Gamepads.Slot>(), errs),
                         Safe("appareils", () => PeripheralList.Read(), (IReadOnlyList<PeripheralEntry>)new List<PeripheralEntry>(), errs));
                lock (errors) errors.AddRange(errs);
                return r;
            });
            DisposeAudio();
            foreach (var m in mics) { var row = new AudioRowViewModel(m); Microphones.Add(row); if (_listen) row.SetListening(true); }
            foreach (var o in outs) Speakers.Add(new AudioRowViewModel(o));
            Pads.Clear();
            foreach (var p in pads) Pads.Add(new GamepadRowViewModel(p, VibrateCommand));
            Devices.Clear();
            foreach (var d in devices) Devices.Add(new DeviceRowViewModel(d));
            OnPropertyChanged(nameof(NoMicrophones)); OnPropertyChanged(nameof(NoSpeakers)); OnPropertyChanged(nameof(NoPads));
            RefreshUsb();
            if (errors.Count > 0) Message = Loc.T("Lecture partielle : ") + string.Join(" · ", errors);
        }
        catch (Exception ex)
        {
            App.Log("Périphériques : actualisation : " + ex);
            Message = Loc.T("Actualisation impossible : ") + ex.Message;
        }
    }

    private async Task VibrateAsync(int slot)
    {
        Message = await Gamepads.VibrateAsync(slot) ? Loc.F("Manette {0} : vibration envoyée.", slot) : Loc.F("Manette {0} : elle ne répond pas à la vibration.", slot);
    }

    // ---- Veille USB (réglage du plan d'alimentation, sauvegardé et annulable) ----
    private void RefreshUsb()
    {
        switch (UsbSuspendOptimization.IsDisabled())
        {
            case null: UsbText = Loc.T("Ce réglage n'existe pas sur ce PC."); UsbButton = ""; break;
            case true: UsbText = Loc.T("La veille des ports USB est désactivée sur secteur."); UsbButton = Loc.T("Rétablir la veille USB"); break;
            default: UsbText = Loc.T("Windows peut endormir les ports USB inutilisés. Désactivez-le si une souris, un clavier ou un casque se déconnecte ou tarde à réagir."); UsbButton = Loc.T("Désactiver la veille USB"); break;
        }
        OnPropertyChanged(nameof(UsbButtonVisible));
    }

    public System.Windows.Visibility UsbButtonVisible => string.IsNullOrEmpty(UsbButton) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

    private async Task ToggleUsbAsync()
    {
        try
        {
            var opt = _ctx.Engine.Catalog.FirstOrDefault(o => o.Id == UsbSuspendOptimization.OptimizationId);
            if (opt is null) return;
            if (UsbSuspendOptimization.IsDisabled() == true)
            {
                var all = await _ctx.Journal.ReadAllAsync();
                var entry = all.Where(e => e.OptimizationId == opt.Id && _ctx.Engine.IsRestorable(e, all)).OrderByDescending(e => e.Timestamp).FirstOrDefault();
                if (entry is null) { Message = Loc.T("Ce réglage n'a pas été posé par PULSAR : rien à rétablir ici."); return; }
                await _ctx.Engine.RestoreAsync(entry);
                Message = Loc.T("Veille USB rétablie comme avant.");
            }
            else
            {
                if (!_ctx.Confirm(opt.Title, opt.Description + "\n\n" + opt.Consequences)) { Message = Loc.T("Aucune modification effectuée."); return; }
                var list = new List<IOptimization> { opt };
                var report = await Task.Run(() => _ctx.Engine.ApplyAsync(list, UserConfirmation.For(list)));
                Message = report.ProblemCount == 0 ? Loc.T("Veille USB désactivée et vérifiée. Annulable avec le même bouton.") : Loc.T("Le réglage n'a pas pu être vérifié : voir Security & Recovery.");
            }
        }
        catch (Exception ex)
        {
            App.Log("Veille USB : " + ex);
            Message = Loc.T("Erreur : ") + ex.Message;
        }
        finally { RefreshUsb(); }
    }
}
