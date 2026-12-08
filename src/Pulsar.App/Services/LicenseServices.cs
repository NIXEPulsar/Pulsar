using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Pulsar.Core.Licensing;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>Appels HTTPS vers le serveur de licences du site officiel (adresse lue dans la configuration embarquée).</summary>
internal sealed class HttpLicenseTransport : ILicenseTransport
{
    private static readonly HttpClient Http = CreateClient();
    private readonly StoreConfig _config;

    public HttpLicenseTransport(StoreConfig config) => _config = config;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Pulsar/" + LicenseFactory.AppVersion);
        return c;
    }

    public async Task<TransportResponse> PostAsync(string path, string json, CancellationToken ct)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var res = await Http.PostAsync(_config.Url(path), content, ct).ConfigureAwait(false);
        return new TransportResponse((int)res.StatusCode, await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }
}

/// <summary>Licence enregistrée dans %AppData%\Pulsar\license.dat, chiffrée avec DPAPI (utilisable seulement par cet utilisateur Windows, sur cet ordinateur).</summary>
internal sealed class DpapiLicenseStorage : ILicenseStorage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Pulsar.License.v1");
    private readonly string _path;

    public DpapiLicenseStorage(string path) => _path = path;

    public string? Load()
    {
        if (!File.Exists(_path)) return null;
        return Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(_path), Entropy));
    }

    public void Save(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllBytes(tmp, Dpapi.Protect(Encoding.UTF8.GetBytes(content), Entropy));
        File.Move(tmp, _path, overwrite: true);
    }

    public void Clear()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }
}

internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    private const int UiForbidden = 0x1;

    public static byte[] Protect(byte[] data, byte[] entropy) => Run(data, entropy, protect: true);
    public static byte[] Unprotect(byte[] data, byte[] entropy) => Run(data, entropy, protect: false);

    private static byte[] Run(byte[] data, byte[] entropy, bool protect)
    {
        var inPtr = Marshal.AllocHGlobal(Math.Max(1, data.Length));
        var entPtr = Marshal.AllocHGlobal(Math.Max(1, entropy.Length));
        try
        {
            Marshal.Copy(data, 0, inPtr, data.Length);
            Marshal.Copy(entropy, 0, entPtr, entropy.Length);
            var input = new DataBlob { cbData = data.Length, pbData = inPtr };
            var ent = new DataBlob { cbData = entropy.Length, pbData = entPtr };
            DataBlob output;
            var ok = protect
                ? CryptProtectData(ref input, null, ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new CryptographicException("Chiffrement Windows (DPAPI) impossible : code " + Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally { LocalFree(output.pbData); }
        }
        finally { Marshal.FreeHGlobal(inPtr); Marshal.FreeHGlobal(entPtr); }
    }
}

internal static class LicenseFactory
{
    public static string AppVersion { get; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static StoreConfig ReadConfig()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Pulsar.store.json");
            if (s is null) return new StoreConfig();
            using var r = new StreamReader(s, Encoding.UTF8);
            return StoreConfig.Parse(r.ReadToEnd());
        }
        catch (IOException) { return new StoreConfig(); }
    }

    public static LicenseManager Create(string dataDir)
    {
        var config = ReadConfig();
        return new LicenseManager(config, new HttpLicenseTransport(config), new DpapiLicenseStorage(Path.Combine(dataDir, "license.dat")),
            ReadMachineId(dataDir), Environment.MachineName, AppVersion);
    }

    /// <summary>Identifiant d'appareil stable (MachineGuid de Windows) ; le serveur n'en reçoit qu'une empreinte irréversible.</summary>
    private static string ReadMachineId(string dataDir)
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (key?.GetValue("MachineGuid") is string guid && guid.Length > 8) return LicenseManager.MachineIdFrom(guid);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        // Repli : identifiant aléatoire conservé localement.
        var file = Path.Combine(dataDir, "machine.id");
        try
        {
            if (File.Exists(file)) return LicenseManager.MachineIdFrom(File.ReadAllText(file).Trim());
            var id = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(file, id);
            return LicenseManager.MachineIdFrom(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return LicenseManager.MachineIdFrom(Environment.MachineName); }
    }
}
