using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Network;

/// <summary>Informations de la connexion Wi-Fi active, lues dans la sortie de « netsh wlan show interfaces » (français ou anglais).</summary>
public sealed record WifiInfo(string? Ssid, int? SignalPercent, string? RadioType, int? Channel, double? ReceiveMbps, double? TransmitMbps);

public static class WifiParser
{
    private static readonly Regex Line = new(@"^\s*([^:]+?)\s*:\s*(.*?)\s*$", RegexOptions.Compiled);

    private static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static double? Number(string v)
    {
        var m = Regex.Match(v, @"\d+(?:[.,]\d+)?");
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>Null si aucune connexion Wi-Fi (ni nom de réseau ni signal) n'apparaît dans le texte.</summary>
    public static WifiInfo? Parse(string? netshOutput)
    {
        if (string.IsNullOrWhiteSpace(netshOutput)) return null;
        string? ssid = null, radio = null;
        double? signal = null, channel = null, rx = null, tx = null;
        foreach (var raw in netshOutput.Split('\n'))
        {
            var m = Line.Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            var key = Normalize(m.Groups[1].Value);
            var value = m.Groups[2].Value;
            if (key == "ssid") ssid ??= value.Length > 0 ? value : null;
            else if (key == "signal") signal ??= Number(value);
            else if (key is "type de radio" or "radio type") radio ??= value.Length > 0 ? value : null;
            else if (key is "canal" or "channel") channel ??= Number(value);
            // « vitesse de r… » / « vitesse de t… » : tolère un accent mal décodé dans « réception » selon la page de code de la console.
            else if (key.StartsWith("vitesse de r", StringComparison.Ordinal) || key.StartsWith("receive rate", StringComparison.Ordinal)) rx ??= Number(value);
            else if (key.StartsWith("vitesse de t", StringComparison.Ordinal) || key.StartsWith("transmit rate", StringComparison.Ordinal)) tx ??= Number(value);
        }
        if (ssid is null && signal is null) return null;
        return new WifiInfo(ssid, signal is { } s ? (int)Math.Round(s) : null, radio, channel is { } c ? (int)c : null, rx, tx);
    }
}
