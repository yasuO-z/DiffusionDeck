using DiffusionDeck.ComfyUI;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class FolderDebugLoggingTests : IDisposable
{
    private readonly string _tempDir = WebTestHelper.CreateTempDir();

    public void Dispose() => WebTestHelper.DeleteTempDir(_tempDir);

    private static ILoggerFactory CreateLoggerFactory(SessionLogWriter writer)
    {
        return LoggerFactory.Create(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(writer.DebugEnabled ? LogLevel.Debug : LogLevel.Information);
            builder.AddProvider(new SessionLoggerProvider(writer));
        });
    }

    private static string CreateWatchedLogContent(bool debugEnabled, string dataDir, string watchedFolder, DiffusionDeck.Database.DataStore store)
    {
        var logDir = Path.Combine(dataDir, "logs_" + (debugEnabled ? "debug" : "info"));
        using var writer = new SessionLogWriter(logDir, consoleEnabled: false, debugEnabled: debugEnabled);
        using var loggerFactory = CreateLoggerFactory(writer);

        var settings = new SettingsService(loggerFactory.CreateLogger<SettingsService>());
        settings.Update(s => s.EnableFolderWatch = true);

        var thumbs = new ThumbnailService(loggerFactory.CreateLogger<ThumbnailService>());
        var scan = new ScanService(store, new NodePropertyCache(), settings, loggerFactory.CreateLogger<ScanService>());
        var maintenance = new MaintenanceService(store, settings, thumbs, scan, loggerFactory.CreateLogger<MaintenanceService>());
        using var watcher = new FolderWatcherService(store, scan, settings, maintenance, loggerFactory.CreateLogger<FolderWatcherService>());

        store.AddRootFolder(watchedFolder, watched: true, recursive: true);
        watcher.ReloadWatchers();
        // Reload again so dispose timing path is also exercised
        watcher.ReloadWatchers();

        writer.Dispose();
        return File.ReadAllText(writer.LogFilePath);
    }

    [Fact]
    public async Task FolderWatcher_ReloadWatchers_LogsBreakdownOnlyWhenDebugEnabled()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, dbDir) = await WebTestHelper.CreateTempDbAsync();
        var watchDir = Path.Combine(_tempDir, "watched");
        Directory.CreateDirectory(watchDir);

        try
        {
            var debugLog = CreateWatchedLogContent(debugEnabled: true, _tempDir, watchDir, store);
            Assert.Contains("[WatcherPerf] ReloadWatchers START", debugLog);
            Assert.Contains("[WatcherPerf] Started watcher for", debugLog);
            Assert.Contains("dirExists=", debugLog);
            Assert.Contains("enableRaisingEvents=", debugLog);
            Assert.Contains("[WatcherPerf] ReloadWatchers completed in", debugLog);
            Assert.Contains("lockWait=", debugLog);
            Assert.Contains("dispose=", debugLog);
            Assert.Contains("snapshot=", debugLog);
            Assert.Contains("onStateChanged=", debugLog);

            var infoLog = CreateWatchedLogContent(debugEnabled: false, _tempDir, watchDir, store);
            Assert.DoesNotContain("[WatcherPerf]", infoLog);
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(dbDir);
        }
    }

    [Fact]
    public void LocalOsService_LogsFolderPerfOnlyWhenDebugEnabled()
    {
        var scanTarget = Path.Combine(_tempDir, "browse_target");
        Directory.CreateDirectory(Path.Combine(scanTarget, "sub_a"));
        Directory.CreateDirectory(Path.Combine(scanTarget, "sub_b"));

        string debugContent;
        using (var writer = new SessionLogWriter(Path.Combine(_tempDir, "os_debug"), consoleEnabled: false, debugEnabled: true))
        using (var loggerFactory = CreateLoggerFactory(writer))
        {
            var os = new LocalOsService(loggerFactory.CreateLogger<LocalOsService>());
            var quick = os.GetQuickLocations();
            var subs = os.GetSubdirectories(scanTarget, includeHidden: false);
            Assert.NotEmpty(quick);
            Assert.Equal(2, subs.Count);
            writer.Dispose();
            debugContent = File.ReadAllText(writer.LogFilePath);
        }

        Assert.Contains("[FolderPerf] LocalOs.GetQuickLocations", debugContent);
        Assert.Contains("[FolderPerf] LocalOs.GetSubdirectories", debugContent);

        string infoContent;
        using (var writer = new SessionLogWriter(Path.Combine(_tempDir, "os_info"), consoleEnabled: false, debugEnabled: false))
        using (var loggerFactory = CreateLoggerFactory(writer))
        {
            var os = new LocalOsService(loggerFactory.CreateLogger<LocalOsService>());
            _ = os.GetQuickLocations();
            _ = os.GetSubdirectories(scanTarget, includeHidden: false);
            writer.Dispose();
            infoContent = File.ReadAllText(writer.LogFilePath);
        }

        Assert.DoesNotContain("[FolderPerf]", infoContent);
    }
}
