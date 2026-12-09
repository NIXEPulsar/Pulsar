using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Pulsar.Core.Localization;
using Pulsar.Core.Peripherals;

namespace Pulsar.App.Controls;

/// <summary>
/// Zone de test de la fréquence d'envoi de la souris. Elle lit les rapports bruts de la souris (Raw Input, API officielle Windows) : un rapport = un envoi
/// de la souris, avec l'heure exacte de réception. La fréquence est la médiane des intervalles pendant que vous déplacez la souris dans la zone.
/// Rien n'est enregistré : seuls les horodatages de cette mesure sont gardés en mémoire.
/// </summary>
public sealed class PollingTestBox : Border
{
    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003;

    [StructLayout(LayoutKind.Sequential)] private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RawInputHeader { public uint Type, Size; public IntPtr Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] private struct RawMouse { public ushort Flags; public uint Buttons, RawButtons; public int LastX, LastY; public uint Extra; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);

    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
    private readonly List<double> _stamps = new();
    private HwndSource? _source;
    private bool _registered;

    public PollingTestBox()
    {
        Height = 110;
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        BorderBrush = (Brush?)TryFindResource("BorderBrush") ?? Brushes.DimGray;
        Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
        Child = _text;
        _text.Foreground = (Brush?)TryFindResource("TextBrush") ?? Brushes.White;
        Reset();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        MouseEnter += (_, _) => { _stamps.Clear(); _text.Text = Loc.T("Déplacez la souris en cercles, vite, dans cette zone…"); };
        MouseLeave += (_, _) => Show(final: true);
    }

    private void Reset() => _text.Text = Loc.T("Passez la souris dans cette zone et déplacez-la en cercles pour mesurer sa fréquence d'envoi.");

    private void Attach()
    {
        _source = PresentationSource.FromVisual(this) as HwndSource;
        if (_source is null) return;
        var rid = new[] { new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = 0, Target = _source.Handle } };   // souris, reçues quand la fenêtre est active
        _registered = RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        if (!_registered) { _text.Text = Loc.T("Windows n'a pas permis la lecture directe de la souris : test impossible."); return; }
        _source.AddHook(Hook);
    }

    private void Detach() { _source?.RemoveHook(Hook); _source = null; }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmInput || !IsMouseOver) return IntPtr.Zero;
        uint headerSize = (uint)Marshal.SizeOf<RawInputHeader>(), size = 0;
        if (GetRawInputData(lParam, RidInput, IntPtr.Zero, ref size, headerSize) != 0 || size == 0 || size > 4096) return IntPtr.Zero;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(lParam, RidInput, buffer, ref size, headerSize) != size) return IntPtr.Zero;
            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            if (header.Type != 0) return IntPtr.Zero;   // 0 = souris
            var mouse = Marshal.PtrToStructure<RawMouse>(buffer + (int)headerSize);
            if (mouse.LastX == 0 && mouse.LastY == 0) return IntPtr.Zero;
            _stamps.Add(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            if (_stamps.Count > 6000) _stamps.RemoveRange(0, 3000);
            if (_stamps.Count % 100 == 0) Show(final: false);
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return IntPtr.Zero;
    }

    private void Show(bool final)
    {
        var e = PollingRate.Estimate(_stamps);
        if (e is not null) _text.Text = PollingRate.Describe(e);
        else if (final) _text.Text = _stamps.Count == 0 ? Loc.T("Aucun mouvement lu. Passez la souris dans la zone pour mesurer sa fréquence d'envoi.")
                                                        : Loc.T("Pas assez de mouvement continu pour conclure. Déplacez la souris plus longtemps et plus vite.");
    }
}
