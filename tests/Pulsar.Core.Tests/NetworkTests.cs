using System.Net;
using Pulsar.Core.Localization;
using Pulsar.Core.Network;
using Xunit;

namespace Pulsar.Core.Tests;

public class PingWindowTests
{
    [Fact]
    public void Empty_window_has_no_values()
    {
        var s = new PingWindow().Stats();
        Assert.False(s.HasData);
        Assert.Null(s.AvgMs);
        Assert.Null(s.JitterMs);
    }

    [Fact]
    public void Average_min_max_and_jitter_come_from_real_samples()
    {
        var w = new PingWindow();
        foreach (var v in new double[] { 10, 20, 10, 20 }) w.Add(v);
        var s = w.Stats();
        Assert.Equal(15, s.AvgMs!.Value, 6);
        Assert.Equal(10, s.MinMs);
        Assert.Equal(20, s.MaxMs);
        Assert.Equal(10, s.JitterMs!.Value, 6);   // |20-10| trois fois, moyenne = 10
        Assert.Equal(0, s.LossPercent);
        Assert.Equal(20, s.LastMs);
    }

    [Fact]
    public void Lost_pings_count_as_loss_and_never_as_zero_latency()
    {
        var w = new PingWindow();
        w.Add(10); w.Add(null); w.Add(30); w.Add(null);
        var s = w.Stats();
        Assert.Equal(4, s.Sent);
        Assert.Equal(2, s.Lost);
        Assert.Equal(50, s.LossPercent);
        Assert.Equal(20, s.AvgMs!.Value, 6);
        Assert.Equal(20, s.JitterMs!.Value, 6);
    }

    [Fact]
    public void All_lost_is_unreachable_with_no_latency()
    {
        var w = new PingWindow();
        w.Add(null); w.Add(null);
        var s = w.Stats();
        Assert.True(s.Unreachable);
        Assert.Null(s.AvgMs);
    }

    [Fact]
    public void Window_keeps_only_the_most_recent_samples()
    {
        var w = new PingWindow(3);
        for (var i = 1; i <= 5; i++) w.Add(i);
        Assert.Equal(new double?[] { 3, 4, 5 }, w.Samples());
    }

    [Theory]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    public void Invalid_values_are_treated_as_lost(double v)
    {
        var w = new PingWindow();
        w.Add(v);
        Assert.Equal(1, w.Stats().Lost);
    }

    [Fact]
    public void Quality_follows_documented_thresholds()
    {
        PingStats S(double avg, double jitter, int sent = 100, int lost = 0) => new(sent, lost, avg, avg, avg, avg, jitter);
        Assert.Equal(NetworkQuality.Unknown, NetworkQualityRules.Classify(PingStats.Empty));
        Assert.Equal(NetworkQuality.Excellent, NetworkQualityRules.Classify(S(15, 2)));
        Assert.Equal(NetworkQuality.Good, NetworkQualityRules.Classify(S(50, 3)));
        Assert.Equal(NetworkQuality.Fair, NetworkQualityRules.Classify(S(20, 25)));
        Assert.Equal(NetworkQuality.Fair, NetworkQualityRules.Classify(S(20, 2, lost: 2)));
        Assert.Equal(NetworkQuality.Poor, NetworkQualityRules.Classify(S(20, 2, lost: 6)));
        Assert.Equal(NetworkQuality.Poor, NetworkQualityRules.Classify(S(200, 2)));
        Assert.Equal(NetworkQuality.Poor, NetworkQualityRules.Classify(new PingStats(10, 10, null, null, null, null, null)));
    }
}

public class ThroughputTests
{
    [Fact]
    public void One_megabyte_per_second_is_eight_megabits()
    {
        var t = ThroughputCalculator.Compute(new TransferSample(0, 0, 1000), new TransferSample(1_000_000, 250_000, 2000));
        Assert.NotNull(t);
        Assert.Equal(8, t!.Value.DownMbps, 6);
        Assert.Equal(2, t.Value.UpMbps, 6);
    }

    [Fact]
    public void Counter_reset_or_zero_interval_gives_no_value()
    {
        Assert.Null(ThroughputCalculator.Compute(new TransferSample(500, 500, 1000), new TransferSample(100, 600, 2000)));
        Assert.Null(ThroughputCalculator.Compute(new TransferSample(0, 0, 1000), new TransferSample(10, 10, 1000)));
    }
}

public class DnsProbeTests
{
    [Fact]
    public void Query_packet_has_the_expected_layout()
    {
        var q = DnsProbe.BuildQuery(0x1234, "www.example.com");
        Assert.Equal(0x12, q[0]); Assert.Equal(0x34, q[1]);
        Assert.Equal(0x01, q[2]); Assert.Equal(0x00, q[3]);   // récursion demandée
        Assert.Equal(1, q[5]);                                // une question
        Assert.Equal(3, q[12]);                               // « www »
        Assert.Equal((byte)'w', q[13]);
        Assert.Equal(0, q[^5]);                               // fin du nom
        Assert.Equal(1, q[^3]); Assert.Equal(1, q[^1]);       // type A, classe IN
    }

