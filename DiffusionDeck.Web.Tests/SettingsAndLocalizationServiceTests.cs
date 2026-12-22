using System.Text.Json;
using DiffusionDeck.Common;
using DiffusionDeck.Web.Models;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class SettingsAndLocalizationServiceTests
{
    [Fact]
    public void SettingsService_CreatesDefaultsMigratesUpdatesAndResets()
    {
        WebTestHelper.CleanAppDataFiles();
        var configPath = Path.Combine(AppInfo.DataDir, "web-config.json");

        // Fresh default creation
        var svc = new SettingsService(NullLogger<SettingsService>.Instance);
        Assert.True(File.Exists(configPath));
        Assert.Equal(WebSettings.CurrentSchemaVersion, svc.Current.SchemaVersion);

        int changedCount = 0;
        svc.OnChanged += () => changedCount++;

        svc.Update(s => s.PageSize = 42);
        Assert.Equal(42, svc.Current.PageSize);
        Assert.Equal(1, changedCount);

        svc.Current.DarkMode = false;
        svc.Save();
        Assert.Equal(2, changedCount);

        // Reload persisted value
        var reloaded = new SettingsService(NullLogger<SettingsService>.Instance);
        Assert.Equal(42, reloaded.Current.PageSize);
        Assert.False(reloaded.Current.DarkMode);

        // Reset to defaults
        reloaded.ResetToDefaults();
        Assert.Equal(100, reloaded.Current.PageSize);
        Assert.True(reloaded.Current.DarkMode);

        // Schema migration 0 -> 1 adds .mp4 and .webm
        var legacy = new WebSettings { SchemaVersion = 0, FileExtensions = ".png, .jpg" };
        File.WriteAllText(configPath, JsonSerializer.Serialize(legacy));

        var migrated = new SettingsService(NullLogger<SettingsService>.Instance);
        Assert.Equal(WebSettings.CurrentSchemaVersion, migrated.Current.SchemaVersion);
        Assert.Contains(".mp4", migrated.Current.FileExtensions);
        Assert.Contains(".webm", migrated.Current.FileExtensions);
    }

    [Fact]
    public void LocalizationService_LoadsDictionariesFormatsAndSwitchesLanguage()
    {
        WebTestHelper.CleanAppDataFiles();
        var settings = new SettingsService(NullLogger<SettingsService>.Instance);
        var loc = new LocalizationService(settings, NullLogger<LocalizationService>.Instance);

        Assert.Contains(loc.AvailableLanguages, l => l.Code == "auto");
        Assert.Contains(loc.AvailableLanguages, l => l.Code == "en-US");
        Assert.Contains(loc.AvailableLanguages, l => l.Code == "ja-JP");

        int langChanges = 0;
        loc.OnLanguageChanged += () => langChanges++;

        loc.SetLanguage("en-US");
        Assert.Equal("en-US", loc.ActiveLanguageCode);

        // Missing key returns the key itself
        Assert.Equal("__no_such_key__", loc["__no_such_key__"]);

        // Format replaces placeholders and handles null
        Assert.Equal("__fmt_key__", loc.Format("__fmt_key__", ("x", null)));

        loc.SetLanguage("ja-JP");
        Assert.Equal("ja-JP", loc.ActiveLanguageCode);
        Assert.True(langChanges >= 1);

        loc.ToggleQuickLanguage();
        Assert.Equal("en-US", loc.ActiveLanguageCode);

        loc.ToggleQuickLanguage();
        Assert.Equal("ja-JP", loc.ActiveLanguageCode);

        // Prefix match ("en" -> "en-US")
        loc.SetLanguage("en");
        Assert.Equal("en-US", loc.ActiveLanguageCode);

        // Empty resets configured language to "auto"
        loc.SetLanguage("");
        Assert.Equal("auto", loc.ConfiguredLanguage);
    }
}
