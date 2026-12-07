using Microsoft.Win32;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>Accès registre limité à HKEY_CURRENT_USER (aucun droit administrateur, jamais de HKLM).</summary>
public sealed class CurrentUserRegistryStore : IRegistryStore
{
    public RegValue? Read(string keyPath, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        var value = key?.GetValue(name);
        return value switch
        {
            int i => RegValue.DWord(i),
            string s => RegValue.Str(s),
            _ => null // types non gérés : traités comme absents plutôt que mal interprétés
        };
    }

    public void Write(string keyPath, string name, RegValue value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        key.SetValue(name, value.Data, value.Kind == RegKind.DWord ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void Delete(string keyPath, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
