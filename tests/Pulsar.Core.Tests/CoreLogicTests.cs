using Pulsar.Core.Benchmarks;
using Pulsar.Core.Gaming;
using Pulsar.Core.Metrics;
using Pulsar.Core.Settings;
using Xunit;

namespace Pulsar.Core.Tests;

public sealed class CoreLogicTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FrameStats_NoValidFrames_ReturnsNull()
    {
        Assert.True(FrameStats.Compute(new double[] { 0, -1, double.NaN }) is null);
    }

    [Fact]
    public void FrameStats_ConstantFrametime_GivesExpectedFps()
    {
        var stats = FrameStats.Compute(Enumerable.Repeat(10.0, 200).ToArray())!;
        Assert.Equal(100.0, Math.Round(stats.AverageFps, 6));
        Assert.Equal(100.0, Math.Round(stats.OnePercentLowFps, 6));
    }

    [Fact]
    public void FrameStats_OnePercentLow_UsesSlowestFrames()
    {
        var frames = Enumerable.Repeat(10.0, 99).Append(50.0).ToArray(); // 1 image sur 100 est lente
        var stats = FrameStats.Compute(frames)!;
        Assert.Equal(20.0, Math.Round(stats.OnePercentLowFps, 6)); // 1000/50
        Assert.Equal(50.0, stats.MaxFrametimeMs);
    }

    [Fact]
    public void History_DropsSamplesOlderThanMaxAge()
    {
        var h = new SampleHistory(TimeSpan.FromMinutes(1));
        h.Add(T0, 1);
        h.Add(T0.AddSeconds(30), 2);
        h.Add(T0.AddSeconds(80), 3); // T0 a 80 s (> 1 min) : supprimé ; +30 s a 50 s : conservé
        Assert.Equal(2, h.Count);
    }

    [Fact]
    public void History_RespectsMaxSamples()
    {
        var h = new SampleHistory(TimeSpan.FromHours(1), 5);
        for (var i = 0; i < 20; i++) h.Add(T0.AddSeconds(i), i);
        Assert.Equal(5, h.Count);
    }

    [Fact]
    public void History_Values_DownsamplesByAveragingAndKeepsGaps()
    {
        var h = new SampleHistory();
        for (var i = 0; i < 10; i++) h.Add(T0.AddSeconds(i), i < 5 ? i : null);
        var values = h.Values(TimeSpan.FromMinutes(1), 2, T0.AddSeconds(10));
        Assert.Equal(2, values.Count);
        Assert.Equal(2.0, values[0]!.Value);     // moyenne de 0..4
        Assert.True(values[1] is null);           // aucune mesure : trou, pas de zéro inventé
    }

    [Fact]
    public void History_Values_OnlyReturnsRequestedWindow()
    {
        var h = new SampleHistory();
        h.Add(T0, 1);
        h.Add(T0.AddMinutes(10), 2);
        var values = h.Values(TimeSpan.FromMinutes(1), 100, T0.AddMinutes(10));
        Assert.Equal(1, values.Count);
    }

    private static BenchmarkResult R(double score, string conditions, BenchmarkKind kind = BenchmarkKind.Cpu) =>
        new(Guid.NewGuid(), T0, kind, "t", score, "pts", conditions, null);

    [Fact]
    public void Benchmark_SameConditions_ComputesDeltaWithoutWarning()
    {
        var c = BenchmarkComparer.Compare(R(100, "A"), R(110, "A"));
        Assert.True(c.SameConditions);
        Assert.Equal(10.0, Math.Round(c.DeltaPercent, 6));
        Assert.True(c.Warning is null);
    }

    [Fact]
    public void Benchmark_DifferentConditions_WarnsExplicitly()
    {
        var c = BenchmarkComparer.Compare(R(100, "Performances élevées"), R(90, "Économie d'énergie"));
        Assert.False(c.SameConditions);
        Assert.True(c.Warning is not null);
    }

    [Fact]
    public void Benchmark_DifferentKinds_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            BenchmarkComparer.Compare(R(100, "A"), R(100, "A", BenchmarkKind.Ram)));
    }

    [Fact]
    public void Hotkey_Parse_ValidAndNormalized()
    {
        Assert.True(Hotkey.TryParse("ctrl + shift + f10", out var h));
        Assert.Equal("Ctrl+Shift+F10", h!.ToString());
    }

    [Fact]
    public void Hotkey_Parse_RejectsMissingModifierOrBadKey()
    {
        Assert.False(Hotkey.TryParse("F10", out _));
        Assert.False(Hotkey.TryParse("Ctrl+", out _));
        Assert.False(Hotkey.TryParse("Ctrl+F99", out _));
        Assert.False(Hotkey.TryParse("Ctrl+A+B", out _));
        Assert.False(Hotkey.TryParse("", out _));
    }
}

public sealed class PlausibilityTests
{
    [Fact]
    public void Checked_RejectsNaN_Infinity_AndOutOfRange()
    {
        Assert.False(Pulsar.Core.Models.SensorValue.Checked(double.NaN, "MHz", 100, 10000).IsAvailable);
        Assert.False(Pulsar.Core.Models.SensorValue.Checked(double.PositiveInfinity, "W", 0, 1500).IsAvailable);
        Assert.False(Pulsar.Core.Models.SensorValue.Checked(192, "°C", 1, 125).IsAvailable);
        Assert.False(Pulsar.Core.Models.SensorValue.Checked(60404.4, "W", 0, 1500).IsAvailable);
        Assert.False(Pulsar.Core.Models.SensorValue.Checked(null, "°C", 1, 125).IsAvailable);
    }

