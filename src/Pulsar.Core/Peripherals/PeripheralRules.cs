using Pulsar.Core.Localization;

namespace Pulsar.Core.Peripherals;

/// <summary>Fréquence d'envoi d'une souris (polling rate), estimée à partir des horodatages des rapports reçus.</summary>
public sealed record PollingEstimate(double Hz, int Samples, int NearestStandardHz);

public static class PollingRate
{
    /// <summary>Fréquences habituelles des souris (Hz).</summary>
    public static readonly int[] Standard = { 125, 250, 500, 1000, 2000, 4000, 8000 };

    /// <summary>Au-delà de cet écart entre deux rapports, la souris s'était arrêtée : l'intervalle n'est pas pris en compte.</summary>
    public const double MaxGapMs = 20;
    public const int MinIntervals = 30;

    /// <summary>Médiane des intervalles pendant un mouvement continu. Null si la souris n'a pas assez bougé pour conclure.</summary>
    public static PollingEstimate? Estimate(IReadOnlyList<double> timestampsMs)
    {
        var gaps = new List<double>();
        for (var i = 1; i < timestampsMs.Count; i++)
        {
            var d = timestampsMs[i] - timestampsMs[i - 1];
            if (d > 0 && d <= MaxGapMs) gaps.Add(d);
        }
        if (gaps.Count < MinIntervals) return null;
        gaps.Sort();
        var median = gaps.Count % 2 == 1 ? gaps[gaps.Count / 2] : (gaps[gaps.Count / 2 - 1] + gaps[gaps.Count / 2]) / 2;
        var hz = 1000.0 / median;
        return new PollingEstimate(hz, gaps.Count, Nearest(hz));
    }

    public static int Nearest(double hz) => Standard.OrderBy(s => Math.Abs(s - hz)).First();

    public static string Describe(PollingEstimate e) =>
        Loc.F("≈ {0} Hz (mesuré : {1} Hz, {2} rapports)", e.NearestStandardHz, Math.Round(e.Hz).ToString("0", Loc.Culture), e.Samples);
}

/// <summary>Réglages de répétition des touches de Windows (valeurs d'index de SystemParametersInfo).</summary>
public static class KeyboardRepeat
{
    public const int MaxDelayIndex = 3, MaxRateIndex = 31;

    public static int Clamp(int value, int max) => Math.Max(0, Math.Min(max, value));

    /// <summary>Délai avant répétition : index 0 à 3 = 250, 500, 750 ou 1000 ms.</summary>
    public static int DelayMs(int index) => (Clamp(index, MaxDelayIndex) + 1) * 250;

    /// <summary>Vitesse de répétition : index 0 = environ 2,5 caractères par seconde, index 31 = environ 30.</summary>
    public static double CharsPerSecond(int index) => 2.5 + Clamp(index, MaxRateIndex) * (27.5 / MaxRateIndex);

    public static string Describe(int delayIndex, int rateIndex) =>
        Loc.F("Délai {0} ms, puis environ {1} caractères par seconde", DelayMs(delayIndex), CharsPerSecond(rateIndex).ToString("0.#", Loc.Culture));
}

/// <summary>
/// Raccourcis d'accessibilité de Windows (touches rémanentes : 5 fois Maj, touches filtres : Maj droite maintenue, touches bascule) : leurs fenêtres
/// surgissent en pleine partie. On ne retire QUE le raccourci clavier qui les déclenche, pas la fonction elle-même.
/// </summary>
public static class AccessibilityFlags
{
    public const uint HotkeyActive = 0x4, ConfirmHotkey = 0x8;

    public static bool HasHotkey(uint flags) => (flags & HotkeyActive) != 0;

    /// <summary>Même valeur, sans le raccourci (et sans sa fenêtre de confirmation).</summary>
    public static uint WithoutHotkey(uint flags) => flags & ~(HotkeyActive | ConfirmHotkey);
}

public static class MouseSettingsRules
{
    public const int MinSpeed = 1, MaxSpeed = 20, DefaultSpeed = 10, MinWheelLines = 1, MaxWheelLines = 20;

    public static int ClampSpeed(int v) => Math.Max(MinSpeed, Math.Min(MaxSpeed, v));
    public static int ClampWheel(int v) => Math.Max(MinWheelLines, Math.Min(MaxWheelLines, v));
}

public enum PeripheralKind { Keyboard, Mouse, Controller, Camera, Other }

public static class PeripheralClassifier
{
    private static readonly string[] ControllerWords = { "game controller", "gamepad", "xbox", "dualsense", "dualshock", "wireless controller", "joystick", "manette" };

    /// <summary>Classe un appareil Windows (classe PnP et nom). Les entrées HID génériques d'un clavier ou d'une souris ne sont pas des manettes.</summary>
    public static PeripheralKind Classify(string? pnpClass, string? name)
    {
        var c = (pnpClass ?? "").ToLowerInvariant();
        var n = (name ?? "").ToLowerInvariant();
        if (c == "keyboard") return PeripheralKind.Keyboard;
        if (c == "mouse") return PeripheralKind.Mouse;
        if (c is "camera" or "image") return PeripheralKind.Camera;
        if (ControllerWords.Any(n.Contains)) return PeripheralKind.Controller;
        return PeripheralKind.Other;
    }

    public static string KindLabel(PeripheralKind k) => k switch
    {
        PeripheralKind.Keyboard => "Clavier", PeripheralKind.Mouse => "Souris", PeripheralKind.Controller => "Manette",
        PeripheralKind.Camera => "Caméra", _ => "Autre",
    };

    /// <summary>Appareil à afficher dans la liste : les « Autre » (centaines d'entrées HID techniques) sont ignorés.</summary>
    public static bool IsInteresting(PeripheralKind k) => k != PeripheralKind.Other;
}

public static class GamepadInfo
{
    /// <summary>Batterie d'une manette XInput. type : 0 = déconnectée, 1 = filaire, 2 = piles alcalines, 3 = batterie rechargeable ; niveau : 0 vide, 1 faible, 2 moyen, 3 plein.</summary>
    public static string BatteryText(byte type, byte level) => type switch
    {
        0 => Loc.T("Pas de batterie lisible"),
        1 => Loc.T("Filaire"),
        _ => level switch
        {
            0 => Loc.T("Batterie vide"), 1 => Loc.T("Batterie faible"), 2 => Loc.T("Batterie moyenne"), _ => Loc.T("Batterie pleine"),
        },
    };

    public static bool IsLow(byte type, byte level) => type is 2 or 3 && level <= 1;
}
