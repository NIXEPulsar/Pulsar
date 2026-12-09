using Pulsar.Core.Optimization;
using Xunit;

namespace Pulsar.Core.Tests;

public sealed class OptimizationEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsar-tests-" + Guid.NewGuid());

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private OptimizationEngine Engine(params IOptimization[] items) =>
        new(items, new JsonFileJournalStore(Path.Combine(_dir, "journal.jsonl")));

    [Fact]
    public async Task Apply_WithoutConfirmationForThatId_Throws_AndChangesNothing()
    {
        var opt = new FakeOptimization("a");
        var engine = Engine(opt);
        var confirmation = UserConfirmation.For(Array.Empty<IOptimization>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ApplyAsync(new[] { opt }, confirmation));
        Assert.False(opt.Applied);
    }

    [Fact]
    public async Task Apply_BackupFailure_NeverApplies()
    {
        var opt = new FakeOptimization("a") { FailBackup = true };
        var engine = Engine(opt);

        var report = await engine.ApplyAsync(new[] { opt }, UserConfirmation.For(new[] { opt }));

        Assert.False(opt.Applied);
        Assert.Equal(OperationStatus.SkippedNoBackup, Assert.Single(report.Entries).Status);
    }

    [Fact]
    public async Task Apply_Success_IsVerifiedAndJournaled()
    {
        var opt = new FakeOptimization("a");
        var engine = Engine(opt);

        var report = await engine.ApplyAsync(new[] { opt }, UserConfirmation.For(new[] { opt }));

        Assert.Equal(1, report.AppliedCount);
        Assert.Equal(0, report.ProblemCount);
        Assert.Single(await new JsonFileJournalStore(Path.Combine(_dir, "journal.jsonl")).ReadAllAsync());
    }

    [Fact]
    public async Task Apply_VerificationFailure_IsReportedAsProblem()
    {
        var opt = new FakeOptimization("a") { VerifyResult = false };
        var report = await Engine(opt).ApplyAsync(new[] { opt }, UserConfirmation.For(new[] { opt }));

        Assert.Equal(OperationStatus.VerifyFailed, Assert.Single(report.Entries).Status);
        Assert.Equal(1, report.ProblemCount);
    }

    [Fact]
    public async Task Apply_Exception_DoesNotStopOtherOptimizations()
    {
        var bad = new FakeOptimization("bad") { ThrowOnApply = true };
        var good = new FakeOptimization("good");
        var items = new IOptimization[] { bad, good };

        var report = await Engine(items).ApplyAsync(items, UserConfirmation.For(items));

        Assert.Equal(OperationStatus.Failed, report.Entries[0].Status);
        Assert.Equal(OperationStatus.Applied, report.Entries[1].Status);
        Assert.True(good.Applied);
    }

    [Fact]
    public async Task RestoreSession_RestoresInReverseOrder()
    {
        var order = new List<string>();
        var a = new FakeOptimization("a") { OnRestore = order.Add };
        var b = new FakeOptimization("b") { OnRestore = order.Add };
        var items = new IOptimization[] { a, b };
        var engine = Engine(items);

        var report = await engine.ApplyAsync(items, UserConfirmation.For(items));
        await engine.RestoreSessionAsync(report.SessionId);

        Assert.Equal(new[] { "b", "a" }, order);
    }

    [Fact]
    public async Task Restore_IrreversibleOptimization_Throws()
    {
        var opt = new FakeOptimization("a") { Reversible = false };
        var engine = Engine(opt);
        var report = await engine.ApplyAsync(new[] { opt }, UserConfirmation.For(new[] { opt }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RestoreAsync(report.Entries[0]));
    }

    private sealed class FakeOptimization : IOptimization
    {
        public FakeOptimization(string id) => Id = id;
        public string Id { get; }
        public string Title => "Test " + Id;
        public string Description => "";
        public string Consequences => "";
        public string Justification => "";
        public bool RequiresAdministrator => false;
        public bool Reversible { get; set; } = true;
        public bool IsReversible => Reversible;

        public bool FailBackup { get; set; }
        public bool ThrowOnApply { get; set; }
        public bool VerifyResult { get; set; } = true;
        public Action<string>? OnRestore { get; set; }
        public bool Applied { get; private set; }

        public Task<InspectionResult> InspectAsync(CancellationToken ct) =>
            Task.FromResult(InspectionResult.Recommended("test"));

        public Task<string> CaptureBackupAsync(CancellationToken ct) =>
            FailBackup ? throw new IOException("disque plein") : Task.FromResult("backup-" + Id);

        public Task ApplyAsync(CancellationToken ct)
        {
            if (ThrowOnApply) throw new InvalidOperationException("boom");
            Applied = true;
            return Task.CompletedTask;
        }

        public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(VerifyResult);

        public Task RestoreAsync(string backup, CancellationToken ct)
        {
            OnRestore?.Invoke(Id);
            return Task.CompletedTask;
        }
    }
}

