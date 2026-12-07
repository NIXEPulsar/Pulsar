using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Localization;

/// <summary>
/// Traduction de l'interface. Les textes sources sont en français ; en anglais, chaque texte est traduit
/// par correspondance exacte, par modèle (« {0} » = partie variable, traduite à son tour), phrase par phrase,
/// puis par fragments. Un texte inconnu reste en français : jamais de traduction approximative inventée.
/// </summary>
public static class Loc
{
    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<(Regex Rx, string En)> Patterns = new();
    private static readonly (string Fr, string En)[] Fragments;
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);
    private static readonly Regex Placeholder = new(@"\{(\d)\}", RegexOptions.Compiled);
    private static readonly Regex SentenceSplit = new(@"(?<=[.!?…])(\s+)|(\n)", RegexOptions.Compiled);
    private static readonly Regex Units = new(@"(?<=\d)\s(Go|Mo|Ko|To)\b", RegexOptions.Compiled);

    static Loc()
    {
        foreach (var (fr, en) in EnglishCatalog.Entries)
        {
            if (fr.Contains('{'))
            {
                var rx = "^" + Placeholder.Replace(Regex.Escape(fr).Replace(@"\{", "{"), m => "(?<g" + m.Groups[1].Value + ">.+?)") + "$";
                Patterns.Add((new Regex(rx, RegexOptions.Singleline | RegexOptions.Compiled), en));
            }
            else Exact[fr] = en;
        }
        Fragments = EnglishCatalog.Fragments.OrderByDescending(f => f.Fr.Length).ToArray();
    }

    public static bool IsEnglish { get; private set; }

    public static void SetLanguage(string? code)
    {
        IsEnglish = string.Equals(code, "en", StringComparison.OrdinalIgnoreCase);
        Cache.Clear();
    }

    /// <summary>Culture de formatage associée à la langue (virgule ou point décimal, dates).</summary>
    public static System.Globalization.CultureInfo Culture =>
        System.Globalization.CultureInfo.GetCultureInfo(IsEnglish ? "en-US" : "fr-FR");

    public static string T(string? text)
    {
        if (!IsEnglish || string.IsNullOrEmpty(text)) return text ?? "";
        if (text.Length > 600) return Sentences(text);
        return Cache.GetOrAdd(text, Translate);
    }

    public static string F(string fr, params object?[] args) => string.Format(Culture, T(fr), args);

    private static string Translate(string text)
    {
        var direct = Match(text);
        if (direct is not null) return direct;
        return Sentences(text);
    }

    private static string? Match(string text)
    {
        if (Exact.TryGetValue(text, out var e)) return e;
        var trimmed = text.Trim();
        if (trimmed.Length != text.Length && trimmed.Length > 0 && Exact.TryGetValue(trimmed, out e))
            return text[..(text.Length - text.TrimStart().Length)] + e + text[text.TrimEnd().Length..];
        foreach (var (rx, en) in Patterns)
        {
            var m = rx.Match(text);
            if (!m.Success) continue;
            return Placeholder.Replace(en, pm => m.Groups["g" + pm.Groups[1].Value] is { Success: true } g ? T(g.Value) : pm.Value);
        }
        return null;
    }

    private static string Sentences(string text)
    {
        var parts = SentenceSplit.Split(text);
        if (parts.Length > 1)
        {
            var changed = false;
            for (var i = 0; i < parts.Length; i += 2)
            {
                if (parts[i].Length == 0) continue;
                var t = Match(parts[i]);
                if (t is not null) { parts[i] = t; changed = true; }
                else { var f = Frag(parts[i]); if (f != parts[i]) { parts[i] = f; changed = true; } }
            }
            if (changed) return UnitFix(string.Concat(parts));
        }
        return UnitFix(Frag(text));
    }

    private static string Frag(string text)
    {
        foreach (var (fr, en) in Fragments)
            if (text.Contains(fr, StringComparison.Ordinal)) text = text.Replace(fr, en, StringComparison.Ordinal);
        return text;
    }

    private static string UnitFix(string text) =>
        Units.Replace(text, m => " " + m.Groups[1].Value switch { "Go" => "GB", "Mo" => "MB", "Ko" => "KB", _ => "TB" });
}
