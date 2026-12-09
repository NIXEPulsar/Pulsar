using System.Runtime.InteropServices;
using Pulsar.Core.Peripherals;

namespace Pulsar.App.Services;

/// <summary>
/// Réglages de souris et de clavier de Windows, lus et écrits avec les fonctions officielles (SystemParametersInfo). Ce sont exactement les réglages du
/// Panneau de configuration : ils s'appliquent tout de suite, sans droits administrateur, et sont conservés par Windows pour cet utilisateur.
/// </summary>
public static class InputSettings
{
    private const uint Persist = 0x1 | 0x2;   // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE

    [StructLayout(LayoutKind.Sequential)] private struct StickyKeys { public uint Size, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct ToggleKeys { public uint Size, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct FilterKeys { public uint Size, Flags, WaitMs, DelayMs, RepeatMs, BounceMs; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool GetInt(uint action, uint param, out int value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool GetInts(uint action, uint param, int[] value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool SetByValue(uint action, uint param, IntPtr value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool SetInts(uint action, uint param, int[] value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool GetSticky(uint action, uint param, ref StickyKeys value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool GetToggle(uint action, uint param, ref ToggleKeys value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] private static extern bool GetFilter(uint action, uint param, ref FilterKeys value, uint ini);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    public sealed record Snapshot(int MouseSpeed, bool Precision, int WheelLines, bool SwapButtons, int KeyDelay, int KeyRate,
        uint StickyFlags, uint FilterFlags, uint ToggleFlags);

    public static Snapshot Read()
    {
        GetInt(0x70, 0, out var speed, 0);                                  // SPI_GETMOUSESPEED
        var accel = new int[3]; GetInts(0x3, 0, accel, 0);                  // SPI_GETMOUSE : [seuil1, seuil2, accélération]
        GetInt(0x68, 0, out var wheel, 0);                                  // SPI_GETWHEELSCROLLLINES
        GetInt(0x16, 0, out var delay, 0);                                  // SPI_GETKEYBOARDDELAY
        GetInt(0x0A, 0, out var rate, 0);                                   // SPI_GETKEYBOARDSPEED
        var sk = new StickyKeys { Size = (uint)Marshal.SizeOf<StickyKeys>() }; GetSticky(0x3A, sk.Size, ref sk, 0);
        var fk = new FilterKeys { Size = (uint)Marshal.SizeOf<FilterKeys>() }; GetFilter(0x32, fk.Size, ref fk, 0);
        var tk = new ToggleKeys { Size = (uint)Marshal.SizeOf<ToggleKeys>() }; GetToggle(0x34, tk.Size, ref tk, 0);
        return new Snapshot(MouseSettingsRules.ClampSpeed(speed == 0 ? MouseSettingsRules.DefaultSpeed : speed), accel[2] != 0,
            MouseSettingsRules.ClampWheel(wheel), GetSystemMetrics(23) != 0,   // SM_SWAPBUTTON
            KeyboardRepeat.Clamp(delay, KeyboardRepeat.MaxDelayIndex), KeyboardRepeat.Clamp(rate, KeyboardRepeat.MaxRateIndex),
            sk.Flags, fk.Flags, tk.Flags);
    }

    public static bool SetMouseSpeed(int v) => SetByValue(0x71, 0, (IntPtr)MouseSettingsRules.ClampSpeed(v), Persist);          // SPI_SETMOUSESPEED
    public static bool SetPrecision(bool on) => SetInts(0x4, 0, on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, Persist);          // SPI_SETMOUSE
    public static bool SetWheelLines(int v) => SetByValue(0x69, (uint)MouseSettingsRules.ClampWheel(v), IntPtr.Zero, Persist);  // SPI_SETWHEELSCROLLLINES
    public static bool SetSwapButtons(bool on) => SetByValue(0x21, on ? 1u : 0u, IntPtr.Zero, Persist);                         // SPI_SETMOUSEBUTTONSWAP
    public static bool SetKeyDelay(int index) => SetByValue(0x17, (uint)KeyboardRepeat.Clamp(index, KeyboardRepeat.MaxDelayIndex), IntPtr.Zero, Persist);
    public static bool SetKeyRate(int index) => SetByValue(0xB, (uint)KeyboardRepeat.Clamp(index, KeyboardRepeat.MaxRateIndex), IntPtr.Zero, Persist);

    public static bool AnyAccessibilityHotkey(Snapshot s) =>
        AccessibilityFlags.HasHotkey(s.StickyFlags) || AccessibilityFlags.HasHotkey(s.FilterFlags) || AccessibilityFlags.HasHotkey(s.ToggleFlags);

    /// <summary>Retire seulement le raccourci clavier des touches rémanentes, filtres et bascule (pas la fonction). Retourne faux si Windows refuse.</summary>
    public static bool DisableAccessibilityHotkeys()
    {
        var s = Read();
        return SetAccessibility(AccessibilityFlags.WithoutHotkey(s.StickyFlags), AccessibilityFlags.WithoutHotkey(s.FilterFlags), AccessibilityFlags.WithoutHotkey(s.ToggleFlags));
    }

    public static bool SetAccessibility(uint sticky, uint filter, uint toggle)
    {
        var sk = new StickyKeys { Size = (uint)Marshal.SizeOf<StickyKeys>() }; GetSticky(0x3A, sk.Size, ref sk, 0); sk.Flags = sticky;
        var fk = new FilterKeys { Size = (uint)Marshal.SizeOf<FilterKeys>() }; GetFilter(0x32, fk.Size, ref fk, 0); fk.Flags = filter;
        var tk = new ToggleKeys { Size = (uint)Marshal.SizeOf<ToggleKeys>() }; GetToggle(0x34, tk.Size, ref tk, 0); tk.Flags = toggle;
        var a = GetSticky(0x3B, sk.Size, ref sk, Persist);   // SPI_SETSTICKYKEYS
        var b = GetFilter(0x33, fk.Size, ref fk, Persist);   // SPI_SETFILTERKEYS
        var c = GetToggle(0x35, tk.Size, ref tk, Persist);   // SPI_SETTOGGLEKEYS
        return a && b && c;
    }

    /// <summary>Remet tous les réglages tels qu'ils étaient quand la page s'est ouverte.</summary>
    public static void Restore(Snapshot s)
    {
        SetMouseSpeed(s.MouseSpeed); SetPrecision(s.Precision); SetWheelLines(s.WheelLines); SetSwapButtons(s.SwapButtons);
        SetKeyDelay(s.KeyDelay); SetKeyRate(s.KeyRate); SetAccessibility(s.StickyFlags, s.FilterFlags, s.ToggleFlags);
    }
}
