using Pulsar.Core.Licensing;
using Xunit;

namespace Pulsar.Core.Tests;

public class DemoLimitsTests
{
    [Fact]
    public void Only_the_least_impactful_optimizations_are_free()
    {
        foreach (var id in new[] { "gaming.game-mode", "system.tips-suggestions", "visual.menu-delay", "visual.transparency" })
            Assert.True(DemoLimits.IsOptimizationFree(id), id);
        // Les réglages qui changent vraiment les performances restent Premium.
        foreach (var id in new[] { "power.high-performance", "visual.performance", "input.mouse-precision", "gaming.background-capture", "system.background-apps", "network.dns", "" })
            Assert.False(DemoLimits.IsOptimizationFree(id), id);
    }

    [Fact]
    public void Only_temp_files_and_crash_dumps_cleanups_are_free()
    {
        Assert.True(DemoLimits.IsCleanupFree("cleanup.temp-files"));
        Assert.True(DemoLimits.IsCleanupFree("cleanup.crash-dumps"));
        Assert.False(DemoLimits.IsCleanupFree("cleanup.cache-chrome"));
        Assert.False(DemoLimits.IsCleanupFree("cleanup.shader-cache"));
    }

    [Fact]
    public void Trial_starts_on_first_use_and_expires_after_ten_minutes()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new TrialClock(DemoLimits.OverlayTrial, () => now);
        Assert.False(clock.Started);
        Assert.False(clock.IsExpired);
        Assert.Equal(TimeSpan.FromMinutes(10), clock.Remaining);

        Assert.True(clock.TryUse());
        now = now.AddMinutes(9);
        Assert.True(clock.TryUse());
        Assert.Equal(TimeSpan.FromMinutes(1), clock.Remaining);

        now = now.AddMinutes(1);
        Assert.True(clock.IsExpired);
        Assert.False(clock.TryUse());
        now = now.AddHours(5);
        Assert.False(clock.TryUse());
    }

    [Fact]
    public void Reset_gives_a_fresh_trial_for_the_next_game_session()
    {
        var now = DateTime.UtcNow;
        var clock = new TrialClock(TimeSpan.FromMinutes(10), () => now);
        clock.TryUse();
        now = now.AddMinutes(11);
        Assert.True(clock.IsExpired);
        clock.Reset();
        Assert.False(clock.IsExpired);
        Assert.True(clock.TryUse());
    }
}
