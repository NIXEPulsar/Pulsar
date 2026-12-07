using Pulsar.Core.Gaming;
using Pulsar.Core.Optimization;
using Xunit;

namespace Pulsar.Core.Tests;

public class GamingTests
{
    [Fact]
    public void PresentMon2_header_is_found_by_name()
    {
        var p = new PresentMonCsvParser();
        Assert.False(p.TryParse("Application,ProcessID,SwapChainAddress,PresentRuntime,Dropped,FrameTime,CPUStartTime", out _));
        Assert.True(p.HasHeader);
        Assert.True(p.TryParse("game.exe,42,0x1,DXGI,0,16.667,1.0", out var ft));
        Assert.Equal(16.667, ft);
    }

    [Fact]
    public void PresentMon1_header_uses_MsBetweenPresents()
    {
        var p = new PresentMonCsvParser();
        p.TryParse("Application,ProcessID,MsBetweenPresents,Dropped", out _);
        Assert.True(p.TryParse("a.exe,1,8.5,0", out var ft));
        Assert.Equal(8.5, ft);
    }

    [Fact]
    public void Garbage_and_absurd_values_are_rejected()
    {
        var p = new PresentMonCsvParser();
        p.TryParse("FrameTime", out _);
        Assert.False(p.TryParse("abc", out _));
        Assert.False(p.TryParse("-3", out _));
        Assert.False(p.TryParse("NaN", out _));
        Assert.False(p.TryParse("999999", out _));
        Assert.False(p.TryParse("", out _));
    }

    [Fact]
    public void FrameWindow_keeps_only_recent_duration()
    {
        var w = new FrameWindow(100);
        for (var i = 0; i < 50; i++) w.Add(10);
        Assert.True(w.Count <= 11);
        w.Clear();
        Assert.Equal(0, w.Count);
    }

