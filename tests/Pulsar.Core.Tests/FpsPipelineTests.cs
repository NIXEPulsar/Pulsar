using Pulsar.Core.Gaming;
using Xunit;

namespace Pulsar.Core.Tests;

public class FpsPipelineTests
{
    private static FpsDiagnosisInput In(
        bool requested = true, bool declined = false, bool helper = true, bool exited = false, int? code = null,
        bool pm = true, string? msg = null, bool running = true, long raw = 0, long target = 0, long valid = 0,
        double secs = 20, (string, int)[]? seen = null, string? measured = null) =>
        new("game.exe", requested, declined, helper, exited, code, pm, msg, running, raw, target, valid, secs,
            seen ?? Array.Empty<(string, int)>(), measured);

    [Fact] public void No_request_is_idle() => Assert.Equal(FpsStage.Idle, FpsDiagnosis.Classify(In(requested: false)).Stage);

    [Fact]
    public void Declined_elevation_is_reported_precisely()
    {
        var d = FpsDiagnosis.Classify(In(declined: true));
        Assert.Equal(FpsStage.Failed, d.Stage);
        Assert.Contains("refusée", d.Headline);
        Assert.False(d.Measured);
    }

    [Fact]
    public void Helper_never_started_is_a_failure_only_after_patience()
    {
        Assert.Equal(FpsStage.Starting, FpsDiagnosis.Classify(In(helper: false, secs: 3)).Stage);
        Assert.Equal(FpsStage.Failed, FpsDiagnosis.Classify(In(helper: false, secs: 15)).Stage);
    }

    [Fact]
    public void PresentMon_exit_carries_its_message()
    {
        var d = FpsDiagnosis.Classify(In(pm: false, msg: "access denied"));
        Assert.Equal(FpsStage.Failed, d.Stage);
        Assert.Equal("access denied", d.Reason);
    }

    [Fact]
    public void No_events_at_all_is_distinguished_from_target_silent()
    {
        var none = FpsDiagnosis.Classify(In(raw: 0));
        Assert.Equal(FpsStage.Failed, none.Stage);
        Assert.True(none.CaptureActive);
        Assert.Contains("aucun programme", none.Headline);

        var silent = FpsDiagnosis.Classify(In(raw: 500, target: 0, seen: new[] { ("other.exe", 500) }));
        Assert.Equal(FpsStage.WaitingForFrames, silent.Stage);
        Assert.Contains("other.exe", silent.Reason);
        Assert.False(silent.FramesReceived);
        Assert.False(silent.Measured);
    }

    [Fact]
    public void Game_not_running_is_said_plainly()
    {
        var d = FpsDiagnosis.Classify(In(raw: 100, running: false));
        Assert.False(d.Detected);
        Assert.Contains("n'est pas lancé", d.Headline);
    }

    [Fact]
    public void Few_frames_are_not_yet_a_measurement()
    {
        var d = FpsDiagnosis.Classify(In(raw: 100, target: 10, valid: 10));
        Assert.Equal(FpsStage.ReceivingFrames, d.Stage);
        Assert.True(d.FramesReceived);
        Assert.False(d.Measured);
    }

    [Fact]
    public void Enough_frames_is_measured_and_fallback_is_flagged()
    {
        var ok = FpsDiagnosis.Classify(In(raw: 900, target: 600, valid: 600, measured: "game.exe"));
        Assert.True(ok.Measured);
        Assert.Null(ok.Reason);

        var fb = FpsDiagnosis.Classify(In(raw: 900, target: 600, valid: 600, measured: "other.exe"));
        Assert.True(fb.Measured);
        Assert.Contains("other.exe", fb.Headline);
        Assert.NotNull(fb.Reason);
    }

    [Fact]
    public void FrameStats_are_exact_on_a_known_series()
    {
        // 990 images à 10 ms (100 FPS) + 10 images à 50 ms : moyenne = (9900+500)/1000 = 10,4 ms.
        var f = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToArray();
        var s = FrameStats.Compute(f)!;
        Assert.Equal(1000, s.FrameCount);
        Assert.Equal(10.4, s.AverageFrametimeMs, 6);
        Assert.Equal(1000 / 10.4, s.AverageFps, 6);
        Assert.Equal(20.0, s.OnePercentLowFps, 6);   // 1 % = 10 images les plus lentes = 50 ms
        Assert.Equal(20.0, s.MinFps, 6);             // pire image 50 ms
        Assert.Equal(20.0, s.PointOneLowFps!.Value, 6); // 0,1 % = 1 image = 50 ms
    }

    [Fact]
    public void PointOneLow_needs_enough_frames()
    {
        Assert.Null(FrameStats.Compute(Enumerable.Repeat(16.0, 500).ToArray())!.PointOneLowFps);
        Assert.Null(FrameStats.Compute(Array.Empty<double>()));
    }

    [Fact]
    public void Validator_accepts_a_clean_60fps_series_and_rejects_a_wrong_one()
    {
        var good = Enumerable.Repeat(1000.0 / 60, 600).ToArray(); // 10 s à 60 FPS
        Assert.Equal(FpsValidator.Verdict.Pass, FpsValidator.Overall(FpsValidator.Validate(good, 60, 10)));

        var wrong = Enumerable.Repeat(1000.0 / 30, 300).ToArray(); // 30 FPS alors que 60 attendus
        Assert.Equal(FpsValidator.Verdict.Fail, FpsValidator.Overall(FpsValidator.Validate(wrong, 60, 10)));
    }

    [Fact]
    public void Validator_never_passes_without_data()
    {
        var r = FpsValidator.Validate(Array.Empty<double>(), 60, 10);
        Assert.Equal(FpsValidator.Verdict.Inconclusive, FpsValidator.Overall(r));
        Assert.Equal(FpsValidator.Verdict.Inconclusive, FpsValidator.Overall(FpsValidator.Validate(new[] { 16.6, 16.7 }, 60, 10)));
    }
}
