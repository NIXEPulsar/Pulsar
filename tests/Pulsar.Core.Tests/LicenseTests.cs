using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulsar.Core.Licensing;
using Xunit;

namespace Pulsar.Core.Tests;

public class LicenseTests
{
    // Jeton produit par le vrai code serveur (Cloudflare Functions, WebCrypto) : prouve que .NET lit sa signature.
    private const string ServerPub = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE4nc89llm1mzPT72W/i7eSouPflSfVWVxNG3n2nO5mtFlEYQaYJBKs0SOWwBJqY3WIIGAWlLaN420b5uVAFKMtw==";
    private const string ServerToken = "eyJ2IjoxLCJzdGF0dXMiOiJhY3RpdmUiLCJwbGFuIjoicHJlbWl1bSIsImxpY2Vuc2VJZCI6ImxpYy0xIiwia2V5SGludCI6IkFCQ0QiLCJlbWFpbCI6ImNsKioqQGV4ZW1wbGUuZnIiLCJtYWNoaW5lIjoiYWFhYSIsIm1pZCI6IjAxMjM0NTY3ODlhYmNkZWYiLCJub25jZSI6Ik5PTkNFMTIzNDU2Nzg5MDEyMzQ1NiIsImlzc3VlZEF0IjoxNzAwMDAwMDAwLCJ2YWxpZFVudGlsIjoxNzAwNjAwMDAwLCJwdXJjaGFzZWRBdCI6MTY5MDAwMDAwMCwiYWN0aXZhdGlvbnMiOjEsIm1heEFjdGl2YXRpb25zIjozLCJsaWNlbnNlZE1ham9yIjoxfQ==";
    private const string ServerSig = "HPSSAt+0ODrbX8IM77292J6QQw+zhj4nNUhu7/lg+fdBne7DWteNdIGOeZ/uftPou/oLk3yr9ZboHMrlaU7trQ==";

