using System.Collections.Concurrent;
using System.Diagnostics;
using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;

namespace DiffusionDeck.Web.Services;

public record WatcherChangeSummary(
    int Added,
    int Updated,
    int Moved,
    int Restored,
    int MarkedUnavailable,
    int FolderChanges = 0)
{
    public int TotalChanges => Added + Updated + Moved + Restored + MarkedUnavailable + FolderChanges;
}

public sealed class FolderWatcherService : IHostedService, IDisposable
{
    private static readonly TimeSpan DebounceWindow = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StabilityProbeDelay = TimeSpan.FromMilliseconds(200);
    private const int MaxStabilityRetries = 25;

    private enum PendingKind
    {
        Upsert,
        Delete,
        Rename,
        DirectoryDelete
    }

    private sealed record PendingFsEvent(
        PendingKind Kind,
        int RootFolderId,
        string RootPath,
        string FullPath,
        string? OldPath,
        DateTime LastEventUtc,
        int RetryCount = 0);

    private readonly DataStore _dataStore;
    private readonly ScanService _scanService;
    private readonly SettingsService _settingsService;
    private readonly MaintenanceService _maintenanceService;
    private readonly ILogger<FolderWatcherService> _logger;

    private readonly object _watcherLock = new();
    private readonly SemaphoreSlim _drainLock = new(1, 1);
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, PendingFsEvent> _pending =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private CancellationTokenSource? _shutdownCts;
    private Task? _drainTask;
    private volatile bool _isSuspended;
    private bool _disposed;

    public int ActiveWatcherCount { get; private set; }
    public IReadOnlyList<string> WatchedPaths { get; private set; } = Array.Empty<string>();
    public string? LastWarning { get; private set; }
    public string? LastActivityMessage { get; private set; }

    public event Action<WatcherChangeSummary>? OnLibraryChanged;
    public event Action? OnStateChanged;

