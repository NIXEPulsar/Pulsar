using System.Management;
using Pulsar.Core.Peripherals;

namespace Pulsar.App.Services;

public sealed record PeripheralEntry(PeripheralKind Kind, string Name, string Status, bool IsOk, int Count);

/// <summary>Claviers, souris, caméras et manettes que Windows voit en ce moment (lecture seule, via WMI Win32_PnPEntity).</summary>
public static class PeripheralList
{
    public static IReadOnlyList<PeripheralEntry> Read()
    {
        var list = new List<PeripheralEntry>();
        try
        {
            var rows = WmiHardwareDetector.Query(
                "SELECT Name, PNPClass, Status FROM Win32_PnPEntity WHERE PNPClass='Keyboard' OR PNPClass='Mouse' OR PNPClass='Camera' OR PNPClass='Image' OR PNPClass='HIDClass'");
            var groups = rows
                .Select(o => (Kind: PeripheralClassifier.Classify(o["PNPClass"]?.ToString(), o["Name"]?.ToString()),
                              Name: o["Name"]?.ToString() ?? "", Status: o["Status"]?.ToString() ?? ""))
                .Where(x => PeripheralClassifier.IsInteresting(x.Kind) && x.Name.Length > 0)
                .GroupBy(x => (x.Kind, x.Name));
            foreach (var g in groups)
            {
                var ok = g.All(x => string.Equals(x.Status, "OK", StringComparison.OrdinalIgnoreCase));
                list.Add(new PeripheralEntry(g.Key.Kind, g.Key.Name, ok ? "OK" : g.First().Status, ok, g.Count()));
            }
        }
        catch (Exception ex) when (ex is ManagementException or InvalidCastException)
        {
            App.Log("Périphériques : lecture WMI impossible : " + ex.Message);
        }
        return list.OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
