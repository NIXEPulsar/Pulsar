using Pulsar.Core.Updates;
using Xunit;

namespace Pulsar.Core.Tests;

public class UpdateLogicTests
{
    [Theory]
    [InlineData("1.0.174", "1.0.175", true)]
    [InlineData("1.0.9", "1.0.10", true)]      // comparaison numérique, pas alphabétique
    [InlineData("1.0.175", "1.0.175", false)]
    [InlineData("1.0.176", "1.0.175", false)]
    [InlineData("1.0.174", "v1.0.175", true)]
    [InlineData("1.0.0", "1.0.175", false)]    // programme non numéroté : rien n'est proposé
    [InlineData("1.0.174", "", false)]
    [InlineData("1.0.174", "abc", false)]
    [InlineData("", "1.0.175", false)]
    [InlineData("1.0.174", "1.0.175; rm -rf", false)]
    public void IsNewer_compares_numerically(string current, string latest, bool expected) =>
        Assert.Equal(expected, UpdateLogic.IsNewer(current, latest));

    private static readonly string Sha = new string('a', 64);

    [Fact]
    public void ParseRelease_reads_version_hash_and_size()
    {
        var info = UpdateLogic.ParseRelease($"{{\"release\":{{\"version\":\"1.0.180\",\"sha256\":\"{Sha.ToUpperInvariant()}\",\"size_bytes\":123456}},\"settings\":{{}}}}");
        Assert.NotNull(info);
        Assert.Equal("1.0.180", info!.Version);
        Assert.Equal(Sha, info.Sha256);
        Assert.Equal(123456, info.SizeBytes);
    }

    [Fact]
    public void ParseRelease_keeps_version_but_drops_an_invalid_hash()
    {
        var info = UpdateLogic.ParseRelease("{\"release\":{\"version\":\"1.0.180\",\"sha256\":\"not-a-hash\",\"size_bytes\":null}}");
        Assert.NotNull(info);
        Assert.Equal("", info!.Sha256);
        Assert.Equal(0, info.SizeBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pas du json")]
    [InlineData("{\"release\":null}")]
    [InlineData("{\"release\":{\"version\":null}}")]
    [InlineData("{\"release\":{\"version\":\"1.0\\n; calc\"}}")]
    public void ParseRelease_rejects_unusable_answers(string json) => Assert.Null(UpdateLogic.ParseRelease(json));

    [Fact]
    public void HashMatches_requires_a_full_hash_and_ignores_case()
    {
        Assert.True(UpdateLogic.HashMatches(Sha, Sha.ToUpperInvariant()));
        Assert.False(UpdateLogic.HashMatches(Sha, new string('b', 64)));
        Assert.False(UpdateLogic.HashMatches("", ""));
    }
}
