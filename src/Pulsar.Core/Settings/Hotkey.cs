namespace Pulsar.Core.Settings;

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Win = 8 }

/// <summary>Raccourci clavier global au format « Ctrl+Shift+F10 ». Au moins un modificateur est exigé.</summary>
public sealed record Hotkey(HotkeyModifiers Modifiers, string Key)
{
    private static readonly HashSet<string> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
        { "Space", "Insert", "Delete", "Home", "End", "PageUp", "PageDown" };

    public static bool TryParse(string? text, out Hotkey? hotkey)
    {
        hotkey = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var mods = HotkeyModifiers.None;
        string? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= HotkeyModifiers.Control; break;
                case "alt": mods |= HotkeyModifiers.Alt; break;
                case "shift": mods |= HotkeyModifiers.Shift; break;
                case "win": mods |= HotkeyModifiers.Win; break;
                default:
                    if (key is not null) return false; // deux touches principales
                    key = raw;
                    break;
            }
        }

        if (key is null || mods == HotkeyModifiers.None || !IsValidKey(key)) return false;
        hotkey = new Hotkey(mods, Normalize(key));
        return true;
    }

    private static bool IsValidKey(string key)
    {
        if (key.Length == 1) return char.IsAsciiLetterOrDigit(key[0]);
        if (key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key.AsSpan(1), out var n)) return n is >= 1 and <= 24;
        return NamedKeys.Contains(key);
    }

    private static string Normalize(string key) =>
        key.Length == 1 ? key.ToUpperInvariant()
        : key[0] is 'F' or 'f' && char.IsDigit(key[1]) ? "F" + key[1..]
        : NamedKeys.First(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(Key);
        return string.Join("+", parts);
    }
}