    [Theory]
    [InlineData("")]
    [InlineData("a..b")]
    public void Invalid_names_are_refused(string host) =>
        Assert.Throws<ArgumentException>(() => DnsProbe.BuildQuery(1, host));

    [Fact]
    public void Response_is_recognized_only_for_the_right_id()
    {
        var resp = new byte[] { 0x12, 0x34, 0x81, 0x80, 0, 1, 0, 2, 0, 0, 0, 0 };
        Assert.True(DnsProbe.TryParseResponse(resp, resp.Length, 0x1234, out var rcode, out var answers));
        Assert.Equal(0, rcode);
        Assert.Equal(2, answers);
        Assert.False(DnsProbe.TryParseResponse(resp, resp.Length, 0x9999, out _, out _));
        var query = new byte[] { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        Assert.False(DnsProbe.TryParseResponse(query, query.Length, 0x1234, out _, out _));   // une requête n'est pas une réponse
        Assert.False(DnsProbe.TryParseResponse(new byte[4], 4, 0, out _, out _));
    }

    [Fact]
    public void Error_response_reports_its_code()
    {
        var resp = new byte[] { 0, 7, 0x81, 0x83, 0, 1, 0, 0, 0, 0, 0, 0 };   // NXDOMAIN
        Assert.True(DnsProbe.TryParseResponse(resp, resp.Length, 7, out var rcode, out _));
        Assert.Equal(3, rcode);
    }

    [Fact]
    public void Median_ignores_missing_values()
    {
        Assert.Equal(20, DnsProbe.Median(new double?[] { 10, null, 30, 20 }));
        Assert.Equal(15, DnsProbe.Median(new double?[] { 10, 20 }));
        Assert.Null(DnsProbe.Median(new double?[] { null, null }));
    }

    [Fact]
    public async Task Unreachable_server_gives_no_value_instead_of_a_fake_number()
    {
        // Documentation (RFC 5737) : adresse non routable, aucune réponse possible.
        var t = await DnsProbe.MeasureAsync(IPAddress.Parse("192.0.2.1"), "example.com", TimeSpan.FromMilliseconds(300));
        Assert.Null(t);
    }
}

public class WifiParserTests
{
    private const string French = @"
Il y a 1 interface sur le système :

    Nom                    : Wi-Fi
    Description            : Intel(R) Wi-Fi 6 AX201 160MHz
    État                   : connecté
    SSID                   : MaBox-5G
    BSSID                  : aa:bb:cc:dd:ee:ff
    Type de réseau         : Infrastructure
    Type de radio          : 802.11ax
    Authentification       : WPA2-Personnel
    Canal                  : 36
    Vitesse de réception (Mbits/s)  : 866,7
    Vitesse de transmission (Mbits/s) : 780
    Signal                 : 91%
";

    private const string English = @"
    Name                   : Wi-Fi
    State                  : connected
    SSID                   : HomeNet
    BSSID                  : 11:22:33:44:55:66
    Radio type             : 802.11ac
    Channel                : 6
    Receive rate (Mbps)    : 300
    Transmit rate (Mbps)   : 270.5
    Signal                 : 72%
";

    [Fact]
    public void French_output_is_parsed()
    {
        var w = WifiParser.Parse(French);
        Assert.NotNull(w);
        Assert.Equal("MaBox-5G", w!.Ssid);   // pas le BSSID
        Assert.Equal(91, w.SignalPercent);
        Assert.Equal("802.11ax", w.RadioType);
        Assert.Equal(36, w.Channel);
        Assert.Equal(866.7, w.ReceiveMbps!.Value, 6);
        Assert.Equal(780, w.TransmitMbps!.Value, 6);
    }

