using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>Cycle de vie de l'overlay, raccourci clavier global (RegisterHotKey : API Windows officielle) et profils.</summary>
public sealed class OverlayService : IDisposable
{
    private const int WM_HOTKEY = 0x0312, HotkeyId = 0x5055, MOD_NOREPEAT = 0x4000, HWND_MESSAGE = -3;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly PulsarContext _ctx;
    private OverlayWindow? _window;
    private HwndSource? _source;
    private bool _hotkeyRegistered;

    public OverlayService(PulsarContext ctx) => _ctx = ctx;

    public bool IsVisible => _window is { IsVisible: true };
    private volatile bool _shownFlag;
    /// <summary>Copie de « overlay affiché » lisible depuis n'importe quel thread (la boucle de mesure ne doit pas toucher aux objets WPF).</summary>
    public bool IsShownAnyThread => _shownFlag;
    public string HotkeyStatus { get; private set; } = "Raccourci non enregistré.";
    public string? GameName { get; set; }
    public FpsReading? LastFps { get; set; }
    private DateTime? _sessionStart;
    public TimeSpan? SessionElapsed => _sessionStart is { } t ? DateTime.Now - t : null;

    public event Action? VisibilityChanged;
    public event Action<string>? HotkeyStatusChanged;

    public OverlayProfile ActiveProfile
    {
        get
        {
            var s = _ctx.Settings.Current;
            return s.OverlayProfiles.FirstOrDefault(p => p.Name == s.ActiveOverlayProfile) ?? s.OverlayProfiles[0];
        }
    }

    private readonly Pulsar.Core.Analysis.ThermalAlertTracker _thermal = new();
    /// <summary>Alerte de surchauffe en cours (null si désactivée dans les réglages).</summary>
    public Pulsar.Core.Analysis.ThermalState? Heat { get; private set; }

    public void Initialize()
    {
        var p = new HwndSourceParameters("PulsarHotkeys") { ParentWindow = new IntPtr(HWND_MESSAGE), Width = 0, Height = 0 };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        RegisterConfiguredHotkey();
        _ctx.Fps.Started += () => _sessionStart = DateTime.Now;
        _ctx.Fps.Stopped += () => _sessionStart = null;
        _ctx.Monitoring.Updated += s =>
        {
            // L'alerte suit les mesures même overlay masqué, pour être juste dès qu'il réapparaît.
            Heat = _ctx.Settings.Current.ThermalAlert ? _thermal.Update(s.CpuTemperature.Value, s.GpuTemperature.Value) : null;
            if (IsVisible) _window!.Render(s, LastFps, GameName, SessionElapsed, Heat);
        };
    }

    /// <summary>(Ré)enregistre le raccourci des réglages. Un échec (raccourci déjà pris) est dit clairement.</summary>
    public void RegisterConfiguredHotkey()
    {
        if (_source is null) return;
        if (_hotkeyRegistered) { UnregisterHotKey(_source.Handle, HotkeyId); _hotkeyRegistered = false; }
        if (!Hotkey.TryParse(_ctx.Settings.Current.OverlayHotkey, out var hk) || hk is null || ToVirtualKey(hk.Key) is not { } vk)
        {
            SetStatus("Raccourci invalide : l'overlay ne peut être affiché qu'avec le bouton.");
            return;
        }
        if (RegisterHotKey(_source.Handle, HotkeyId, (int)hk.Modifiers | MOD_NOREPEAT, vk))
        {
            _hotkeyRegistered = true;
            SetStatus($"Raccourci actif : {hk}");
        }
        else SetStatus($"Le raccourci {hk} est déjà utilisé par un autre programme : choisissez-en un autre dans Settings.");
    }

    private static int? ToVirtualKey(string key)
    {
        if (key.Length == 1) return char.ToUpperInvariant(key[0]);
        if (key[0] == 'F' && int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24) return 0x70 + n - 1;
        return key switch
        {
            "Space" => 0x20, "Insert" => 0x2D, "Delete" => 0x2E, "Home" => 0x24, "End" => 0x23, "PageUp" => 0x21, "PageDown" => 0x22,
            _ => null
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId) { Toggle(); handled = true; }
        return IntPtr.Zero;
    }

    public void Toggle() { if (IsVisible) Hide(); else Show(); }

    public void Show()
    {
        if (!_ctx.License.IsPremium && !_ctx.OverlayTrial.TryUse()) { App.Log("Overlay refusé : essai de la démo terminé."); return; }
        if (_window is null)
        {
            _window = new OverlayWindow();
            _window.Moved += (l, t) => { ActiveProfile.Left = l; ActiveProfile.Top = t; SaveQuietly(); };
        }
        _window.ApplyProfile(ActiveProfile);
        _window.Render(_ctx.Monitoring.Latest, LastFps, GameName, SessionElapsed, Heat);
        _window.Show();
        _shownFlag = true;
        VisibilityChanged?.Invoke();
    }

    public void Hide()
    {
        _window?.Hide();
        _shownFlag = false;
        VisibilityChanged?.Invoke();
    }

    /// <summary>Applique le profil actif (appelé après chaque réglage).</summary>
    public void Refresh()
    {
        if (_window is null || !IsVisible) return;
        _window.ApplyProfile(ActiveProfile);
        _window.Render(_ctx.Monitoring.Latest, LastFps, GameName, SessionElapsed, Heat);
    }

    public void SetMoveMode(bool on)
    {
        if (on && !IsVisible) Show();
        if (_window is not null) _window.MoveMode = on;
    }

    public void ResetPosition()
    {
        ActiveProfile.Left = null; ActiveProfile.Top = null;
        SaveQuietly();
        _window?.ResetPosition();
    }

    private void SaveQuietly()
    {
        try { _ctx.Settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Overlay : " + ex.Message); }
    }

    private void SetStatus(string s) { HotkeyStatus = s; HotkeyStatusChanged?.Invoke(s); }

    public void Dispose()
    {
        if (_source is not null)
        {
            if (_hotkeyRegistered) UnregisterHotKey(_source.Handle, HotkeyId);
            _source.Dispose();
        }
        _window?.Close();
    }
}
