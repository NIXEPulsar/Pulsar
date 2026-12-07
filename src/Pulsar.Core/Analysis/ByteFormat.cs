using System.Globalization;

namespace Pulsar.Core.Analysis;

public static class ByteFormat
{
    /// <summary>Taille lisible en unités binaires (comme Windows : 1 Go = 1024³ octets). null → « Non disponible ».</summary>
    public static string Format(double? bytes, CultureInfo? culture = null)
    {
        if (bytes is not { } b || b < 0) return Models.SensorValue.UnavailableText;
        culture ??= CultureInfo.CurrentCulture;
        string[] units = { "o", "Ko", "Mo", "Go", "To" };
        var i = 0;
        while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
        return string.Create(culture, $"{b.ToString(i == 0 ? "0" : "0.0", culture)} {units[i]}");
    }
}
