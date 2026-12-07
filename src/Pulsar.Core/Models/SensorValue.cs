using System.Globalization;

namespace Pulsar.Core.Models;

/// <summary>
/// Valeur de capteur. <see cref="Value"/> est null quand la donnée n'est pas accessible :
/// on n'invente jamais une mesure, l'interface affiche « Non disponible ».
/// </summary>
public readonly record struct SensorValue(double? Value, string Unit)
{
    public const string UnavailableText = "Non disponible";

    public static SensorValue Unavailable(string unit = "") => new(null, unit);

    public bool IsAvailable => Value.HasValue;

    public string Display(string format = "0.#") =>
        Value is { } v
            ? string.Create(CultureInfo.CurrentCulture, $"{v.ToString(format, CultureInfo.CurrentCulture)} {Unit}").TrimEnd()
            : UnavailableText;
}