    [Fact]
    public void English_output_is_parsed()
    {
        var w = WifiParser.Parse(English);
        Assert.NotNull(w);
        Assert.Equal("HomeNet", w!.Ssid);
        Assert.Equal(72, w.SignalPercent);
        Assert.Equal(6, w.Channel);
        Assert.Equal(270.5, w.TransmitMbps!.Value, 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Le service de configuration automatique de réseau local sans fil n'est pas en cours d'exécution.")]
    public void No_wifi_gives_null(string? text) => Assert.Null(WifiParser.Parse(text));
}

public class NetworkAdaptersTests
{
    private static AdapterInfo A(string name, AdapterKind kind, long speed, string? gw = "192.168.1.1", bool up = true, string desc = "") =>
        new(name, name, desc.Length > 0 ? desc : name, kind, speed, "192.168.1.20", gw, new[] { "192.168.1.1" }, up);

    [Fact]
    public void Primary_adapter_is_the_physical_one_with_a_gateway()
    {
        var list = new[]
        {
            A("vEthernet (Default Switch)", AdapterKind.Ethernet, 10_000_000_000),
            A("Wi-Fi", AdapterKind.WiFi, 866_000_000),
            A("Ethernet", AdapterKind.Ethernet, 1_000_000_000),
            A("Ethernet 2", AdapterKind.Ethernet, 1_000_000_000, gw: null),
        };
        Assert.Equal("Ethernet", NetworkAdapters.PickPrimary(list)!.Name);
    }

    [Fact]
    public void Down_adapters_and_missing_gateways_are_ignored()
    {
        Assert.Null(NetworkAdapters.PickPrimary(new[] { A("Ethernet", AdapterKind.Ethernet, 1_000_000_000, up: false) }));
        Assert.Null(NetworkAdapters.PickPrimary(Array.Empty<AdapterInfo>()));
    }
}

public class NetworkDiagnosisTests
{
    private static PingStats Stats(double avg, double jitter, int sent = 60, int lost = 0) => new(sent, lost, avg, avg, avg, avg, jitter);

    private static NetworkInputs Inputs(AdapterKind kind = AdapterKind.Ethernet, PingStats? gw = null, PingStats? net = null,
        int? wifi = null, IReadOnlyList<DnsResult>? dns = null, string? tcp = "Normal", bool? eee = null, Throughput? thr = null, long link = 1_000_000_000) =>
        new(kind, gw ?? Stats(1, 0.5), net ?? Stats(15, 2), wifi, dns ?? Array.Empty<DnsResult>(), tcp, eee, thr, link);

    [Fact]
    public void Healthy_connection_reports_no_problem()
    {
        var f = NetworkDiagnosis.Analyze(Inputs());
        Assert.Single(f);
        Assert.Equal(FindingSeverity.Ok, f[0].Severity);
    }

    [Fact]
    public void No_measure_yet_is_said_plainly()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(net: PingStats.Empty));
        Assert.Equal(FindingSeverity.Info, f.Single().Severity);
    }

    [Fact]
    public void Internet_down_but_box_up_blames_provider_not_local_link()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(net: new PingStats(10, 10, null, null, null, null, null)));
        var p = Assert.Single(f);
        Assert.Equal(FindingSeverity.Problem, p.Severity);
        Assert.Contains("box", p.Title);
        Assert.Contains("opérateur", p.Explanation);
    }

    [Fact]
    public void Loss_toward_the_box_is_a_local_problem()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(AdapterKind.WiFi, gw: Stats(3, 1, lost: 3), net: Stats(20, 3, lost: 3)));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Problem && x.Explanation.Contains("local"));
        Assert.DoesNotContain(f, x => x.Title.Contains("vers Internet"));   // pas de double alerte
    }

    [Fact]
    public void Loss_only_beyond_the_box_is_attributed_to_the_line()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(net: Stats(20, 3, lost: 6)));
        var p = Assert.Single(f);
        Assert.Equal(FindingSeverity.Problem, p.Severity);
        Assert.Contains("après elle", p.Explanation);
    }

    [Fact]
    public void High_jitter_is_reported_with_cause()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(net: Stats(30, 45)));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Problem && x.Title.StartsWith("Gigue"));
    }

    [Fact]
    public void Weak_wifi_signal_is_reported()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(AdapterKind.WiFi, wifi: 25));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Problem && x.Title.Contains("Wi-Fi"));
        Assert.Empty(NetworkDiagnosis.Analyze(Inputs(AdapterKind.Ethernet, wifi: 25)).Where(x => x.Title.Contains("Wi-Fi")));
    }

    [Fact]
    public void Saturated_link_is_reported_only_above_the_threshold()
    {
        Assert.Contains(NetworkDiagnosis.Analyze(Inputs(thr: new Throughput(900, 5))), x => x.Title.Contains("saturée"));
        Assert.DoesNotContain(NetworkDiagnosis.Analyze(Inputs(thr: new Throughput(300, 5))), x => x.Title.Contains("saturée"));
        Assert.DoesNotContain(NetworkDiagnosis.Analyze(Inputs(thr: new Throughput(12, 1), link: 10_000_000)), x => x.Title.Contains("saturée")); // sous 20 Mbit/s : bruit
    }

    [Fact]
    public void Faster_dns_is_suggested_only_when_the_gain_is_real()
    {
        DnsResult D(string n, double ms, bool cur = false) => new(n, "1.1.1.1", ms, 6, 6, cur);
        var big = NetworkDiagnosis.Analyze(Inputs(dns: new[] { D("Box", 80, true), D("Cloudflare", 12) }));
        Assert.Contains(big, x => x.Title.Contains("DNS plus rapide") && x.Title.Contains("Cloudflare"));
        var small = NetworkDiagnosis.Analyze(Inputs(dns: new[] { D("Box", 20, true), D("Cloudflare", 12) }));
        Assert.DoesNotContain(small, x => x.Title.Contains("DNS"));
    }

    [Fact]
    public void Dead_current_dns_is_a_problem()
    {
        var dns = new[] { new DnsResult("Box", "192.168.1.1", null, 0, 6, true), new DnsResult("Cloudflare", "1.1.1.1", 15, 6, 6, false) };
        var f = NetworkDiagnosis.Analyze(Inputs(dns: dns));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Problem && x.Title.Contains("DNS"));
    }

    [Fact]
    public void Disabled_tcp_autotuning_and_eee_are_flagged_but_never_changed()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(tcp: "Disabled", eee: true));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Warning && x.Title.Contains("TCP"));
        Assert.Contains(f, x => x.Severity == FindingSeverity.Info && x.Title.Contains("EEE"));
    }

    [Fact]
    public void English_diagnosis_contains_no_french_leftovers()
    {
        Loc.SetLanguage("en");
        try
        {
            var dns = new[] { new DnsResult("Box", "192.168.1.1", 80, 6, 6, true), new DnsResult("Cloudflare", "1.1.1.1", 12, 6, 6, false) };
            var scenarios = new[]
            {
                Inputs(AdapterKind.WiFi, gw: Stats(30, 25, lost: 3), net: Stats(170, 45, lost: 6), wifi: 25, dns: dns, tcp: "Disabled", eee: true, thr: new Throughput(900, 5)),
                Inputs(net: new PingStats(10, 10, null, null, null, null, null)),
                Inputs(AdapterKind.WiFi, gw: new PingStats(10, 10, null, null, null, null, null), net: new PingStats(10, 10, null, null, null, null, null)),
                Inputs(AdapterKind.Ethernet, gw: Stats(40, 1), net: Stats(90, 25), dns: new[] { new DnsResult("Box", "x", null, 0, 6, true), new DnsResult("CF", "1.1.1.1", 15, 6, 6, false) }),
                Inputs(AdapterKind.Ethernet, dns: new[] { new DnsResult("Box", "x", 90, 6, 6, true), new DnsResult("CF", "1.1.1.1", 95, 6, 6, false) }),
                Inputs(net: PingStats.Empty),
                Inputs(),
            };
            foreach (var s in scenarios)
                foreach (var f in NetworkDiagnosis.Analyze(s))
                    foreach (var text in new[] { f.Title, f.Explanation, f.Advice })
                        Assert.DoesNotMatch("[éèêàùçôîï]|votre |Votre |vers |Pertes|Gigue|Latence|Rapprochez|Vérifiez", text);
        }
        finally { Loc.SetLanguage("fr"); }
    }
}