    [Fact]
    public void Checked_AcceptsPlausibleValue()
    {
        var v = Pulsar.Core.Models.SensorValue.Checked(64, "°C", 1, 125);
        Assert.True(v.IsAvailable);
        Assert.Equal(64.0, v.Value!.Value);
    }
}

public class TipsTests
{
    [Fact]
    public void Tip_of_the_day_is_stable_within_a_day_and_changes_the_next_day()
    {
        var d = new DateTime(2026, 12, 11, 8, 0, 0);
        Assert.Equal(Pulsar.Core.Analysis.Tips.IndexFor(d), Pulsar.Core.Analysis.Tips.IndexFor(d.AddHours(14)));
        Assert.NotEqual(Pulsar.Core.Analysis.Tips.IndexFor(d), Pulsar.Core.Analysis.Tips.IndexFor(d.AddDays(1)));
        Assert.InRange(Pulsar.Core.Analysis.Tips.IndexFor(d), 0, Pulsar.Core.Analysis.Tips.All.Count - 1);
    }

    [Fact]
    public void Every_tip_has_an_english_translation()
    {
        var fr = Pulsar.Core.Localization.EnglishCatalog.Entries.Select(e => e.Fr).ToHashSet();
        foreach (var tip in Pulsar.Core.Analysis.Tips.All) Assert.Contains(tip, fr);
    }
}

public class ThermalAlertTests
{
    [Fact]
    public void Alert_needs_several_hot_readings_and_clears_only_well_below_the_limit()
    {
        var t = new Pulsar.Core.Analysis.ThermalAlertTracker();
        for (var i = 0; i < 4; i++) Assert.False(t.Update(95, 60).CpuHot);
        Assert.True(t.Update(95, 60).CpuHot);
        Assert.True(t.Update(87, 60).CpuHot);      // encore au-dessus de 90 - 5
        Assert.False(t.Update(84, 60).CpuHot);     // redescendu nettement
        Assert.False(t.Update(60, 80).GpuHot);
    }

    [Fact]
    public void Missing_or_short_spikes_never_alert()
    {
        var t = new Pulsar.Core.Analysis.ThermalAlertTracker();
        for (var i = 0; i < 10; i++) Assert.False(t.Update(null, null).Any);
        for (var i = 0; i < 10; i++) Assert.False(t.Update(i % 2 == 0 ? 99 : 70, i % 2 == 0 ? 95 : 60).Any);
    }
}

public class CheckupScheduleTests
{
    [Fact]
    public void Runs_once_a_week_and_only_safe_cleanups()
    {
        var now = new DateTimeOffset(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
        Assert.True(Pulsar.Core.Optimization.CheckupSchedule.IsDue(null, now));
        Assert.False(Pulsar.Core.Optimization.CheckupSchedule.IsDue(now.AddDays(-3), now));
        Assert.True(Pulsar.Core.Optimization.CheckupSchedule.IsDue(now.AddDays(-7), now));
        Assert.True(Pulsar.Core.Optimization.CheckupSchedule.IsDue(now.AddDays(5), now));
        Assert.Equal(new[] { "cleanup.temp-files", "cleanup.crash-dumps" }, Pulsar.Core.Optimization.CheckupSchedule.AutomaticIds);
    }
}

public class SearchIndexTests
{
    private static readonly Pulsar.Core.Analysis.SearchEntry[] Sample =
    {
        new("Réglages de connexion", "Nagle, LSO", "Network"),
        new("Mode Jeu de Windows", "Priorité au jeu", "Optimizer", "game mode"),
        new("Diagnostic réseau", "Ping et gigue", "Network"),
    };

    [Fact]
    public void Ignores_accents_and_case_and_ranks_titles_first()
    {
        var r = Pulsar.Core.Analysis.SearchIndex.Find("RESEAU", Sample);
        Assert.Equal("Diagnostic réseau", r[0].Title);
        Assert.Equal("Mode Jeu de Windows", Pulsar.Core.Analysis.SearchIndex.Find("game mode", Sample).Single().Title);
        Assert.Empty(Pulsar.Core.Analysis.SearchIndex.Find("x", Sample));
        Assert.Empty(Pulsar.Core.Analysis.SearchIndex.Find("introuvable", Sample));
    }

    [Fact]
    public void Settings_point_to_the_page_that_shows_them()
    {
        Assert.Equal("Network", Pulsar.Core.Analysis.SearchIndex.PageFor("network.nagle"));
        Assert.Equal("Check-up", Pulsar.Core.Analysis.SearchIndex.PageFor("cleanup.temp-files"));
        Assert.Equal("Optimizer", Pulsar.Core.Analysis.SearchIndex.PageFor("visual.performance"));
    }

    [Fact]
    public void Every_feature_text_has_an_english_translation()
    {
        var fr = Pulsar.Core.Localization.EnglishCatalog.Entries.Select(e => e.Fr).ToHashSet();
        foreach (var f in Pulsar.Core.Analysis.SearchIndex.Features) { Assert.Contains(f.Title, fr); Assert.Contains(f.Detail, fr); }
    }
}
