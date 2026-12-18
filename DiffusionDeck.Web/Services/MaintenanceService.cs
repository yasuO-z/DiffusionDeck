using DiffusionDeck.Common;
using DiffusionDeck.Database;

namespace DiffusionDeck.Web.Services;

public class MaintenanceService
{
    private readonly DataStore _dataStore;
    private readonly SettingsService _settingsService;
    private readonly ThumbnailService _thumbnailService;
    private readonly ScanService _scanService;
    private readonly ILogger<MaintenanceService> _logger;
    private readonly SemaphoreSlim _resetLock = new(1, 1);

    public event Func<Task>? OnBeforeDataReset;
    public event Action? OnDataReset;

    public MaintenanceService(
        DataStore dataStore,
        SettingsService settingsService,
        ThumbnailService thumbnailService,
        ScanService scanService,
        ILogger<MaintenanceService> logger)
    {
        _dataStore = dataStore;
        _settingsService = settingsService;
        _thumbnailService = thumbnailService;
        _scanService = scanService;
        _logger = logger;
    }

    public int ClearThumbnailCache()
    {
        var count = _thumbnailService.ClearCache();
        _logger.LogInformation("Cleared thumbnail cache ({Count} files removed)", count);
        return count;
    }

    public async Task ResetAllDataAsync(bool preserveRootFolders)
    {
        await _resetLock.WaitAsync();
        try
        {
            _logger.LogWarning("Starting forced data reset (preserveRootFolders={Preserve})", preserveRootFolders);

            if (OnBeforeDataReset != null)
            {
                foreach (var handler in OnBeforeDataReset.GetInvocationList().Cast<Func<Task>>())
                {
                    await handler();
                }
            }

            // 1. Stop any running scan
            if (_scanService.Status.IsScanning)
            {
                _scanService.Cancel();
                for (int i = 0; i < 50 && _scanService.Status.IsScanning; i++)
                {
                    await Task.Delay(100);
                }
            }

            // 2. Optionally preserve registered root folders
            List<(string Path, bool Recursive, bool Watched)> savedRoots = new();
            if (preserveRootFolders)
            {
                try
                {
                    savedRoots = _dataStore.GetRootFolders()
                        .Where(f => !string.IsNullOrWhiteSpace(f.Path) && Directory.Exists(f.Path))
                        .Select(f => (f.Path, f.Recursive, f.Watched))
                        .ToList();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not read existing root folders prior to reset");
                }
            }

            // 3. Close open DB connections
            _dataStore.Close();

            // 4. Delete SQLite database and WAL/SHM sidecars
            var dbPath = _dataStore.DatabasePath;
            foreach (var candidate in new[] { dbPath, dbPath + "-wal", dbPath + "-shm", dbPath + "-journal" })
            {
                if (File.Exists(candidate))
                {
                    File.Delete(candidate);
                }
            }

            // 5. Clear thumbnail cache
            _thumbnailService.ClearCache();

            // 6. Reset web-config.json to fresh defaults
            _settingsService.ResetToDefaults();

            // 7. Recreate clean DB schema and migrations
            await _dataStore.Create(() => new object(), _ => { });

            // 8. Re-register preserved root folders
            if (preserveRootFolders && savedRoots.Count > 0)
            {
                _settingsService.Update(s => s.FolderWatchInitialized = true);
                foreach (var (path, recursive, watched) in savedRoots)
                {
                    _dataStore.AddRootFolder(path, watched: watched, recursive: recursive);
                }
            }

            _logger.LogInformation("Forced data reset completed (restored {Count} root folders)", savedRoots.Count);
            OnDataReset?.Invoke();
        }
        finally
        {
            _resetLock.Release();
        }
    }
}