public class CoverMatchingTests
{
    [Theory]
    [InlineData("Rocket League®", "Rocket League", true)]
    [InlineData("Ghost Recon Breakpoint", "Tom Clancy's Ghost Recon® Breakpoint", true)]
    [InlineData("Minecraft", "Minecraft Dungeons", false)]
    [InlineData("Fortnite", "Fortnite Festival", false)]
    [InlineData("", "Rocket League", false)]
    [InlineData("GT", "GT", false)]
    [InlineData("Grand Theft Auto V", "Grand Theft Auto V Legacy", true)]
    [InlineData("Grand Theft Auto V", "Grand Theft Auto V Enhanced", true)]
    [InlineData("Grand Theft Auto V", "Grand Theft Auto VI", false)]
    public void Strict_matching(string wanted, string candidate, bool expected) =>
        Assert.Equal(expected, Pulsar.Core.Gaming.CoverMatching.IsSameGame(wanted, candidate));

    [Fact]
    public void Gta_is_searched_by_its_official_title() =>
        Assert.Equal("Grand Theft Auto V", Pulsar.Core.Gaming.CoverMatching.SearchTerm("gta5", "GTA V / GTA RP"));

    [Fact]
    public void Steam_app_id_is_read_from_cdn_url()
    {
        Assert.Equal("1234", Pulsar.Core.Gaming.CoverMatching.SteamAppIdFromUrl("https://cdn.cloudflare.steamstatic.com/steam/apps/1234/library_600x900.jpg"));
        Assert.Null(Pulsar.Core.Gaming.CoverMatching.SteamAppIdFromUrl("https://example.com/x.jpg"));
        Assert.Null(Pulsar.Core.Gaming.CoverMatching.SteamAppIdFromUrl(null));
    }
}

public class FpsAdvisorTests
{
    private static Pulsar.Core.Analysis.FpsCheckInputs Inputs(int? cur = null, int? max = null, int? cfg = null, int? rated = null, int? mods = null,
        bool laptop = false, bool battery = false, Pulsar.Core.Analysis.PowerPlanKind plan = Pulsar.Core.Analysis.PowerPlanKind.HighPerformance,
        bool dual = false, params Pulsar.Core.Analysis.GameDriveInfo[] drives) =>
        new(cur, max, cfg, rated, mods, laptop, battery, plan, dual, drives);

    private static string[] Ids(Pulsar.Core.Analysis.FpsCheckInputs i) => Pulsar.Core.Analysis.FpsAdvisor.Analyze(i).Select(f => f.Id).ToArray();

    [Fact]
    public void Nothing_is_invented_when_nothing_is_known() => Assert.Empty(Ids(Inputs()));

    [Fact]
    public void Well_configured_pc_gets_no_finding() =>
        Assert.Empty(Ids(Inputs(cur: 144, max: 144, cfg: 3200, rated: 3200, mods: 2)));