    public FolderWatcherService(
        DataStore dataStore,
        ScanService scanService,
        SettingsService settingsService,
        MaintenanceService maintenanceService,
        ILogger<FolderWatcherService> logger)
    {
        _dataStore = dataStore;
        _scanService = scanService;
        _settingsService = settingsService;
        _maintenanceService = maintenanceService;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_settingsService.Current.FolderWatchInitialized)
        {
            if (_settingsService.Current.EnableFolderWatch)
            {
                try
                {
                    foreach (var root in _dataStore.GetRootFolders().Where(f => !f.Archived && !f.Excluded && !f.Watched))
                    {
                        _dataStore.SetFolderWatched(root.Id, true);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to initialize Watched flag on existing root folders");
                }
            }

            _settingsService.Update(s => s.FolderWatchInitialized = true);
        }

        try
        {
            var synced = _dataStore.SyncSubfolderAvailability();
            if (synced > 0)
            {
                _logger.LogInformation("Synced/pruned {Count} subfolder record(s) on startup", synced);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to sync subfolder availability on startup");
        }

        _maintenanceService.OnBeforeDataReset += HandleBeforeDataResetAsync;
        _maintenanceService.OnDataReset += HandleDataReset;

        ReloadWatchers();

        _shutdownCts = new CancellationTokenSource();
        _drainTask = Task.Run(() => RunDrainLoopAsync(_shutdownCts.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _maintenanceService.OnBeforeDataReset -= HandleBeforeDataResetAsync;
        _maintenanceService.OnDataReset -= HandleDataReset;

        _shutdownCts?.Cancel();

        lock (_watcherLock)
        {
            DisposeWatchersInternal();
            ActiveWatcherCount = 0;
            WatchedPaths = Array.Empty<string>();
        }

        if (_drainTask != null)
        {
            try
            {
                await _drainTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("FolderWatcherService drain task did not stop within timeout");
            }
        }
    }

    public void ReloadWatchers()
    {
        bool debugPerf = _logger.IsEnabled(LogLevel.Debug);
        long tTotalStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
        var activePaths = new List<string>();
        string? warning = null;

        lock (_watcherLock)
        {
            long tDispose = debugPerf ? Stopwatch.GetTimestamp() : 0;
            DisposeWatchersInternal();
            long disposeTicks = debugPerf ? Stopwatch.GetTimestamp() - tDispose : 0;

            if (_isSuspended || !_settingsService.Current.EnableFolderWatch)
            {
                ActiveWatcherCount = 0;
                WatchedPaths = Array.Empty<string>();
                LastWarning = null;
                _logger.LogInformation("Folder watchers stopped (suspended={Suspended}, enabled={Enabled})",
                    _isSuspended, _settingsService.Current.EnableFolderWatch);
            }
            else
            {
                var sep = Path.DirectorySeparatorChar;
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

                long tSnap = debugPerf ? Stopwatch.GetTimestamp() : 0;
                List<Folder> allFolders;
                try
                {
                    allFolders = _dataStore.GetFoldersSnapshot();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not query folders snapshot to configure watchers");
                    LastWarning = $"Could not load watched folders: {ex.Message}";
                    ActiveWatcherCount = 0;
                    WatchedPaths = Array.Empty<string>();
                    OnStateChanged?.Invoke();
                    return;
                }
                long snapTicks = debugPerf ? Stopwatch.GetTimestamp() - tSnap : 0;

                var excludedPaths = allFolders
                    .Where(f => f.Excluded || f.Archived)
                    .Select(f => NormalizeFullPath(f.Path, sep))
                    .Where(p => !string.IsNullOrEmpty(p))
                    .ToList();

                var watchedRoots = allFolders
                    .Where(f => f.IsRoot && f.Watched && !f.Archived && !f.Excluded && !string.IsNullOrWhiteSpace(f.Path))
                    .Select(f => (Folder: f, NormalizedPath: NormalizeFullPath(f.Path, sep)))
                    .OrderBy(x => x.NormalizedPath.Length)
                    .ThenBy(x => x.NormalizedPath, comparer)
                    .ToList();

                var registeredRecursiveRoots = new List<string>();
                var seenNormalized = new HashSet<string>(comparer);

                foreach (var (root, rootPath) in watchedRoots)
                {
                    if (!seenNormalized.Add(rootPath))
                    {
                        continue;
                    }

                    if (!Directory.Exists(rootPath))
                    {
                        _logger.LogWarning("Watched root folder missing on disk, skipping watcher: {Path}", rootPath);
                        continue;
                    }

                    // Skip creating a duplicate watcher if already covered by an active recursive ancestor root
                    if (IsCoveredByRecursiveAncestor(rootPath, registeredRecursiveRoots, excludedPaths, sep, comparison))
                    {
                        _logger.LogDebug("Skipping redundant watcher for {Path} (covered by recursive ancestor)", rootPath);
                        continue;
                    }

                    long tRootWatch = debugPerf ? Stopwatch.GetTimestamp() : 0;
                    try
                    {
                        var watcher = new FileSystemWatcher(rootPath)
                        {
                            IncludeSubdirectories = root.Recursive,
                            NotifyFilter = NotifyFilters.FileName
                                         | NotifyFilters.DirectoryName
                                         | NotifyFilters.LastWrite
                                         | NotifyFilters.Size,
                            InternalBufferSize = 64 * 1024
                        };

                        var rootId = root.Id;
                        var capturedPath = rootPath;
                        var recursive = root.Recursive;

                        watcher.Created += (_, e) => OnFsCreated(rootId, capturedPath, recursive, e);
                        watcher.Changed += (_, e) => OnFsChanged(rootId, capturedPath, e);
                        watcher.Renamed += (_, e) => OnFsRenamed(rootId, capturedPath, recursive, e);
                        watcher.Deleted += (_, e) => OnFsDeleted(rootId, capturedPath, e);
                        watcher.Error += (_, e) => OnWatcherError(capturedPath, e);

                        watcher.EnableRaisingEvents = true;
                        _watchers.Add(watcher);
                        activePaths.Add(rootPath);
                        if (root.Recursive)
                        {
                            registeredRecursiveRoots.Add(rootPath);
                        }

                        if (debugPerf)
                        {
                            double rootMs = (Stopwatch.GetTimestamp() - tRootWatch) * 1000.0 / Stopwatch.Frequency;
                            _logger.LogDebug("[WatcherPerf] Started watcher for '{Path}' (recursive={Recursive}) in {ElapsedMs:F1}ms",
                                rootPath, root.Recursive, rootMs);
                        }
                    }
                    catch (Exception ex)
                    {
                        warning = $"Watcher limit or OS error on '{rootPath}': {ex.Message}";
                        _logger.LogWarning(ex, "Failed to start FileSystemWatcher for {Path}", rootPath);
                    }
                }

                ActiveWatcherCount = _watchers.Count;
                WatchedPaths = activePaths.AsReadOnly();
                LastWarning = warning;
                _logger.LogInformation("Active folder watchers reloaded: {Count} ({Paths})",
                    ActiveWatcherCount, string.Join(", ", activePaths));

                if (debugPerf)
                {
                    double totalMs = (Stopwatch.GetTimestamp() - tTotalStart) * 1000.0 / Stopwatch.Frequency;
                    double disposeMs = disposeTicks * 1000.0 / Stopwatch.Frequency;
                    double snapMs = snapTicks * 1000.0 / Stopwatch.Frequency;
                    _logger.LogDebug("[WatcherPerf] ReloadWatchers completed in {TotalMs:F1}ms (dispose={DisposeMs:F1}ms, snapshot={SnapMs:F1}ms, active={Count})",
                        totalMs, disposeMs, snapMs, ActiveWatcherCount);
                }
            }
        }

        OnStateChanged?.Invoke();
    }

    private async Task HandleBeforeDataResetAsync()
    {
        _isSuspended = true;
        _pending.Clear();

        lock (_watcherLock)
        {
            DisposeWatchersInternal();
            ActiveWatcherCount = 0;
            WatchedPaths = Array.Empty<string>();
        }

        await _drainLock.WaitAsync();
        _drainLock.Release();
        _logger.LogInformation("FolderWatcherService suspended for data reset");
        OnStateChanged?.Invoke();
    }

    private void HandleDataReset()
    {
        _pending.Clear();
        _isSuspended = false;
        ReloadWatchers();
        _logger.LogInformation("FolderWatcherService resumed after data reset");
    }

    private void DisposeWatchersInternal()
    {
        foreach (var watcher in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch
            {
            }
        }
        _watchers.Clear();
    }

    private void OnFsCreated(int rootId, string rootPath, bool recursive, FileSystemEventArgs e)
    {
        if (_isSuspended || string.IsNullOrWhiteSpace(e.FullPath)) return;
        var fullPath = NormalizePathPreserveRoot(e.FullPath);
        if (IsHiddenOrTempRelativePath(rootPath, fullPath)) return;

        // Closing the Linux inotify new-subdirectory race: files written into a brand-new dir
        // before inotify finishes adding a watch to it are picked up by enumerating the dir.
        if (Directory.Exists(fullPath))
        {
            if (recursive)
            {
                EnqueueDirectoryFilesAsUpsert(rootId, rootPath, fullPath, preserveExistingRename: true);
            }
            return;
        }

        if (HasAllowedMediaExtension(fullPath, GetAllowedExtensions()))
        {
            EnqueueUpsert(rootId, rootPath, fullPath, preserveExistingRename: true);
        }
    }

    private void OnFsChanged(int rootId, string rootPath, FileSystemEventArgs e)
    {
        if (_isSuspended || string.IsNullOrWhiteSpace(e.FullPath)) return;
        var fullPath = NormalizePathPreserveRoot(e.FullPath);
        if (IsHiddenOrTempRelativePath(rootPath, fullPath)) return;
        if (Directory.Exists(fullPath)) return;

        if (HasAllowedMediaExtension(fullPath, GetAllowedExtensions()))
        {
            EnqueueUpsert(rootId, rootPath, fullPath, preserveExistingRename: true);
        }
    }

    private void OnFsRenamed(int rootId, string rootPath, bool recursive, RenamedEventArgs e)
    {
        if (_isSuspended || string.IsNullOrWhiteSpace(e.FullPath) || string.IsNullOrWhiteSpace(e.OldFullPath)) return;

        var oldPath = NormalizePathPreserveRoot(e.OldFullPath);
        var newPath = NormalizePathPreserveRoot(e.FullPath);
        var allowedExts = GetAllowedExtensions();

        if (Directory.Exists(newPath))
        {
            HandleDirectoryRenamed(rootId, rootPath, recursive, oldPath, newPath, allowedExts);
            return;
        }

        bool oldValid = !IsHiddenOrTempRelativePath(rootPath, oldPath) && HasAllowedMediaExtension(oldPath, allowedExts);
        bool newValid = !IsHiddenOrTempRelativePath(rootPath, newPath) && HasAllowedMediaExtension(newPath, allowedExts);

        _pending.TryRemove(oldPath, out var prevOld);

        if (oldValid && newValid)
        {
            var effectiveOld = prevOld is { Kind: PendingKind.Rename, OldPath: not null }
                ? prevOld.OldPath
                : oldPath;

            var now = DateTime.UtcNow;
            _pending.AddOrUpdate(
                newPath,
                _ => new PendingFsEvent(PendingKind.Rename, rootId, rootPath, newPath, effectiveOld, now),
                (_, existing) => existing is { Kind: PendingKind.Rename, OldPath: not null }
                    ? existing with { LastEventUtc = now, RetryCount = 0 }
                    : new PendingFsEvent(PendingKind.Rename, rootId, rootPath, newPath, effectiveOld, now));
        }
        else if (!oldValid && newValid)
        {
            // Common atomic write pattern (e.g. ComfyUI/ffmpeg writing *.tmp -> *.png / *.mp4)
            EnqueueUpsert(rootId, rootPath, newPath, preserveExistingRename: false);
        }
        else if (oldValid && !newValid)
        {
            _pending[oldPath] = new PendingFsEvent(PendingKind.Delete, rootId, rootPath, oldPath, null, DateTime.UtcNow);
        }
    }

    private void OnFsDeleted(int rootId, string rootPath, FileSystemEventArgs e)
    {
        if (_isSuspended || string.IsNullOrWhiteSpace(e.FullPath)) return;
        var fullPath = NormalizePathPreserveRoot(e.FullPath);
        if (IsHiddenOrTempRelativePath(rootPath, fullPath)) return;

        var allowedExts = GetAllowedExtensions();
        if (HasAllowedMediaExtension(fullPath, allowedExts))
        {
            if (_pending.TryRemove(fullPath, out var prev) && prev is { Kind: PendingKind.Rename, OldPath: not null })
            {
                _pending[prev.OldPath] = new PendingFsEvent(PendingKind.Delete, rootId, rootPath, prev.OldPath, null, DateTime.UtcNow);
            }

            _pending[fullPath] = new PendingFsEvent(PendingKind.Delete, rootId, rootPath, fullPath, null, DateTime.UtcNow);
        }
        else
        {
            // On Linux inotify, deleting a folder emits a single Deleted event on the directory path.
            _pending[fullPath] = new PendingFsEvent(PendingKind.DirectoryDelete, rootId, rootPath, fullPath, null, DateTime.UtcNow);
        }
    }

    private void OnWatcherError(string rootPath, ErrorEventArgs e)
    {
        var ex = e.GetException();
        LastWarning = $"Watcher buffer/OS warning on '{rootPath}': {ex?.Message ?? "Unknown error"}";
        _logger.LogWarning(ex, "FileSystemWatcher error on {Path}", rootPath);
        OnStateChanged?.Invoke();
    }

    private void HandleDirectoryRenamed(
        int rootId,
        string rootPath,
        bool recursive,
        string oldDir,
        string newDir,
        HashSet<string> allowedExts)
    {
        var sep = Path.DirectorySeparatorChar;
        var normalizedOld = oldDir.TrimEnd(sep);
        var normalizedNew = newDir.TrimEnd(sep);
        var now = DateTime.UtcNow;

        try
        {
            var tracked = _dataStore.GetImagesUnderDirectoryPrefix(normalizedOld);
            foreach (var img in tracked)
            {
                if (img.Path.Length <= normalizedOld.Length) continue;
                var suffix = img.Path[normalizedOld.Length..];
                var mappedNew = normalizedNew + suffix;

                _pending.TryRemove(img.Path, out _);

                if (!IsHiddenOrTempRelativePath(rootPath, mappedNew) && HasAllowedMediaExtension(mappedNew, allowedExts))
                {
                    _pending[mappedNew] = new PendingFsEvent(PendingKind.Rename, rootId, rootPath, mappedNew, img.Path, now);
                }
                else
                {
                    _pending[img.Path] = new PendingFsEvent(PendingKind.Delete, rootId, rootPath, img.Path, null, now);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed mapping tracked DB paths during directory rename {Old} -> {New}", oldDir, newDir);
        }

        if (recursive && !IsHiddenOrTempRelativePath(rootPath, normalizedNew))
        {
            EnqueueDirectoryFilesAsUpsert(rootId, rootPath, normalizedNew, preserveExistingRename: true);
        }
    }

    private void EnqueueDirectoryFilesAsUpsert(int rootId, string rootPath, string dirPath, bool preserveExistingRename)
    {
        var allowedExts = GetAllowedExtensions();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dirPath, "*", SearchOption.AllDirectories))
            {
                if (_isSuspended) break;
                var norm = NormalizePathPreserveRoot(file);
                if (IsHiddenOrTempRelativePath(rootPath, norm)) continue;
                if (!HasAllowedMediaExtension(norm, allowedExts)) continue;
                EnqueueUpsert(rootId, rootPath, norm, preserveExistingRename);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not enumerate newly created directory {Dir}", dirPath);
        }
    }

    private void EnqueueUpsert(int rootId, string rootPath, string fullPath, bool preserveExistingRename)
    {
        var now = DateTime.UtcNow;
        _pending.AddOrUpdate(
            fullPath,
            _ => new PendingFsEvent(PendingKind.Upsert, rootId, rootPath, fullPath, null, now),
            (_, existing) => preserveExistingRename && existing is { Kind: PendingKind.Rename, OldPath: not null }
                ? existing with { LastEventUtc = now, RetryCount = 0 }
                : new PendingFsEvent(PendingKind.Upsert, rootId, rootPath, fullPath, null, now));
    }

    private async Task RunDrainLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_isSuspended || _pending.IsEmpty) continue;

                try
                {
                    await DrainOnceAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while processing folder watcher events");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DrainOnceAsync(CancellationToken ct)
    {
        await _drainLock.WaitAsync(ct);
        try
        {
            if (_isSuspended || _pending.IsEmpty) return;

            var cutoff = DateTime.UtcNow - DebounceWindow;
            var batch = new List<PendingFsEvent>();
            var pendingCollection = (ICollection<KeyValuePair<string, PendingFsEvent>>)_pending;

            foreach (var kvp in _pending.ToArray())
            {
                if (kvp.Value.LastEventUtc <= cutoff && pendingCollection.Remove(kvp))
                {
                    batch.Add(kvp.Value);
                }
            }

            if (batch.Count == 0) return;

            var sep = Path.DirectorySeparatorChar;
            var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            var allFolders = _dataStore.GetFoldersSnapshot();
            var excludedPaths = allFolders
                .Where(f => f.Excluded || f.Archived)
                .Select(f => f.Path.TrimEnd(sep))
                .Where(p => !string.IsNullOrEmpty(p))
                .ToHashSet(pathComparer);

            var folderCache = allFolders
                .GroupBy(f => f.Path, pathComparer)
                .ToDictionary(g => g.Key, g => g.First(), pathComparer);

            // Batch file stability check (detect half-written files with a single delay for all candidates)
            var probeInitial = new List<(PendingFsEvent Event, long Length, DateTime LastWriteUtc)>();
            var stableEvents = new List<PendingFsEvent>();

            foreach (var ev in batch)
            {
                if (ev.Kind is PendingKind.Upsert or PendingKind.Rename)
                {
                    if (File.Exists(ev.FullPath))
                    {
                        try
                        {
                            var fi = new FileInfo(ev.FullPath);
                            if (fi.Exists && fi.Length > 0)
                            {
                                probeInitial.Add((ev, fi.Length, fi.LastWriteTimeUtc));
                            }
                            else
                            {
                                RequeueUnstable(ev);
                            }
                        }
                        catch (IOException)
                        {
                            RequeueUnstable(ev);
                        }
                    }
                    else
                    {
                        // Missing at drain time (either deleted quickly or moved+deleted)
                        stableEvents.Add(ev);
                    }
                }
                else
                {
                    stableEvents.Add(ev);
                }
            }

            if (probeInitial.Count > 0)
            {
                await Task.Delay(StabilityProbeDelay, ct);
                if (_isSuspended) return;

                foreach (var (ev, initialLen, initialMtime) in probeInitial)
                {
                    if (IsFileStableAndReadable(ev.FullPath, initialLen, initialMtime))
                    {
                        stableEvents.Add(ev);
                    }
                    else
                    {
                        RequeueUnstable(ev);
                    }
                }
            }

            if (stableEvents.Count == 0 || _isSuspended) return;

            var upsertsToIngest = new List<(int RootFolderId, string FilePath)>();
            var unavailableIds = new List<int>();
            int movedCount = 0;
            int restoredCount = 0;
            int folderChanges = 0;
            bool needPruneFolders = false;

            foreach (var ev in stableEvents)
            {
                if (ct.IsCancellationRequested || _isSuspended) break;

                switch (ev.Kind)
                {
                    case PendingKind.Rename:
                    {
                        var oldPath = ev.OldPath;
                        var newPath = ev.FullPath;
                        bool newInsideExcluded = IsInsideExcluded(newPath, excludedPaths, sep, pathComparison);

                        if (newInsideExcluded || !File.Exists(newPath))
                        {
                            if (!string.IsNullOrEmpty(oldPath) && !File.Exists(oldPath))
                            {
                                var oldState = _dataStore.GetImageFileStateByPath(oldPath);
                                if (oldState != null && !oldState.Unavailable)
                                {
                                    unavailableIds.Add(oldState.Id);
                                }
                            }
                            break;
                        }

                        var oldStateExisting = !string.IsNullOrEmpty(oldPath) ? _dataStore.GetImageFileStateByPath(oldPath) : null;
                        var newStateExisting = _dataStore.GetImageFileStateByPath(newPath);

                        if (oldStateExisting != null && newStateExisting == null)
                        {
                            _dataStore.MoveImage(oldStateExisting.Id, newPath, folderCache);
                            MediaUrl.Touch(newPath);
                            movedCount++;
                            needPruneFolders = true;

                            if (oldStateExisting.Unavailable)
                            {
                                _dataStore.SetUnavailable(new[] { oldStateExisting.Id }, false);
                                restoredCount++;
                            }

                            var fi = new FileInfo(newPath);
                            if (fi.Exists &&
                                (fi.Length != oldStateExisting.FileSize ||
                                 Math.Abs((fi.LastWriteTime - oldStateExisting.ModifiedDate).TotalMilliseconds) >= 50))
                            {
                                upsertsToIngest.Add((ev.RootFolderId, newPath));
                            }
                        }
                        else
                        {
                            if (oldStateExisting != null && newStateExisting != null && oldStateExisting.Id != newStateExisting.Id && !File.Exists(oldPath))
                            {
                                unavailableIds.Add(oldStateExisting.Id);
                            }
                            upsertsToIngest.Add((ev.RootFolderId, newPath));
                        }
                        break;
                    }

                    case PendingKind.Upsert:
                    {
                        if (IsInsideExcluded(ev.FullPath, excludedPaths, sep, pathComparison))
                        {
                            break;
                        }

                        if (!File.Exists(ev.FullPath))
                        {
                            var state = _dataStore.GetImageFileStateByPath(ev.FullPath);
                            if (state != null && !state.Unavailable)
                            {
                                unavailableIds.Add(state.Id);
                            }
                            break;
                        }

                        upsertsToIngest.Add((ev.RootFolderId, ev.FullPath));
                        break;
                    }

                    case PendingKind.Delete:
                    {
                        if (File.Exists(ev.FullPath))
                        {
                            // Delete-and-recreate race: file exists on disk again
                            EnqueueUpsert(ev.RootFolderId, ev.RootPath, ev.FullPath, preserveExistingRename: false);
                            break;
                        }

                        var state = _dataStore.GetImageFileStateByPath(ev.FullPath);
                        if (state != null && !state.Unavailable)
                        {
                            unavailableIds.Add(state.Id);
                        }
                        break;
                    }

                    case PendingKind.DirectoryDelete:
                    {
                        if (Directory.Exists(ev.FullPath))
                        {
                            folderChanges += _dataStore.SetSubfoldersUnavailableByPrefix(ev.FullPath, false);
                            break;
                        }

                        var trackedUnderDir = _dataStore.GetImagesUnderDirectoryPrefix(ev.FullPath);
                        foreach (var img in trackedUnderDir)
                        {
                            if (!img.Unavailable && !File.Exists(img.Path))
                            {
                                unavailableIds.Add(img.Id);
                            }
                        }

                        folderChanges += _dataStore.SetSubfoldersUnavailableByPrefix(ev.FullPath, true);
                        needPruneFolders = true;
                        break;
                    }
                }
            }

            int addedCount = 0;
            int updatedCount = 0;
            int unavailableCount = 0;

            if (upsertsToIngest.Count > 0 && !_isSuspended)
            {
                var res = await _scanService.IngestSpecificFilesAsync(upsertsToIngest, ct);
                addedCount += res.Added;
                updatedCount += res.Updated;
                restoredCount += res.Restored;
            }

            if (unavailableIds.Count > 0 && !_isSuspended)
            {
                var distinctIds = unavailableIds.Distinct().ToList();
                _dataStore.SetUnavailable(distinctIds, true);
                unavailableCount = distinctIds.Count;
            }

            if (needPruneFolders && !_isSuspended)
            {
                folderChanges += _dataStore.PruneMissingEmptySubfolders();
            }

            var summary = new WatcherChangeSummary(addedCount, updatedCount, movedCount, restoredCount, unavailableCount, folderChanges);
            if (summary.TotalChanges > 0)
            {
                var parts = new List<string>();
                if (summary.Added > 0) parts.Add($"+{summary.Added} added");
                if (summary.Updated > 0) parts.Add($"{summary.Updated} updated");
                if (summary.Moved > 0) parts.Add($"{summary.Moved} moved");
                if (summary.Restored > 0) parts.Add($"{summary.Restored} restored");
                if (summary.MarkedUnavailable > 0) parts.Add($"{summary.MarkedUnavailable} missing");
                if (summary.FolderChanges > 0) parts.Add($"{summary.FolderChanges} folder(s)");
                LastActivityMessage = string.Join(", ", parts);

                _logger.LogInformation(
                    "Watcher applied changes: added={Added}, updated={Updated}, moved={Moved}, restored={Restored}, unavailable={Unavailable}, folders={Folders}",
                    summary.Added, summary.Updated, summary.Moved, summary.Restored, summary.MarkedUnavailable, summary.FolderChanges);

                OnLibraryChanged?.Invoke(summary);
                OnStateChanged?.Invoke();
            }
        }
        finally
        {
            _drainLock.Release();
        }
    }

    private void RequeueUnstable(PendingFsEvent ev)
    {
        if (ev.RetryCount < MaxStabilityRetries)
        {
            _pending.TryAdd(ev.FullPath, ev with
            {
                LastEventUtc = DateTime.UtcNow,
                RetryCount = ev.RetryCount + 1
            });
        }
        else
        {
            _logger.LogWarning("Dropping watcher event after {Retries} stability retries: {Path}",
                MaxStabilityRetries, ev.FullPath);
        }
    }

    private static bool IsFileStableAndReadable(string path, long initialLen, DateTime initialMtimeUtc)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length <= 0 || fi.Length != initialLen || fi.LastWriteTimeUtc != initialMtimeUtc)
            {
                return false;
            }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private HashSet<string> GetAllowedExtensions()
    {
        return _settingsService.Current.FileExtensions
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e : "." + e)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool HasAllowedMediaExtension(string path, HashSet<string> allowedExts)
    {
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && allowedExts.Contains(ext);
    }

    private static bool IsHiddenOrTempRelativePath(string rootPath, string fullPath)
    {
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(fileName)) return true;

        if (fileName.StartsWith('.') ||
            fileName.EndsWith("~", StringComparison.Ordinal) ||
            fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".swp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Only inspect path segments *inside* rootPath so dot-directories above rootPath (e.g. ~/.config) don't suppress valid roots
        string relative;
        try
        {
            relative = Path.GetRelativePath(rootPath, fullPath);
        }
        catch
        {
            return false;
        }

        if (string.IsNullOrEmpty(relative) || relative == "." || relative.StartsWith("..", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part.StartsWith('.'))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizePathPreserveRoot(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        var trimmed = path.TrimEnd(sep);
        return string.IsNullOrEmpty(trimmed) ? sep.ToString() : trimmed;
    }

    private static string NormalizeFullPath(string path, char sep)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(sep);
            return string.IsNullOrEmpty(full) ? sep.ToString() : full;
        }
        catch
        {
            var trimmed = path.TrimEnd(sep);
            return string.IsNullOrEmpty(trimmed) ? sep.ToString() : trimmed;
        }
    }

    private static bool IsCoveredByRecursiveAncestor(
        string candidateRoot,
        List<string> activeRecursiveRoots,
        List<string> excludedPaths,
        char sep,
        StringComparison comparison)
    {
        foreach (var ancestor in activeRecursiveRoots)
        {
            if (!candidateRoot.StartsWith(ancestor + sep, comparison))
            {
                continue;
            }

            bool hasExcludedInBetween = excludedPaths.Any(excl =>
                excl.StartsWith(ancestor + sep, comparison) &&
                (candidateRoot.Equals(excl, comparison) || candidateRoot.StartsWith(excl + sep, comparison)));

            if (!hasExcludedInBetween)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsInsideExcluded(string filePath, HashSet<string> excludedPaths, char sep, StringComparison comparison)
    {
        if (excludedPaths.Count == 0) return false;
        var dir = Path.GetDirectoryName(filePath)?.TrimEnd(sep);
        if (string.IsNullOrEmpty(dir)) return false;

        foreach (var excl in excludedPaths)
        {
            if (dir.Equals(excl, comparison) || dir.StartsWith(excl + sep, comparison))
            {
                return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _maintenanceService.OnBeforeDataReset -= HandleBeforeDataResetAsync;
        _maintenanceService.OnDataReset -= HandleDataReset;

        _shutdownCts?.Cancel();
        lock (_watcherLock)
        {
            DisposeWatchersInternal();
        }
        _shutdownCts?.Dispose();
        _drainLock.Dispose();
    }
}
