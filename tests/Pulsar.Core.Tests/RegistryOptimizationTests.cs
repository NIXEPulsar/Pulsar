using Pulsar.Core.Optimization;
using Xunit;

namespace Pulsar.Core.Tests;

public sealed class RegistryOptimizationTests
{
    private sealed class FakeStore : IRegistryStore
    {
        public readonly Dictionary<(string, string), RegValue> Data = new();
        public RegValue? Read(string k, string n) => Data.TryGetValue((k, n), out var v) ? v : null;
        public void Write(string k, string n, RegValue v) => Data[(k, n)] = v;
        public void Delete(string k, string n) => Data.Remove((k, n));
    }

    private const string Key = @"Software\Test";

    private static RegistryOptimization Make(FakeStore store, Action<string, string>? export = null) => new(
        "t.one", "Test", "d", "c", "justification précise",
        new[] { new RegTweak(Key, "A", RegValue.DWord(0)), new RegTweak(Key, "B", RegValue.Str("x")) },
        store, _ => InspectionResult.Recommended("ok"), export);

    [Fact]
    public async Task Apply_Then_Verify_Succeeds()
    {
        var store = new FakeStore();
        var o = Make(store);
        await o.CaptureBackupAsync(default);
        await o.ApplyAsync(default);
        Assert.True(await o.VerifyAsync(default));
    }

    [Fact]
    public async Task Restore_PutsBackExistingValue_AndDeletesValueThatDidNotExist()
    {
        var store = new FakeStore();
        store.Data[(Key, "A")] = RegValue.DWord(1);            // existait
        var o = Make(store);                                   // "B" n'existait pas
        var backup = await o.CaptureBackupAsync(default);
        await o.ApplyAsync(default);

        await o.RestoreAsync(backup, default);

        Assert.Equal(1, store.Read(Key, "A")!.Data);
        Assert.True(store.Read(Key, "B") is null);
    }

    [Fact]
    public async Task Restore_RefusesBackupTouchingForeignValue()
    {
        var o = Make(new FakeStore());
        var evil = "[{\"KeyPath\":\"Software\\\\Other\",\"Name\":\"X\",\"Existed\":false,\"Kind\":null,\"Data\":null}]";
        await Assert.ThrowsAsync<InvalidOperationException>(() => o.RestoreAsync(evil, default));
    }

    [Fact]
    public async Task Backup_ExportsRegFile_WithExactOriginalState()
    {
        var store = new FakeStore();
        store.Data[(Key, "A")] = RegValue.DWord(1);
        string? exported = null;
        var o = Make(store, (_, text) => exported = text);

        await o.CaptureBackupAsync(default);

        Assert.True(exported!.StartsWith("Windows Registry Editor Version 5.00"));
        Assert.True(exported.Contains("[HKEY_CURRENT_USER\\Software\\Test]"));
        Assert.True(exported.Contains("\"A\"=dword:00000001"));
        Assert.True(exported.Contains("\"B\"=-"));            // absent à l'origine : supprimé si on réimporte
    }

    [Fact]
    public void Constructor_RequiresJustification_AndAtLeastOneTweak()
    {
        var s = new FakeStore();
        Assert.Throws<ArgumentException>(() => new RegistryOptimization("i", "t", "d", "c", " ",
            new[] { new RegTweak(Key, "A", RegValue.DWord(0)) }, s, _ => InspectionResult.NotNeeded("")));
        Assert.Throws<ArgumentException>(() => new RegistryOptimization("i", "t", "d", "c", "j",
            Array.Empty<RegTweak>(), s, _ => InspectionResult.NotNeeded("")));
    }

    [Fact]
    public async Task Verify_FailsWhenValueDiffers()
    {
        var store = new FakeStore();
        var o = Make(store);
        await o.ApplyAsync(default);
        store.Data[(Key, "A")] = RegValue.DWord(5);
        Assert.False(await o.VerifyAsync(default));
    }
}