    [Fact]
    public void Display_below_its_maximum_is_high_impact_and_fixable()
    {
        var f = Pulsar.Core.Analysis.FpsAdvisor.Analyze(Inputs(cur: 60, max: 144)).Single();
        Assert.Equal("display.refresh", f.Id);
        Assert.Equal(Pulsar.Core.Analysis.FpsImpact.High, f.Impact);
        Assert.Equal(Pulsar.Core.Analysis.FpsFixKind.Auto, f.FixKind);
        Assert.Equal("display.refresh-rate", f.FixOptimizationId);
        Assert.Contains("60 Hz", f.Found); Assert.Contains("144 Hz", f.Found);
    }

    [Fact]
    public void Small_refresh_difference_is_not_worth_reporting() => Assert.Empty(Ids(Inputs(cur: 60, max: 75)));

    [Fact]
    public void Ram_running_below_rated_speed_is_reported_as_manual_bios_change()
    {
        var f = Pulsar.Core.Analysis.FpsAdvisor.Analyze(Inputs(cfg: 2133, rated: 3200)).Single();
        Assert.Equal("ram.profile", f.Id);
        Assert.Equal(Pulsar.Core.Analysis.FpsFixKind.Manual, f.FixKind);
        Assert.Null(f.FixOptimizationId);
    }

    [Fact]
    public void Ram_close_to_rated_speed_is_fine() => Assert.Empty(Ids(Inputs(cfg: 3000, rated: 3200)));

    [Fact]
    public void Single_module_only_matters_on_a_desktop()
    {
        Assert.Contains("ram.single", Ids(Inputs(mods: 1)));
        Assert.DoesNotContain("ram.single", Ids(Inputs(mods: 1, laptop: true)));
    }

    [Fact]
    public void Power_saver_plugged_in_is_high_impact_but_not_on_battery()
    {
        Assert.Contains("power.saver", Ids(Inputs(plan: Pulsar.Core.Analysis.PowerPlanKind.PowerSaver)));
        Assert.Empty(Ids(Inputs(plan: Pulsar.Core.Analysis.PowerPlanKind.PowerSaver, battery: true)));
    }

    [Fact]
    public void Balanced_plan_is_only_a_low_impact_suggestion()
    {
        var f = Pulsar.Core.Analysis.FpsAdvisor.Analyze(Inputs(plan: Pulsar.Core.Analysis.PowerPlanKind.Balanced)).Single();
        Assert.Equal(Pulsar.Core.Analysis.FpsImpact.Low, f.Impact);
        Assert.Equal("power.high-performance", f.FixOptimizationId);
    }

    [Fact]
    public void Games_on_hdd_and_dual_gpu_laptop_are_listed_most_important_first()
    {
        var i = Inputs(cur: 60, max: 144, laptop: true, dual: true, drives: new Pulsar.Core.Analysis.GameDriveInfo("Forza", true));
        var ids = Ids(i);
        Assert.Equal(new[] { "display.refresh", "storage.hdd", "gpu.dual" }, ids);
    }

    [Fact]
    public void Games_on_ssd_are_not_reported() =>
        Assert.Empty(Ids(Inputs(drives: new Pulsar.Core.Analysis.GameDriveInfo("Forza", false))));
}

public class DisplayAndGpuTests
{
    private static Pulsar.Core.Analysis.DisplayMode M(int w, int h, int hz, int bpp = 32, bool il = false) => new(w, h, bpp, hz, il);

    [Fact]
    public void Max_refresh_is_taken_at_the_current_resolution_only()
    {
        var cur = M(1920, 1080, 60);
        var modes = new[] { M(1920, 1080, 60), M(1920, 1080, 144), M(1920, 1080, 120), M(2560, 1440, 240), M(1920, 1080, 165, 16), M(1920, 1080, 200, 32, true) };
        Assert.Equal(144, Pulsar.Core.Analysis.DisplayModes.MaxHzFor(cur, modes));
    }

    [Fact]
    public void Default_hardware_frequency_value_is_ignored() =>
        Assert.Null(Pulsar.Core.Analysis.DisplayModes.MaxHzFor(M(1920, 1080, 60), new[] { M(1920, 1080, 0), M(1920, 1080, 1) }));

