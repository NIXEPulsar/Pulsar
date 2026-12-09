using Pulsar.Core.Models;
using Pulsar.Core.Settings;
using Xunit;

namespace Pulsar.Core.Tests;

public sealed class SettingsAndSensorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsar-tests-" + Guid.NewGuid());

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void UnavailableSensor_NeverShowsANumber()
    {
        Assert.Equal("N/A", SensorValue.Unavailable("°C").Display());
    }

    [Fact]
    public void AvailableSensor_ShowsValueAndUnit()
    {
        var text = new SensorValue(65, "°C").Display("0");
        Assert.Equal("65 °C", text);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var path = Path.Combine(_dir, "settings.json");
        var s = new SettingsService(path);
        s.Load();
        s.Current.RefreshIntervalMs = 2000;
        s.Current.Language = "en";
        s.Save();

        var reloaded = new SettingsService(path).Load();
        Assert.Equal(2000, reloaded.RefreshIntervalMs);
        Assert.Equal("en", reloaded.Language);
    }

    [Fact]
    public void Settings_CorruptFile_FallsBackToDefaults()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ pas du json");

        var loaded = new SettingsService(path).Load();
        Assert.Equal(1000, loaded.RefreshIntervalMs);
    }

    [Fact]
    public void Settings_CloseBehavior_DefaultsToTray_AndInvalidValuesFallBack()
    {
        Assert.Equal(AppSettings.CloseToTray, new AppSettings().CloseBehavior);
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "{ \"CloseBehavior\": \"n'importe quoi\" }");
        Assert.Equal(AppSettings.CloseToTray, new SettingsService(path).Load().CloseBehavior);
        File.WriteAllText(path, "{ \"CloseBehavior\": \"Exit\" }");
        Assert.Equal(AppSettings.CloseExit, new SettingsService(path).Load().CloseBehavior);
    }

    [Fact]
    public void Settings_OptimizationProfile_InvalidValuesFallBackToCustom()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "{ \"OptimizationProfile\": \"turbo\" }");
        Assert.Equal("custom", new SettingsService(path).Load().OptimizationProfile);
        File.WriteAllText(path, "{ \"OptimizationProfile\": \"gaming\" }");
        Assert.Equal("gaming", new SettingsService(path).Load().OptimizationProfile);
    }

    [Fact]
    public void Settings_CloseBehavior_RoundTrips()
    {
        var path = Path.Combine(_dir, "settings.json");
        var s = new SettingsService(path);
        s.Current.CloseBehavior = AppSettings.CloseExit;
        s.Current.TrayHintShown = true;
        s.Save();
        var reloaded = new SettingsService(path).Load();
        Assert.Equal(AppSettings.CloseExit, reloaded.CloseBehavior);
        Assert.True(reloaded.TrayHintShown);
    }

    [Fact]
    public void Settings_RefreshInterval_IsClampedToProtectTheCpu()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "{\"RefreshIntervalMs\": 5}");

        Assert.Equal(AppSettings.MinRefreshIntervalMs, new SettingsService(path).Load().RefreshIntervalMs);
    }
}

public class OverlayProfileLayoutTests
{
    [Fact]
    public void Normalize_FixesUnknownLayout_AndDefaultsKeepOldBehaviour()
    {
        var p = new Pulsar.Core.Settings.OverlayProfile { Layout = "n'importe quoi" };
        p.Normalize();
        Assert.Equal(Pulsar.Core.Settings.OverlayProfile.LayoutVertical, p.Layout);
        Assert.False(p.ShowAvgFps); Assert.False(p.ShowPointOneLow); Assert.False(p.ShowSession);
        Assert.True(p.ShowFps); Assert.True(p.ShowCpu);
    }
}
