using Pulsar.Core.Licensing;
using Xunit;

namespace Pulsar.Core.Tests;

public class DemoLimitsTests
{
    [Fact]
    public void Only_the_game_mode_optimization_is_free()
    {
        Assert.True(DemoLimits.IsOptimizationFree("gaming.game-mode"));
        Assert.False(DemoLimits.IsOptimizationFree("gaming.power-plan"));
        Assert.False(DemoLimits.IsOptimizationFree(""));
    }

    [Fact]
    public void Only_temp_files_cleanup_is_free()
    {
        Assert.True(DemoLimits.IsCleanupFree("cleanup.temp-files"));
        Assert.False(DemoLimits.IsCleanupFree("cleanup.cache-chrome"));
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