    [Fact]
    public void LineTail_returns_only_complete_lines()
    {
        var path = Path.Combine(Path.GetTempPath(), "pulsar-tail-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            var tail = new LineTail(path);
            Assert.Equal(0, tail.ReadNewLines().Count);
            File.WriteAllText(path, "a\nb\nc");
            Assert.Equal(new[] { "a", "b" }, tail.ReadNewLines().ToArray());
            File.AppendAllText(path, "d\r\ne\r\n");
            Assert.Equal(new[] { "cd", "e" }, tail.ReadNewLines().ToArray());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Steam_parsers()
    {
        var libs = LauncherParsers.ParseSteamLibraries("\"libraryfolders\"\n{\n \"0\"\n {\n \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n }\n \"1\" { \"path\" \"D:\\\\Games\" }\n}");
        Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\Games" }, libs.ToArray());
        var app = LauncherParsers.ParseSteamManifest("\"AppState\"\n{\n\"appid\"\t\"271590\"\n\"name\"\t\"Grand Theft Auto V\"\n\"installdir\"\t\"Grand Theft Auto V\"\n}");
        Assert.Equal("Grand Theft Auto V", app!.Name);
        Assert.True(LauncherParsers.ParseSteamManifest("\"AppState\"{\"appid\" \"228980\" \"name\" \"Steamworks Common Redistributables\" \"installdir\" \"x\"}") is null);
        Assert.True(LauncherParsers.ParseSteamManifest("pas du vdf") is null);
    }

    [Fact]
    public void Epic_manifest()
    {
        var m = LauncherParsers.ParseEpicManifest("{\"DisplayName\":\"Fortnite\",\"InstallLocation\":\"C:\\\\Epic\\\\Fortnite\",\"LaunchExecutable\":\"FortniteGame\\\\Binaries\\\\Win64\\\\FortniteLauncher.exe\"}");
        Assert.Equal("Fortnite", m!.Name);
        Assert.True(LauncherParsers.ParseEpicManifest("{cassé") is null);
    }

    [Fact]
    public void Known_games_matched_by_process()
    {
        Assert.Equal("valorant", KnownGames.ByProcess("VALORANT-Win64-Shipping")!.Id);
        Assert.Equal("gta5", KnownGames.ByProcess("FiveM_b3258_GTAProcess")!.Id);
        Assert.Equal("gta5", KnownGames.ByProcess("GTA5")!.Id);
        Assert.True(KnownGames.ByProcess("notepad") is null);
    }

    [Fact]
    public void GameMatcher_links_processes_to_detected_games()
    {
        var games = new List<DetectedGame>
        {
            new("gta5", "GTA V / GTA RP", "Profil", null, null, false),
            new("steam-1", "Mon jeu", "Steam", @"C:\g", @"C:\g\monjeu.exe", true),
        };
        var r = GameMatcher.Match(new[] { ("GTA5", 1), ("monjeu", 2), ("explorer", 3) }, games);
        Assert.Equal(2, r.Count);
    }

    private sealed class MemStore : IRegistryStore
    {
        public Dictionary<string, RegValue> D = new();
        public RegValue? Read(string k, string n) => D.GetValueOrDefault(k + "|" + n);
        public void Write(string k, string n, RegValue v) => D[k + "|" + n] = v;
        public void Delete(string k, string n) => D.Remove(k + "|" + n);
    }

    [Fact]
    public async Task GpuPreference_inspects_by_gpu_count_and_rejects_bad_paths()
    {
        var s = new MemStore();
        var one = GamingOptimizations.GpuPreference("g", "G", @"C:\g\g.exe", s, () => 1);
        Assert.False((await one.InspectAsync(default)).IsRecommended);
        var two = GamingOptimizations.GpuPreference("g", "G", @"C:\g\g.exe", s, () => 2);
        Assert.True((await two.InspectAsync(default)).IsRecommended);
        s.Write(GamingOptimizations.GpuPreferenceKey, @"C:\g\g.exe", RegValue.Str("GpuPreference=2;"));
        Assert.True((await two.InspectAsync(default)).AlreadyApplied);
        Assert.Throws<ArgumentException>(() => GamingOptimizations.GpuPreference("g", "G", "g.exe", s, () => 2));
        Assert.Throws<ArgumentException>(() => GamingOptimizations.GpuPreference("g", "G", @"C:\g\g.dll", s, () => 2));
    }

    [Fact]
    public void Overlay_profile_normalizes_bad_values()
    {
        var p = new Pulsar.Core.Settings.OverlayProfile { Opacity = 9, Scale = 0, Position = "ailleurs", AccentColor = "rouge", Name = " " };
        p.Normalize();
        Assert.Equal(1.0, p.Opacity);
        Assert.Equal(0.5, p.Scale);
        Assert.Equal("TopLeft", p.Position);
        Assert.Equal("#00E5FF", p.AccentColor);
        Assert.Equal("Profil", p.Name);
    }
}

public class GameLibraryTests
{
    private static DetectedGame G(string id, string name, string src = "Steam", bool inst = true) => new(id, name, src, null, null, inst);

    [Fact]
    public void Merge_AddsManual_AndHidesRemoved()
    {
        var d = new LibraryUserData();
        d.Manual.Add(new ManualGame("Mon jeu", @"D:\Jeux\mon.exe"));
        d.Hidden.Add("b");
        var m = GameLibrary.Merge(new[] { G("a", "A"), G("b", "B") }, d, _ => true);
        Assert.Contains(m, g => g.Name == "Mon jeu" && g.Installed && g.Source == "Ajout manuel");
        Assert.DoesNotContain(m, g => g.Id == "b");
        var gone = GameLibrary.Merge(Array.Empty<DetectedGame>(), d, _ => false);
        Assert.False(gone.Single().Installed);
    }

    [Fact]
    public void Apply_SearchFilterFavoritesFirst()
    {
        var d = new LibraryUserData(); d.Favorites.Add("z");
        var games = new[] { G("a", "Alpha"), G("z", "Zeta"), G("c", "Charlie", "Epic Games", false) };
        Assert.Equal("Zeta", GameLibrary.Apply(games, d, null, LibraryFilter.All, LibrarySort.Name)[0].Name);
        Assert.Single(GameLibrary.Apply(games, d, "alp", LibraryFilter.All, LibrarySort.Name));
        Assert.Equal("Charlie", GameLibrary.Apply(games, d, null, LibraryFilter.NotFound, LibrarySort.Name).Single().Name);
        Assert.Equal("Charlie", GameLibrary.Apply(games, d, null, LibraryFilter.All, LibrarySort.Name, "Epic Games").Single().Name);
    }

    [Fact]
    public void LastLaunchSort_AndJsonRoundTrip_AndCorruptFile()
    {
        var d = new LibraryUserData();
        d.LastLaunch["a"] = DateTimeOffset.UtcNow.AddDays(-2); d.LastLaunch["c"] = DateTimeOffset.UtcNow;
        d.Profiles["a"] = GameProfileKind.Performance;
        var games = new[] { G("a", "Alpha"), G("c", "Charlie") };
        Assert.Equal("Charlie", GameLibrary.Apply(games, d, null, LibraryFilter.All, LibrarySort.LastLaunch)[0].Name);
        var back = LibraryUserData.FromJson(d.ToJson());
        Assert.Equal(GameProfileKind.Performance, back.ProfileOf("A"));
        Assert.Equal(GameProfileKind.Balanced, back.ProfileOf("unknown"));
        Assert.Empty(LibraryUserData.FromJson("{pas du json").Manual);
        Assert.Empty(LibraryUserData.FromJson(null).Favorites);
    }

    [Fact]
    public void LauncherParsers_NewPlatforms()
    {
        var steam = LauncherParsers.ParseSteamManifest("\"AppState\"{\"appid\" \"271590\" \"name\" \"GTA V\" \"installdir\" \"GTA V\"}")!;
        Assert.Equal("steam://rungameid/271590", steam.LaunchUri);
        Assert.Contains("271590", steam.CoverUrl);
        var epic = LauncherParsers.ParseEpicManifest("{\"DisplayName\":\"X\",\"InstallLocation\":\"C:\\\\X\",\"CatalogNamespace\":\"ns\",\"CatalogItemId\":\"cat\",\"AppName\":\"app\"}")!;
        Assert.StartsWith("com.epicgames.launcher://apps/ns%3Acat%3Aapp", epic.LaunchUri);
        Assert.Equal("Battle.net", LauncherParsers.ClassifyUninstall(new("Overwatch 2", "Blizzard Entertainment", @"C:\Overwatch"))!.Platform);
        Assert.Null(LauncherParsers.ClassifyUninstall(new("Battle.net", "Blizzard Entertainment", @"C:\Battle.net")));
        Assert.Null(LauncherParsers.ClassifyUninstall(new("7-Zip", "Igor Pavlov", @"C:\7z")));
        Assert.Equal("EA app", LauncherParsers.ClassifyUninstall(new("Apex Legends", "Electronic Arts", @"C:\Apex"))!.Platform);
        Assert.Equal("Far Cry 6", LauncherParsers.ParseUbisoftInstall("1", @"C:\Ubisoft\Far Cry 6\")!.Name);
        Assert.Null(LauncherParsers.ParseUbisoftInstall("1", ""));
    }
}

public class GameProfileTests
{
    [Fact]
    public void Profiles_MapToDistinctBehaviour()
    {
        Assert.Equal(new ProfileFlags(true, true, true), GameProfiles.For(GameProfileKind.Performance, null));
        Assert.False(GameProfiles.For(GameProfileKind.Quality, null).PrepareWindows);
        Assert.False(GameProfiles.For(GameProfileKind.Balanced, null).ShowOverlay);
        Assert.True(GameProfiles.For(GameProfileKind.Custom, new ProfileFlags(false, true, false)).ShowOverlay);
        var d = new LibraryUserData(); d.Profiles["g"] = GameProfileKind.Custom; d.CustomFlags["g"] = new ProfileFlags(true, false, false);
        var back = LibraryUserData.FromJson(d.ToJson());
        Assert.True(back.FlagsOf("g").PrepareWindows);
        Assert.False(back.FlagsOf("g").MeasureFps);
    }
}
