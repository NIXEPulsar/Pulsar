using Pulsar.Core.Gaming;
using Xunit;

namespace Pulsar.Core.Tests;

public class PresentSourceTests
{
    [Fact]
    public void Target_is_measured_when_it_presents()
    {
        var s = new PresentSourceSelector("game.exe");
        Assert.False(s.Accept("dwm.exe"));
        Assert.True(s.Accept("game.exe"));
        Assert.True(s.Accept("GAME.EXE"));
        Assert.False(s.Accept("dwm.exe"));
        Assert.False(s.IsFallback);
    }

    [Fact]
    public void Fallback_picks_busiest_non_system_program_and_is_flagged()
    {
        var s = new PresentSourceSelector("game.exe", 10);
        for (var i = 0; i < 500; i++) s.Accept("dwm.exe");
        for (var i = 0; i < 50; i++) s.Accept("RocketLeague.exe");
        for (var i = 0; i < 20; i++) s.Accept("other.exe");
        Assert.Equal("RocketLeague.exe", s.TryFallback());
        Assert.True(s.IsFallback);
        Assert.True(s.Accept("RocketLeague.exe"));
        Assert.False(s.Accept("other.exe"));
    }

    [Fact]
    public void No_fallback_when_only_system_programs_present()
    {
        var s = new PresentSourceSelector("game.exe", 10);
        for (var i = 0; i < 100; i++) s.Accept("dwm.exe");
        Assert.Null(s.TryFallback());
        Assert.Null(s.Chosen);
    }

    [Fact]
    public void Parser_exposes_application_column()
    {
        var p = new PresentMonCsvParser();
        p.TryParse("Application,ProcessID,FrameTime", out double _h, out string? _a);
        Assert.True(p.TryParse("a.exe,4,16.6", out var ft, out var app));
        Assert.Equal("a.exe", app);
        Assert.Equal(16.6, ft);
    }
}