    [Fact]
    public void Token_signed_by_the_node_server_is_accepted_and_tampering_is_rejected()
    {
        Assert.True(LicenseVerifier.TryVerify(ServerToken, ServerSig, ServerPub, out var p, out _));
        Assert.Equal("active", p!.Status);
        Assert.Equal("premium", p.Plan);
        Assert.Equal("0123456789abcdef", p.MachineId);
        Assert.Equal("NONCE1234567890123456", p.Nonce);
        Assert.Equal(1700600000, p.ValidUntil);
        Assert.Equal(3, p.MaxActivations);

        var forged = Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String(ServerToken)).Replace("1700600000", "9999999999")));
        Assert.False(LicenseVerifier.TryVerify(forged, ServerSig, ServerPub, out _, out _));
        Assert.False(LicenseVerifier.TryVerify(ServerToken, ServerSig, FakeServer.NewKey().Pub, out _, out _));
        Assert.False(LicenseVerifier.TryVerify("pas-du-base64", ServerSig, ServerPub, out _, out _));
    }

    [Fact]
    public void Store_config_requires_https_and_a_public_key()
    {
        Assert.False(StoreConfig.Parse(null).IsConfigured);
        Assert.False(StoreConfig.Parse("{}").IsConfigured);
        Assert.False(StoreConfig.Parse("pas du json").IsConfigured);
        Assert.False(StoreConfig.Parse("{\"siteUrl\":\"http://x.fr\",\"publicKey\":\"" + ServerPub + "\"}").IsConfigured);
        Assert.False(StoreConfig.Parse("{\"siteUrl\":\"https://x.fr\",\"publicKey\":\"\"}").IsConfigured);
        var ok = StoreConfig.Parse("{\"siteUrl\":\"https://pulsar.fr/\",\"publicKey\":\"" + ServerPub + "\"}");
        Assert.True(ok.IsConfigured);
        Assert.Equal("https://pulsar.fr/api/x", ok.Url("/api/x"));
    }

    [Fact]
    public void Key_normalization_matches_the_server_rules()
    {
        Assert.Equal("PULS-0123A-BCDEF-GHJKM-NPQRS", LicenseManager.NormalizeKey("puls 0123a bcdef ghjkm npqrs"));
        Assert.Equal("PULS-01111-11111-11111-11111", LicenseManager.NormalizeKey("PULS-OIL11-11111-11111-11111"));
        Assert.Equal("", LicenseManager.NormalizeKey("PULS-1234"));
        Assert.Equal("", LicenseManager.NormalizeKey(null));
    }

    [Fact]
    public async Task Not_configured_store_stays_in_demo_and_refuses_activation()
    {
        var f = new Fixture(configured: false);
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
        Assert.Contains("non configurée", f.Manager.Current.Headline);
        var r = await f.Manager.ActivateAsync("PULS-0123A-BCDEF-GHJKM-NPQRS");
        Assert.False(r.Ok);
        Assert.Equal(0, f.Server.Calls);
    }

    [Fact]
    public async Task Demo_build_with_site_only_can_open_the_site_but_never_unlocks()
    {
        var cfg = StoreConfig.Parse("{\"siteUrl\":\"https://pulsar.test\",\"publicKey\":\"\"}");
        Assert.True(cfg.SiteAvailable);
        Assert.False(cfg.IsConfigured);
        var f = new Fixture(configured: false);
        var m = new LicenseManager(cfg, f.Server, f.Storage, f.MachineId, "PC-TEST", "1.0", () => f.Now);
        m.Load();
        Assert.False(m.IsPremium);
        Assert.Equal("Version Démo", m.Current.Headline);
        Assert.False((await m.ActivateAsync("PULS-0123A-BCDEF-GHJKM-NPQRS")).Ok);
        Assert.Equal(0, f.Server.Calls);
    }

    [Fact]
    public async Task Activation_unlocks_premium_and_survives_a_restart()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
        var bad = await f.Manager.ActivateAsync("n'importe quoi");
        Assert.False(bad.Ok);
        Assert.Equal(0, f.Server.Calls);

        var r = await f.Manager.ActivateAsync(FakeServer.GoodKey);
        Assert.True(r.Ok, r.Message);
        Assert.True(f.Manager.IsPremium);
        Assert.Equal("PULSAR Premium", f.Manager.Current.Headline);
        Assert.Equal("cl***@exemple.fr", f.Manager.Current.Email);

        var again = f.NewManager();            // « redémarrage » : même stockage, aucun accès réseau
        again.Load();
        Assert.True(again.IsPremium);
        Assert.Equal(1, f.Server.Calls);
    }

    [Fact]
    public async Task Unknown_key_and_device_limit_are_reported_without_unlocking()
    {
        var f = new Fixture();
        f.Manager.Load();
        var unknown = await f.Manager.ActivateAsync("PULS-AAAAA-AAAAA-AAAAA-AAAAA");
        Assert.False(unknown.Ok);
        Assert.False(f.Manager.IsPremium);
        f.Server.Mode = "limit";
        var limit = await f.Manager.ActivateAsync(FakeServer.GoodKey);
        Assert.False(limit.Ok);
        Assert.Contains("appareils", limit.Message);
        Assert.False(f.Manager.IsPremium);
        Assert.Null(f.Storage.Content);
    }

    [Fact]
    public async Task A_forged_server_answer_is_rejected()
    {
        var f = new Fixture();
        f.Manager.Load();
        f.Server.Mode = "forged";             // signé avec une autre clé : un faux serveur ne débloque rien
        Assert.False((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        Assert.False(f.Manager.IsPremium);
        f.Server.Mode = "replay";             // bonne signature mais ancien nonce : une réponse rejouée ne débloque rien
        Assert.False((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        Assert.False(f.Manager.IsPremium);
        f.Server.Mode = "othermachine";       // jeton émis pour un autre appareil
        Assert.False((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        Assert.False(f.Manager.IsPremium);
    }

    [Fact]
    public async Task A_copied_license_file_does_not_work_on_another_machine()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        var other = new LicenseManager(f.Config, f.Server, f.Storage, LicenseManager.MachineIdFrom("autre-pc"), "AUTRE", "1.0", () => f.Now);
        other.Load();
        Assert.False(other.IsPremium);
    }

    [Fact]
    public async Task Offline_grace_lasts_seven_days_then_premium_pauses_until_a_successful_check()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);

        f.Now = f.Now.AddHours(30);
        Assert.True(f.Manager.NeedsRefresh);
        f.Server.Mode = "offline";
        var off = await f.Manager.RefreshAsync();
        Assert.False(off.Ok);
        Assert.True(f.Manager.IsPremium);     // hors ligne : toujours Premium pendant la tolérance

        f.Now = f.Now.AddDays(8);
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
        Assert.Contains("7 jours", f.Manager.Current.Detail);

        f.Server.Mode = "ok";
        Assert.True((await f.Manager.RefreshAsync()).Ok);
        Assert.True(f.Manager.IsPremium);
        Assert.False(f.Manager.NeedsRefresh);
    }

    [Fact]
    public async Task Revoked_or_freed_licenses_return_to_demo_and_clear_the_local_copy()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        f.Server.Mode = "revoked";
        var r = await f.Manager.RefreshAsync();
        Assert.False(r.Ok);
        Assert.False(f.Manager.IsPremium);
        Assert.Null(f.Storage.Content);

        var g = new Fixture();
        g.Manager.Load();
        Assert.True((await g.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        g.Server.Mode = "notactivated";
        Assert.False((await g.Manager.RefreshAsync()).Ok);
        Assert.False(g.Manager.IsPremium);
    }

    [Fact]
    public async Task Server_errors_never_remove_a_valid_license()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        f.Server.Mode = "error500";
        Assert.False((await f.Manager.RefreshAsync()).Ok);
        Assert.True(f.Manager.IsPremium);
        f.Server.Mode = "ratelimit";
        Assert.False((await f.Manager.RefreshAsync()).Ok);
        Assert.True(f.Manager.IsPremium);
    }

    [Fact]
    public async Task Deactivation_frees_the_device_and_needs_the_server()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        f.Server.Mode = "offline";
        Assert.False((await f.Manager.DeactivateAsync()).Ok);
        Assert.True(f.Manager.IsPremium);     // l'appareil n'est pas libéré côté serveur : on ne retire pas la licence
        f.Server.Mode = "ok";
        Assert.True((await f.Manager.DeactivateAsync()).Ok);
        Assert.False(f.Manager.IsPremium);
        Assert.Null(f.Storage.Content);
    }

    [Fact]
    public async Task A_clock_set_back_is_detected()
    {
        var f = new Fixture();
        f.Manager.Load();
        Assert.True((await f.Manager.ActivateAsync(FakeServer.GoodKey)).Ok);
        f.Now = f.Now.AddDays(-3);
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
    }

    [Fact]
    public void Corrupted_storage_is_treated_as_no_license()
    {
        var f = new Fixture();
        f.Storage.Content = "{ ceci n'est pas du json";
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
        f.Storage.Content = "{\"Key\":\"PULS-0123A-BCDEF-GHJKM-NPQRS\",\"Token\":\"AAAA\",\"Signature\":\"AAAA\",\"LastCheck\":1}";
        f.Manager.Load();
        Assert.False(f.Manager.IsPremium);
    }

    [Fact]
    public void Diagnostic_mode_unlocks_without_a_license()
    {
        var f = new Fixture();
        f.Manager.Load();
        f.Manager.EnableDiagnosticPremium();
        Assert.True(f.Manager.IsPremium);
    }

    // ---------- Outils de test ----------

    private sealed class Fixture
    {
        public readonly FakeServer Server = new();
        public readonly MemoryStorage Storage = new();
        public readonly StoreConfig Config;
        public DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        public readonly string MachineId = LicenseManager.MachineIdFrom("machine-guid-test");
        public LicenseManager Manager;
        public Fixture(bool configured = true)
        {
            Config = configured ? new StoreConfig { SiteUrl = "https://pulsar.test", PublicKey = Server.Pub } : new StoreConfig();
            Server.Clock = () => Now;
            Manager = NewManager();
        }
        public LicenseManager NewManager() => new(Config, Server, Storage, MachineId, "PC-TEST", "1.0", () => Now);
    }

    private sealed class MemoryStorage : ILicenseStorage
    {
        public string? Content;
        public string? Load() => Content;
        public void Save(string content) => Content = content;
        public void Clear() => Content = null;
    }

    /// <summary>Imite le serveur : même format de jeton et de signature que le vrai (voir site/functions/_lib/license.js).</summary>
    private sealed class FakeServer : ILicenseTransport
    {
        public const string GoodKey = "PULS-0123A-BCDEF-GHJKM-NPQRS";
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsa _otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public Func<DateTimeOffset> Clock = () => DateTimeOffset.UtcNow;
        public string Mode = "ok";
        public int Calls;
        public string Pub => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());
        public static (string Pub, ECDsa Key) NewKey() { var k = ECDsa.Create(ECCurve.NamedCurves.nistP256); return (Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()), k); }

        public Task<TransportResponse> PostAsync(string path, string json, CancellationToken ct)
        {
            Calls++;
            if (Mode == "offline") throw new HttpRequestException("hors ligne");
            if (Mode == "error500") return Task.FromResult(new TransportResponse(500, "{\"error\":\"server_error\",\"message\":\"Erreur interne.\"}"));
            if (Mode == "ratelimit") return Task.FromResult(new TransportResponse(429, "{\"error\":\"rate_limited\",\"message\":\"Trop de tentatives.\"}"));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (path.EndsWith("deactivate")) return Task.FromResult(new TransportResponse(200, "{\"ok\":true}"));
            if (root.GetProperty("key").GetString() != GoodKey)
                return Task.FromResult(new TransportResponse(404, "{\"error\":\"invalid_key\",\"message\":\"Clé de licence inconnue.\"}"));
            if (Mode == "limit") return Task.FromResult(new TransportResponse(409, "{\"error\":\"limit_reached\",\"message\":\"Cette licence est déjà activée sur un autre appareil.\"}"));
            if (Mode == "revoked") return Task.FromResult(new TransportResponse(403, "{\"error\":\"revoked\",\"message\":\"Licence désactivée.\"}"));
            if (Mode == "notactivated") return Task.FromResult(new TransportResponse(409, "{\"error\":\"not_activated\",\"message\":\"Appareil non activé.\"}"));

            var machineId = root.GetProperty("machineId").GetString()!;
            var nonce = Mode == "replay" ? "ANCIENNONCEANCIENNONCE" : root.GetProperty("nonce").GetString()!;
            var mid = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Mode == "othermachine" ? "ffff" : machineId))).ToLowerInvariant()[..16];
            var t = Clock().ToUnixTimeSeconds();
            var payload = JsonSerializer.Serialize(new
            {
                v = 1, status = "active", plan = "premium", licenseId = "lic-1", keyHint = "NPQRS"[1..], email = "cl***@exemple.fr", machine = "aaaa", mid, nonce,
                issuedAt = t, validUntil = t + 7 * 24 * 3600, purchasedAt = t - 1000, activations = 1, maxActivations = 3, licensedMajor = 1,
            });
            var bytes = Encoding.UTF8.GetBytes(payload);
            var signer = Mode == "forged" ? _otherKey : _key;
            var sig = signer.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return Task.FromResult(new TransportResponse(200, JsonSerializer.Serialize(new { token = Convert.ToBase64String(bytes), signature = Convert.ToBase64String(sig) })));
        }
    }
}