public sealed class RestorableTests
{
    private sealed class Opt : IOptimization
    {
        public Opt(string id, bool reversible = true) { Id = id; IsReversible = reversible; }
        public string Id { get; } public string Title => Id; public string Description => ""; public string Consequences => "";
        public string Justification => ""; public bool RequiresAdministrator => false; public bool IsReversible { get; }
        public Task<InspectionResult> InspectAsync(CancellationToken ct) => Task.FromResult(InspectionResult.Recommended(""));
        public Task<string> CaptureBackupAsync(CancellationToken ct) => Task.FromResult("b");
        public Task ApplyAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(true);
        public Task RestoreAsync(string backup, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task AlreadyRestoredEntry_IsNotRestorableAgain_AndIrreversibleNever()
    {
        var path = Path.Combine(Path.GetTempPath(), "pulsar-r-" + Guid.NewGuid() + ".jsonl");
        try
        {
            var a = new Opt("a"); var b = new Opt("b", reversible: false);
            var engine = new OptimizationEngine(new IOptimization[] { a, b }, new JsonFileJournalStore(path));
            var report = await engine.ApplyAsync(new IOptimization[] { a, b }, UserConfirmation.For(new IOptimization[] { a, b }));
            var journal = new JsonFileJournalStore(path);

            var all = await journal.ReadAllAsync();
            Assert.True(engine.IsRestorable(all.Single(e => e.OptimizationId == "a"), all));
            Assert.False(engine.IsRestorable(all.Single(e => e.OptimizationId == "b"), all));

            await engine.RestoreAsync(all.Single(e => e.OptimizationId == "a"));
            all = await journal.ReadAllAsync();
            Assert.False(engine.IsRestorable(all.First(e => e.OptimizationId == "a"), all));
            Assert.Equal(0, (await engine.RestoreSessionAsync(report.SessionId)).Count);
        }
        finally { File.Delete(path); }
    }
}

public class OptimizationProfileTests
{
    [Fact]
    public void Profiles_are_nested_and_custom_selects_nothing()
    {
        var all = Pulsar.Core.Optimization.OptimizationProfiles.All;
        Assert.Equal(new[] { "balanced", "gaming", "max", "custom" }, all.Select(p => p.Key));
        static HashSet<string> Ids(Pulsar.Core.Optimization.OptimizationProfile p) => p.RecommendedIds.Concat(p.ForcedIds).ToHashSet();
        var balanced = Ids(all[0]); var gaming = Ids(all[1]); var max = Ids(all[2]);
        Assert.True(balanced.IsSubsetOf(gaming));
        Assert.True(gaming.IsSubsetOf(max));
        Assert.True(max.Count > gaming.Count && gaming.Count > balanced.Count);
        Assert.Empty(Ids(all[3]));
    }

    [Fact]
    public void Recommended_ids_need_the_analysis_to_agree_but_forced_ids_do_not()
    {
        var gaming = Pulsar.Core.Optimization.OptimizationProfiles.Get("gaming");
        Assert.True(gaming.Includes("gaming.game-mode", recommendedByAnalysis: true));
        Assert.False(gaming.Includes("gaming.game-mode", recommendedByAnalysis: false));
        Assert.True(gaming.Includes("input.mouse-precision", recommendedByAnalysis: false));
        Assert.False(gaming.Includes("visual.transparency", recommendedByAnalysis: true));
    }

    [Fact]
    public void Unknown_key_falls_back_to_custom_and_nothing_risky_is_in_balanced()
    {
        Assert.Equal("custom", Pulsar.Core.Optimization.OptimizationProfiles.Get("n'importe quoi").Key);
        var balanced = Pulsar.Core.Optimization.OptimizationProfiles.Get("balanced");
        Assert.DoesNotContain("power.high-performance", balanced.RecommendedIds.Concat(balanced.ForcedIds));
        Assert.DoesNotContain("input.mouse-precision", balanced.RecommendedIds.Concat(balanced.ForcedIds));
    }
}
