using System.Text.Json;
using DiffusionDeck.ComfyUI;
using DiffusionDeck.Web.Models;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Velopack.Locators;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class AppUpdateServiceTests
{
    private static readonly string[] ExpectedUpdateKeys =
    [
        "Update.SectionTitle",
        "Update.LastChecked",
        "Update.LastCheckedNever",
        "Update.AutoCheck",
        "Update.Check",
        "Update.Checking",
        "Update.UpToDate",
        "Update.Available",
        "Update.ReleaseNotes",
        "Update.UpdateNow",
        "Update.UpdateOnNextLaunch",
        "Update.Downloading",
        "Update.Ready",
        "Update.RestartNow",
        "Update.Later",
        "Update.Close",
        "Update.Retry",
        "Update.RestartingTitle",
        "Update.Restarting",
        "Update.RateLimited",
        "Update.Timeout",
        "Update.NotInstalled",
        "Update.Error",
        "Update.ConfirmBusyTitle",
        "Update.ConfirmBusyMessage"
    ];

    [Fact]
    public void WebSettings_UpdatePropertiesDefaultAndPersist()
    {
        WebTestHelper.CleanAppDataFiles();
        var settings = new SettingsService(NullLogger<SettingsService>.Instance);

        Assert.True(settings.Current.AutoCheckUpdates);
        Assert.Null(settings.Current.LastUpdateCheckUtc);

        var timestamp = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
        settings.Update(s =>
        {
            s.AutoCheckUpdates = false;
            s.LastUpdateCheckUtc = timestamp;
        });

        var reloaded = new SettingsService(NullLogger<SettingsService>.Instance);
        Assert.False(reloaded.Current.AutoCheckUpdates);
        Assert.Equal(timestamp, reloaded.Current.LastUpdateCheckUtc);
    }

    [Fact]
    public async Task AppUpdateService_NotInstalledBehaviorAndDismissal()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var scan = new ScanService(store, new NodePropertyCache(), settings, NullLogger<ScanService>.Instance);
            using var model = new ModelService(settings, NullLogger<ModelService>.Instance);
            var shutdown = new AppShutdownService(new FakeHostApplicationLifetime(), scan, model, NullLogger<AppShutdownService>.Instance);

            var service = new AppUpdateService(
                NullLogger<AppUpdateService>.Instance,
                settings,
                shutdown,
                VelopackLocator.CreateDefaultForPlatform());

            Assert.False(service.IsInstalled);
            Assert.Equal(UpdateStatus.NotInstalled, service.Status);
            Assert.Equal("https://github.com/yasuO-z/DiffusionDeck/releases", service.GetReleasePageUrl());

            var checkResult = await service.CheckForUpdatesAsync(force: true);
            Assert.False(checkResult);
            Assert.Equal(UpdateStatus.NotInstalled, service.Status);

            int stateChangedCount = 0;
            service.StateChanged += () => stateChangedCount++;
            Assert.False(service.DismissedForSession);

            service.DismissForSession();
            Assert.True(service.DismissedForSession);
            Assert.Equal(1, stateChangedCount);
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public async Task AppUpdateBackgroundService_ExitsCleanlyWhenDisabledOrNotInstalled()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var scan = new ScanService(store, new NodePropertyCache(), settings, NullLogger<ScanService>.Instance);
            using var model = new ModelService(settings, NullLogger<ModelService>.Instance);
            var shutdown = new AppShutdownService(new FakeHostApplicationLifetime(), scan, model, NullLogger<AppShutdownService>.Instance);
            var updates = new AppUpdateService(
                NullLogger<AppUpdateService>.Instance,
                settings,
                shutdown,
                VelopackLocator.CreateDefaultForPlatform());

            using var disabledBg = new AppUpdateBackgroundService(updates, settings, new UpdateStartupOptions(Disabled: true));
            await disabledBg.StartAsync(CancellationToken.None);
            await disabledBg.StopAsync(CancellationToken.None);

            using var notInstalledBg = new AppUpdateBackgroundService(updates, settings, new UpdateStartupOptions(Disabled: false));
            await notInstalledBg.StartAsync(CancellationToken.None);
            await notInstalledBg.StopAsync(CancellationToken.None);

            Assert.Equal(UpdateStatus.NotInstalled, updates.Status);
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }

    [Theory]
    [InlineData("en-US.json")]
    [InlineData("ja-JP.json")]
    public void Localization_ContainsAllNonEmptyUpdateKeys(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Localization", fileName);
        Assert.True(File.Exists(path), $"Localization file missing: {path}");

        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        Assert.NotNull(dict);

        foreach (var key in ExpectedUpdateKeys)
        {
            Assert.True(dict.TryGetValue(key, out var value), $"Missing key '{key}' in {fileName}");
            Assert.False(string.IsNullOrWhiteSpace(value), $"Empty value for key '{key}' in {fileName}");
        }
    }
}