    [Theory]
    [InlineData("Intel(R) UHD Graphics 630", true, false)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", true, false)]
    [InlineData("AMD Radeon(TM) Graphics", true, false)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", false, true)]
    [InlineData("AMD Radeon RX 7800 XT", false, true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", false, true)]
    [InlineData("Microsoft Basic Display Adapter", false, false)]
    [InlineData("", false, false)]
    public void Gpus_are_classified(string name, bool integrated, bool discrete)
    {
        Assert.Equal(integrated, Pulsar.Core.Analysis.GpuClassifier.IsIntegrated(name));
        Assert.Equal(discrete, Pulsar.Core.Analysis.GpuClassifier.IsDiscrete(name));
    }
}

public class BufferbloatTests
{
    private static double[] S(params double[] v) => v;

    [Theory]
    [InlineData(0, BloatGrade.None)]
    [InlineData(29, BloatGrade.None)]
    [InlineData(30, BloatGrade.Mild)]
    [InlineData(99, BloatGrade.Mild)]
    [InlineData(100, BloatGrade.Moderate)]
    [InlineData(199, BloatGrade.Moderate)]
    [InlineData(200, BloatGrade.Severe)]
    public void Grade_follows_the_extra_latency(double extra, BloatGrade expected) => Assert.Equal(expected, BufferbloatRules.Grade(extra));

    [Fact]
    public void Too_few_samples_give_no_conclusion()
    {
        Assert.Null(BufferbloatRules.Median(S(10, 11, 12)));
        Assert.Null(BufferbloatRules.Evaluate(S(10, 11, 12), S(50, 60, 70, 80, 90), "x"));
        Assert.Null(BufferbloatRules.Evaluate(S(10, 11, 12, 13, 14), S(50), "x"));
    }

    [Fact]
    public void Median_ignores_one_stray_ping()
    {
        Assert.Equal(12, BufferbloatRules.Median(S(10, 11, 12, 13, 900)));
        Assert.Equal(11.5, BufferbloatRules.Median(S(10, 11, 12, 13, 900, 8)));
    }

    [Fact]
    public void Evaluate_and_worst_pick_the_most_loaded_direction()
    {
        var down = BufferbloatRules.Evaluate(S(10, 10, 10, 10, 10), S(25, 25, 25, 25, 25), "down")!;
        var up = BufferbloatRules.Evaluate(S(10, 10, 10, 10, 10), S(250, 250, 250, 250, 250), "up")!;
        Assert.Equal(15, down.ExtraMs);
        Assert.Equal(BloatGrade.Severe, up.Grade);
        Assert.Same(up, BufferbloatRules.Worst(down, up, null));
        Assert.Null(BufferbloatRules.Worst(null, null));
    }

    [Fact]
    public void Loaded_faster_than_idle_never_gives_a_negative_extra() =>
        Assert.Equal(0, new BloatResult(20, 15, "x").ExtraMs);

    [Fact]
    public void Only_sync_apps_and_torrent_clients_are_pausable()
    {
        Assert.True(PausableApps.IsPausable("OneDrive"));
        Assert.True(PausableApps.IsPausable("qbittorrent"));
        foreach (var launcher in new[] { "steam", "EpicGamesLauncher", "Battle.net", "discord", "explorer", "svchost" })
            Assert.False(PausableApps.IsPausable(launcher), launcher);
        Assert.Equal("OneDrive", PausableApps.Friendly("onedrive"));
    }

    private static NetworkInputs Inputs(BloatResult? bloat = null, IReadOnlyList<string>? apps = null, AdapterKind kind = AdapterKind.Ethernet, int? channel = null) =>
        new(kind, new PingStats(60, 0, 1, 1, 1, 1, 0.5), new PingStats(60, 0, 15, 15, 15, 15, 2), null, Array.Empty<DnsResult>(), "Normal", null, null,
            1_000_000_000, bloat, apps, channel);

    [Fact]
    public void Severe_bufferbloat_is_a_problem_and_points_to_the_router()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(new BloatResult(15, 300, "un envoi")));
        var bloat = Assert.Single(f, x => x.Severity == FindingSeverity.Problem);
        Assert.Contains("SQM", bloat.Advice);
    }

    [Fact]
    public void Mild_bufferbloat_is_informational_and_none_adds_nothing()
    {
        Assert.Contains(NetworkDiagnosis.Analyze(Inputs(new BloatResult(15, 55, "x"))), x => x.Severity == FindingSeverity.Info);
        var clean = NetworkDiagnosis.Analyze(Inputs(new BloatResult(15, 20, "x")));
        Assert.Single(clean);
        Assert.Equal(FindingSeverity.Ok, clean[0].Severity);
    }

    [Fact]
    public void Running_sync_apps_are_listed()
    {
        var f = NetworkDiagnosis.Analyze(Inputs(apps: new[] { "OneDrive", "qBittorrent" }));
        Assert.Contains(f, x => x.Title.Contains("OneDrive") && x.Title.Contains("qBittorrent"));
    }

    [Fact]
    public void Wifi_on_2_4_ghz_is_flagged_but_5_ghz_and_ethernet_are_not()
    {
        Assert.Contains(NetworkDiagnosis.Analyze(Inputs(kind: AdapterKind.WiFi, channel: 6)), x => x.Title.Contains("2,4"));
        Assert.DoesNotContain(NetworkDiagnosis.Analyze(Inputs(kind: AdapterKind.WiFi, channel: 36)), x => x.Title.Contains("2,4"));
        Assert.DoesNotContain(NetworkDiagnosis.Analyze(Inputs(kind: AdapterKind.Ethernet, channel: 6)), x => x.Title.Contains("2,4"));
    }

    [Fact]
    public void Only_the_performance_profile_raises_game_priority()
    {
        Assert.True(Pulsar.Core.Gaming.GameProfiles.RaisesPriority(Pulsar.Core.Gaming.GameProfileKind.Performance));
        foreach (var k in new[] { Pulsar.Core.Gaming.GameProfileKind.Balanced, Pulsar.Core.Gaming.GameProfileKind.Quality, Pulsar.Core.Gaming.GameProfileKind.Custom })
            Assert.False(Pulsar.Core.Gaming.GameProfiles.RaisesPriority(k));
    }
}

public class FpsAdvisorExtraTests
{
    private static Pulsar.Core.Analysis.FpsCheckInputs Base(int? driverAge = null, bool noDriver = false, bool? hvci = null,
        IReadOnlyList<Pulsar.Core.Analysis.DriveSpace>? drives = null, int? cpuT = null, int? cpuL = null, int? gpuT = null, int? gpuL = null) =>
        new(null, null, null, null, null, false, false, Pulsar.Core.Analysis.PowerPlanKind.HighPerformance, false, Array.Empty<Pulsar.Core.Analysis.GameDriveInfo>(),
            driverAge, noDriver, hvci, drives, cpuT, cpuL, gpuT, gpuL);

    private static string[] Ids(Pulsar.Core.Analysis.FpsCheckInputs i) => Pulsar.Core.Analysis.FpsAdvisor.Analyze(i).Select(f => f.Id).ToArray();

    [Fact]
    public void Old_driver_is_flagged_but_a_recent_one_is_not()
    {
        Assert.Contains("gpu.driver", Ids(Base(driverAge: 500)));
        Assert.Empty(Ids(Base(driverAge: 120)));
        Assert.Empty(Ids(Base(driverAge: 364)));
        Assert.Contains("gpu.driver", Ids(Base(driverAge: 365)));
    }

    [Fact]
    public void Basic_display_driver_is_high_impact_and_replaces_the_age_finding()
    {
        var f = Pulsar.Core.Analysis.FpsAdvisor.Analyze(Base(driverAge: 900, noDriver: true)).Single();
        Assert.Equal("gpu.nodriver", f.Id);
        Assert.Equal(Pulsar.Core.Analysis.FpsImpact.High, f.Impact);
    }

    [Fact]
    public void Memory_integrity_is_only_information_and_never_auto_fixed()
    {
        var f = Pulsar.Core.Analysis.FpsAdvisor.Analyze(Base(hvci: true)).Single();
        Assert.Equal("security.hvci", f.Id);
        Assert.Equal(Pulsar.Core.Analysis.FpsFixKind.Manual, f.FixKind);
        Assert.Equal(Pulsar.Core.Analysis.FpsImpact.Low, f.Impact);
        Assert.Empty(Ids(Base(hvci: false)));
        Assert.Empty(Ids(Base(hvci: null)));
    }

    [Fact]
    public void Full_disks_are_flagged_by_percent_or_by_gigabytes()
    {
        Assert.Contains("disk.low", Ids(Base(drives: new[] { new Pulsar.Core.Analysis.DriveSpace("C:", 5, 40, true) })));
        Assert.Contains("disk.low", Ids(Base(drives: new[] { new Pulsar.Core.Analysis.DriveSpace("D:", 30, 15, false) })));
        Assert.Empty(Ids(Base(drives: new[] { new Pulsar.Core.Analysis.DriveSpace("C:", 40, 200, true) })));
    }

    [Fact]
    public void Hot_cpu_is_flagged_at_the_limit_or_when_idle_but_not_under_normal_load()
    {
        Assert.Contains("thermal.cpu", Ids(Base(cpuT: 96, cpuL: 100)));
        Assert.Contains("thermal.cpu", Ids(Base(cpuT: 85, cpuL: 5)));
        Assert.Empty(Ids(Base(cpuT: 85, cpuL: 90)));   // chaud mais en plein effort : normal
        Assert.Empty(Ids(Base(cpuT: 45, cpuL: 3)));
        Assert.Empty(Ids(Base(cpuT: 85)));             // charge inconnue : pas de conclusion hâtive sous 95 °C
    }

    [Fact]
    public void Hot_gpu_is_flagged_but_normal_temperatures_are_not()
    {
        Assert.Contains("thermal.gpu", Ids(Base(gpuT: 92, gpuL: 99)));
        Assert.Contains("thermal.gpu", Ids(Base(gpuT: 75, gpuL: 2)));
        Assert.Empty(Ids(Base(gpuT: 72, gpuL: 99)));
        Assert.Empty(Ids(Base(gpuT: 40, gpuL: 1)));
    }
}

public class PeripheralRulesTests
{
    private static List<double> Steady(double intervalMs, int count) => Enumerable.Range(0, count).Select(i => i * intervalMs).ToList();

    [Theory]
    [InlineData(1.0, 1000)]
    [InlineData(2.0, 500)]
    [InlineData(4.0, 250)]
    [InlineData(8.0, 125)]
    [InlineData(0.125, 8000)]
    public void Polling_rate_is_found_from_steady_reports(double interval, int expected)
    {
        var e = Pulsar.Core.Peripherals.PollingRate.Estimate(Steady(interval, 200))!;
        Assert.Equal(expected, e.NearestStandardHz);
        Assert.InRange(e.Hz, expected * 0.99, expected * 1.01);
    }

    [Fact]
    public void Polling_rate_needs_enough_continuous_movement()
    {
        Assert.Null(Pulsar.Core.Peripherals.PollingRate.Estimate(Steady(1, 10)));
        Assert.Null(Pulsar.Core.Peripherals.PollingRate.Estimate(new List<double>()));
        // Une souris qui s'arrête (écarts de 500 ms) ne fournit aucun intervalle exploitable.
        Assert.Null(Pulsar.Core.Peripherals.PollingRate.Estimate(Steady(500, 100)));
    }

    [Fact]
    public void Polling_rate_ignores_pauses_and_a_few_late_reports()
    {
        var t = Steady(1, 100);
        t.AddRange(Steady(1, 100).Select(x => x + 5000));   // pause de 5 s au milieu
        t[50] += 0.6;                                       // un rapport en retard
        var e = Pulsar.Core.Peripherals.PollingRate.Estimate(t)!;
        Assert.Equal(1000, e.NearestStandardHz);
    }

    [Theory]
    [InlineData(0, 250)]
    [InlineData(1, 500)]
    [InlineData(3, 1000)]
    [InlineData(9, 1000)]   // hors bornes : ramené à 3
    [InlineData(-4, 250)]
    public void Keyboard_delay_maps_the_four_windows_steps(int index, int ms) => Assert.Equal(ms, Pulsar.Core.Peripherals.KeyboardRepeat.DelayMs(index));

    [Fact]
    public void Keyboard_rate_spans_2_5_to_30_characters_per_second()
    {
        Assert.Equal(2.5, Pulsar.Core.Peripherals.KeyboardRepeat.CharsPerSecond(0), 3);
        Assert.Equal(30, Pulsar.Core.Peripherals.KeyboardRepeat.CharsPerSecond(31), 3);
        Assert.Equal(30, Pulsar.Core.Peripherals.KeyboardRepeat.CharsPerSecond(99), 3);
        Assert.True(Pulsar.Core.Peripherals.KeyboardRepeat.CharsPerSecond(15) < Pulsar.Core.Peripherals.KeyboardRepeat.CharsPerSecond(16));
    }

    [Fact]
    public void Accessibility_flags_lose_only_the_hotkey_bits()
    {
        const uint sticky = 0x1 | 0x2 | 0x4 | 0x8 | 0x10;    // actif, disponible, raccourci, confirmation, son
        var cleaned = Pulsar.Core.Peripherals.AccessibilityFlags.WithoutHotkey(sticky);
        Assert.Equal(0x1u | 0x2u | 0x10u, cleaned);
        Assert.False(Pulsar.Core.Peripherals.AccessibilityFlags.HasHotkey(cleaned));
        Assert.True(Pulsar.Core.Peripherals.AccessibilityFlags.HasHotkey(sticky));
        Assert.Equal(cleaned, Pulsar.Core.Peripherals.AccessibilityFlags.WithoutHotkey(cleaned));   // idempotent
    }

    [Fact]
    public void Mouse_values_are_clamped()
    {
        Assert.Equal(1, Pulsar.Core.Peripherals.MouseSettingsRules.ClampSpeed(-5));
        Assert.Equal(20, Pulsar.Core.Peripherals.MouseSettingsRules.ClampSpeed(99));
        Assert.Equal(10, Pulsar.Core.Peripherals.MouseSettingsRules.ClampSpeed(10));
        Assert.Equal(1, Pulsar.Core.Peripherals.MouseSettingsRules.ClampWheel(0));
    }

    [Theory]
    [InlineData("Keyboard", "Clavier HID standard", Pulsar.Core.Peripherals.PeripheralKind.Keyboard)]
    [InlineData("Mouse", "Souris HID", Pulsar.Core.Peripherals.PeripheralKind.Mouse)]
    [InlineData("Camera", "Logitech BRIO", Pulsar.Core.Peripherals.PeripheralKind.Camera)]
    [InlineData("HIDClass", "Xbox Wireless Controller", Pulsar.Core.Peripherals.PeripheralKind.Controller)]
    [InlineData("HIDClass", "HID-compliant game controller", Pulsar.Core.Peripherals.PeripheralKind.Controller)]
    [InlineData("HIDClass", "HID-compliant vendor-defined device", Pulsar.Core.Peripherals.PeripheralKind.Other)]
    [InlineData(null, null, Pulsar.Core.Peripherals.PeripheralKind.Other)]
    public void Devices_are_classified(string? cls, string? name, Pulsar.Core.Peripherals.PeripheralKind kind) =>
        Assert.Equal(kind, Pulsar.Core.Peripherals.PeripheralClassifier.Classify(cls, name));

    [Fact]
    public void Gamepad_battery_text_and_low_flag()
    {
        Assert.True(Pulsar.Core.Peripherals.GamepadInfo.IsLow(3, 1));
        Assert.False(Pulsar.Core.Peripherals.GamepadInfo.IsLow(3, 3));
        Assert.False(Pulsar.Core.Peripherals.GamepadInfo.IsLow(1, 0));   // filaire : jamais « faible »
        Assert.False(Pulsar.Core.Peripherals.GamepadInfo.IsLow(0, 0));
        Assert.Equal("Filaire", Pulsar.Core.Peripherals.GamepadInfo.BatteryText(1, 0));
    }
}
