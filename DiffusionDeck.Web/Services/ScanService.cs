using System.Diagnostics;
using DiffusionDeck.Common;
using DiffusionDeck.ComfyUI;
using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;
using DiffusionDeck.IO;
using DiffusionDeck.Web.Models;
using ComfyNode = DiffusionDeck.ComfyUI.Node;
using ImageModel = DiffusionDeck.Database.Models.Image;

namespace DiffusionDeck.Web.Services;

public record ScanStatus(
    bool IsScanning,
    int Processed,
    int Total,
    int Added,
    int Errors,
    string Message);

public class ScanService
{
    private readonly DataStore _dataStore;
    private readonly NodePropertyCache _nodePropertyCache;
    private readonly SettingsService _settingsService;
    private readonly ILogger<ScanService> _logger;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _ingestLock = new(1, 1);
    private CancellationTokenSource? _cts;

    public ScanStatus Status { get; private set; } = new(false, 0, 0, 0, 0, "Idle");
    public event Action? OnStatusChanged;
    public event Action? OnScanCompleted;

    public ScanService(
        DataStore dataStore,
        NodePropertyCache nodePropertyCache,
        SettingsService settingsService,
        ILogger<ScanService> logger)
    {
        _dataStore = dataStore;
        _nodePropertyCache = nodePropertyCache;
        _settingsService = settingsService;
        _logger = logger;
    }

    public bool TryStartScanAll(bool rebuild = false)
    {
        return TryStartScan(null, rebuild);
    }

    public bool TryStartScanFolder(int folderId, bool rebuild = false)
    {
        return TryStartScan(folderId, rebuild);
    }

    public void Cancel()
    {
        lock (_stateLock)
        {
            _cts?.Cancel();
        }
    }

    private bool TryStartScan(int? targetFolderId, bool rebuild)
    {
        CancellationToken token;
        lock (_stateLock)
        {
            if (Status.IsScanning)
            {
                return false;
            }
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            UpdateStatus(new ScanStatus(true, 0, 0, 0, 0, "Gathering files..."));
        }

        _ = Task.Run(() => RunScanAsync(targetFolderId, rebuild, token), CancellationToken.None);
        return true;
    }

    private async Task RunScanAsync(int? targetFolderId, bool rebuild, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        bool debugPerf = _logger.IsEnabled(LogLevel.Debug);
        var perf = debugPerf ? new ScanPerformanceTracker() : null;
        int addedTotal = 0;
        int processedTotal = 0;
        int totalFiles = 0;
        int errorTotal = 0;
        int videoTotal = 0;

        try
        {
            long tLock = perf != null ? Stopwatch.GetTimestamp() : 0;
            await _ingestLock.WaitAsync(token);
            if (perf != null) perf.LockWaitTicks += Stopwatch.GetTimestamp() - tLock;

            try
            {
                var settings = _settingsService.Current;

                long tFolders = perf != null ? Stopwatch.GetTimestamp() : 0;
                var allFolders = _dataStore.GetFoldersSnapshot();
                if (perf != null) perf.LoadFoldersTicks += Stopwatch.GetTimestamp() - tFolders;

                var rootFolders = targetFolderId.HasValue
                    ? allFolders.Where(f => f.Id == targetFolderId.Value).ToList()
                    : allFolders.Where(f => f.IsRoot && !f.Archived && !f.Excluded).ToList();

                var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                var excludedPaths = allFolders
                    .Where(f => f.Excluded || f.Archived)
                    .Select(f => f.Path)
                    .ToHashSet(pathComparer);

                long tPaths = perf != null ? Stopwatch.GetTimestamp() : 0;
                var dbExistingPaths = _dataStore.GetImagePaths()
                    .Select(p => p.Path)
                    .ToHashSet(pathComparer);
                if (perf != null) perf.LoadExistingPathsTicks += Stopwatch.GetTimestamp() - tPaths;

                var ignorePaths = rebuild ? new HashSet<string>(pathComparer) : dbExistingPaths;

                _logger.LogInformation("Scan started (rebuild={Rebuild}, extensions='{Extensions}', folders={FolderCount}, existingInDb={Existing})",
                    rebuild, settings.FileExtensions, rootFolders.Count, dbExistingPaths.Count);

                if (perf != null)
                {
                    _logger.LogDebug("[ScanPerf] Init completed: lockWait={LockWaitMs:F1}ms, foldersSnapshot={FoldersMs:F1}ms ({FolderRows} rows), existingPaths={PathsMs:F1}ms ({Existing} paths)",
                        ScanPerformanceTracker.Ms(perf.LockWaitTicks),
                        ScanPerformanceTracker.Ms(perf.LoadFoldersTicks), allFolders.Count,
                        ScanPerformanceTracker.Ms(perf.LoadExistingPathsTicks), dbExistingPaths.Count);
                }

                int extensionCount = settings.FileExtensions
                    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Length;

                var workItems = new List<(int RootFolderId, string FilePath)>();
                foreach (var root in rootFolders)
                {
                    if (token.IsCancellationRequested) break;
                    if (!Directory.Exists(root.Path))
                    {
                        _logger.LogWarning("Root folder missing on disk, skipping: {Path}", root.Path);
                        continue;
                    }

                    UpdateStatus(new ScanStatus(true, 0, 0, 0, 0, $"Discovering files in {root.Path}..."), perf);
                    long tDiscover = perf != null ? Stopwatch.GetTimestamp() : 0;
                    var files = MetadataScanner.GetFiles(
                        root.Path,
                        settings.FileExtensions,
                        ignorePaths,
                        root.Recursive,
                        excludedPaths,
                        token).ToList();
                    long discoverElapsed = perf != null ? Stopwatch.GetTimestamp() - tDiscover : 0;

                    if (perf != null)
                    {
                        perf.RecordFolderDiscovery(root.Path, root.Recursive, extensionCount, files.Count, discoverElapsed);
                        _logger.LogDebug("[ScanPerf] Discovered folder '{Path}' (recursive={Recursive}, exts={ExtCount}) => {Count} files in {ElapsedMs:F1}ms",
                            root.Path, root.Recursive, extensionCount, files.Count, ScanPerformanceTracker.Ms(discoverElapsed));
                    }

                    var extBreakdown = files
                        .GroupBy(f => Path.GetExtension(f).ToLowerInvariant())
                        .OrderByDescending(g => g.Count())
                        .Select(g => $"{g.Key}={g.Count()}");
                    _logger.LogInformation("Folder '{Path}' (recursive={Recursive}): discovered {Count} files [{Breakdown}]",
                        root.Path, root.Recursive, files.Count, string.Join(", ", extBreakdown));

                    var rootId = root.IsRoot ? root.Id : ResolveRootFolderId(root, allFolders);
                    foreach (var file in files)
                    {
                        workItems.Add((rootId, file));
                    }
                }

                var total = workItems.Count;
                totalFiles = total;
                _logger.LogInformation("Total files queued for scan: {Count}", total);
                if (total == 0)
                {
                    sw.Stop();
                    if (perf != null)
                    {
                        _logger.LogDebug("{Summary}", perf.FormatSummary(sw.ElapsedTicks, 0, 0, 0, 0, token.IsCancellationRequested));
                    }
                    UpdateStatus(new ScanStatus(false, 0, 0, 0, 0, "No new media found."), perf);
                    return;
                }

                UpdateStatus(new ScanStatus(true, 0, total, 0, 0, $"Scanning 0 / {total}..."), perf);

                long tLoopSetup = perf != null ? Stopwatch.GetTimestamp() : 0;
                var parser = new ComfyUIParser(_nodePropertyCache);
                var folderCache = allFolders
                    .GroupBy(f => f.Path, pathComparer)
                    .ToDictionary(g => g.Key, g => g.First(), pathComparer);
                var nsfwTags = settings.AutoTagNsfw
                    ? settings.NsfwTags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList()
                    : new List<string>();

                const int batchSize = 250;
                var imageBatch = new List<ImageModel>(batchSize);
                var nodeBatch = new List<ComfyNode>(batchSize * 16);
                if (perf != null) perf.LoopSetupTicks += Stopwatch.GetTimestamp() - tLoopSetup;

                long tDbOpen = perf != null ? Stopwatch.GetTimestamp() : 0;
                using var conn = _dataStore.OpenConnection();
                if (perf != null) perf.DbOpenTicks += Stopwatch.GetTimestamp() - tDbOpen;

                foreach (var (rootFolderId, filePath) in workItems)
                {
                    if (token.IsCancellationRequested) break;

                    try
                    {
                        var fileTiming = perf != null ? new MetadataReadTiming() : null;
                        if (BuildImageAndNodes(rootFolderId, filePath, parser, settings, nsfwTags, out var image, out var nodes, out var modelBuildTicks, fileTiming) && image != null)
                        {
                            imageBatch.Add(image);
                            if (nodes.Count > 0)
                            {
                                nodeBatch.AddRange(nodes);
                            }

                            if (image.Type == ImageType.Video) videoTotal++;
                            if (image.HasError)
                            {
                                errorTotal++;
                            }
                        }

                        if (perf != null && fileTiming != null)
                        {
                            var slowLog = perf.RecordFileRead(filePath, fileTiming, modelBuildTicks);
                            if (slowLog != null)
                            {
                                _logger.LogDebug("[ScanPerf] Slow file: {Details}", slowLog);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        errorTotal++;
                        _logger.LogWarning(ex, "Scan error for {FilePath}", filePath);
                    }

                    processedTotal++;

                    if (imageBatch.Count >= batchSize)
                    {
                        var batchDbTiming = perf != null ? new DbWriteTiming() : null;
                        long tFlush = perf != null ? Stopwatch.GetTimestamp() : 0;
                        var flushResult = FlushBatch(conn, imageBatch, nodeBatch, folderCache, dbExistingPaths, token, batchDbTiming);
                        addedTotal += flushResult.TotalSaved;

                        if (perf != null && batchDbTiming != null)
                        {
                            long flushElapsed = Stopwatch.GetTimestamp() - tFlush;
                            var batchLine = perf.RecordBatchFlush(
                                flushElapsed, batchDbTiming,
                                flushResult.Inserted, flushResult.Updated, flushResult.NodesFlushed,
                                processedTotal, total, sw.ElapsedTicks);
                            _logger.LogDebug("{BatchPerf}", batchLine);
                        }

                        UpdateStatus(new ScanStatus(true, processedTotal, total, addedTotal, errorTotal,
                            $"Scanning {processedTotal} / {total} (Saved: {addedTotal})"), perf);
                    }
                    else if (processedTotal % 25 == 0)
                    {
                        UpdateStatus(new ScanStatus(true, processedTotal, total, addedTotal, errorTotal,
                            $"Scanning {processedTotal} / {total} (Saved: {addedTotal})"), perf);
                    }
                }

                if (imageBatch.Count > 0)
                {
                    var batchDbTiming = perf != null ? new DbWriteTiming() : null;
                    long tFlush = perf != null ? Stopwatch.GetTimestamp() : 0;
                    var flushResult = FlushBatch(conn, imageBatch, nodeBatch, folderCache, dbExistingPaths, token, batchDbTiming);
                    addedTotal += flushResult.TotalSaved;

                    if (perf != null && batchDbTiming != null)
                    {
                        long flushElapsed = Stopwatch.GetTimestamp() - tFlush;
                        var batchLine = perf.RecordBatchFlush(
                            flushElapsed, batchDbTiming,
                            flushResult.Inserted, flushResult.Updated, flushResult.NodesFlushed,
                            processedTotal, total, sw.ElapsedTicks);
                        _logger.LogDebug("{BatchPerf}", batchLine);
                    }
                }

                sw.Stop();
                var finalMsg = token.IsCancellationRequested
                    ? $"Scan cancelled ({processedTotal} / {total}, Saved: {addedTotal})"
                    : $"Scan complete: {addedTotal} items saved (videos: {videoTotal}, errors: {errorTotal}) in {sw.Elapsed.TotalSeconds:F1}s";
                _logger.LogInformation("{Message}", finalMsg);
                UpdateStatus(new ScanStatus(false, processedTotal, total, addedTotal, errorTotal, finalMsg), perf);
                if (perf != null)
                {
                    _logger.LogDebug("{Summary}", perf.FormatSummary(sw.ElapsedTicks, processedTotal, total, addedTotal, errorTotal, token.IsCancellationRequested));
                }
            }
            finally
            {
                _ingestLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            var cancelMsg = $"Scan cancelled ({processedTotal} / {Status.Total}, Saved: {addedTotal})";
            _logger.LogInformation("{Message}", cancelMsg);
            UpdateStatus(new ScanStatus(false, processedTotal, Status.Total, addedTotal, errorTotal, cancelMsg), perf);
            if (perf != null)
            {
                _logger.LogDebug("{Summary}", perf.FormatSummary(sw.ElapsedTicks, processedTotal, totalFiles > 0 ? totalFiles : Status.Total, addedTotal, errorTotal, cancelled: true));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scan failed");
            Logger.Log(ex);
            UpdateStatus(new ScanStatus(false, processedTotal, Status.Total, addedTotal, errorTotal + 1, $"Scan failed: {ex.Message}"));
        }
        finally
        {
            lock (_stateLock)
            {
                _cts?.Dispose();
                _cts = null;
            }
            OnScanCompleted?.Invoke();
        }

        await Task.CompletedTask;
    }

    private (int TotalSaved, int Inserted, int Updated, int NodesFlushed) FlushBatch(
        SQLite.SQLiteConnection conn,
        List<ImageModel> imageBatch,
        List<ComfyNode> nodeBatch,
        Dictionary<string, Folder> folderCache,
        HashSet<string> dbExistingPaths,
        CancellationToken token,
        DbWriteTiming? dbTiming = null)
    {
        if (imageBatch.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        var storeWorkflow = _settingsService.Current.StoreWorkflow;
        var includeProperties = storeWorkflow
            ? new[] { nameof(ImageModel.Workflow) }
            : Array.Empty<string>();

        var toUpdate = new List<ImageModel>();
        var toAdd = new List<ImageModel>();

        foreach (var img in imageBatch)
        {
            if (dbExistingPaths.Contains(img.Path))
            {
                toUpdate.Add(img);
            }
            else
            {
                toAdd.Add(img);
            }
        }

        int inserted = 0;
        int updated = 0;
        int nodesFlushed = 0;

        conn.BeginTransaction();
        try
        {
            if (toUpdate.Count > 0)
            {
                updated = _dataStore.UpdateImagesByPath(conn, toUpdate, includeProperties, folderCache, token, dbTiming);
                if (storeWorkflow && nodeBatch.Count > 0)
                {
                    var updatedSet = toUpdate.ToHashSet();
                    var updateNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && updatedSet.Contains(img)).ToList();
                    if (updateNodes.Count > 0)
                    {
                        _dataStore.UpdateNodes(conn, updateNodes, token, dbTiming);
                        nodesFlushed += updateNodes.Count;
                    }
                }
            }

            if (toAdd.Count > 0)
            {
                inserted = _dataStore.AddImages(conn, toAdd, includeProperties, folderCache, token, dbTiming);
                if (storeWorkflow && nodeBatch.Count > 0)
                {
                    var addedSet = toAdd.ToHashSet();
                    var addNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && addedSet.Contains(img)).ToList();
                    if (addNodes.Count > 0)
                    {
                        _dataStore.AddNodes(conn, addNodes, token, dbTiming);
                        nodesFlushed += addNodes.Count;
                    }
                }
            }

            long tCommit = dbTiming != null ? Stopwatch.GetTimestamp() : 0;
            conn.Commit();
            if (dbTiming != null) dbTiming.CommitTicks += Stopwatch.GetTimestamp() - tCommit;

            foreach (var img in toAdd)
            {
                if (img.Id > 0)
                {
                    dbExistingPaths.Add(img.Path);
                }
            }
        }
        catch
        {
            try { conn.Rollback(); } catch { }
            throw;
        }

        imageBatch.Clear();
        nodeBatch.Clear();
        return (inserted + updated, inserted, updated, nodesFlushed);
    }

    public async Task<(int Added, int Updated, int Restored, int Errors)> IngestSpecificFilesAsync(
        IReadOnlyCollection<(int RootFolderId, string FilePath)> items,
        CancellationToken token)
    {
        if (items.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        bool debugPerf = _logger.IsEnabled(LogLevel.Debug);
        long tTotalStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
        long tLockWait = 0, tInit = 0, tStatAndState = 0, tMetadata = 0, tDbFlush = 0;
        long tHash = 0, tMeta = 0, tComfy = 0, tFfprobe = 0, tStealth = 0;
        var dbTiming = debugPerf ? new DbWriteTiming() : null;

        await _ingestLock.WaitAsync(token);
        if (debugPerf) tLockWait = Stopwatch.GetTimestamp() - tTotalStart;

        try
        {
            long tInitStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
            var settings = _settingsService.Current;
            var allFolders = _dataStore.GetFoldersSnapshot();
            var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var sep = Path.DirectorySeparatorChar;

            var excludedPaths = allFolders
                .Where(f => f.Excluded || f.Archived)
                .Select(f => f.Path.TrimEnd(sep))
                .Where(p => !string.IsNullOrEmpty(p))
                .ToHashSet(pathComparer);

            var folderCache = allFolders
                .GroupBy(f => f.Path, pathComparer)
                .ToDictionary(g => g.Key, g => g.First(), pathComparer);

            var allowedExts = settings.FileExtensions
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(e => e.StartsWith('.') ? e : "." + e)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var nsfwTags = settings.AutoTagNsfw
                ? settings.NsfwTags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList()
                : new List<string>();

            var parser = new ComfyUIParser(_nodePropertyCache);

            var deduped = new Dictionary<string, int>(pathComparer);
            foreach (var (rootFolderId, filePath) in items)
            {
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    deduped[filePath] = rootFolderId;
                }
            }
            if (debugPerf) tInit = Stopwatch.GetTimestamp() - tInitStart;

            var toInsert = new List<ImageModel>();
            var toUpdate = new List<ImageModel>();
            var nodeBatch = new List<ComfyNode>();
            var restoredIds = new List<int>();
            var updatedPaths = new List<string>();
            int errors = 0;

            foreach (var (filePath, rootFolderId) in deduped)
            {
                if (token.IsCancellationRequested) break;
                long tStatStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
                if (!File.Exists(filePath)) continue;

                var ext = Path.GetExtension(filePath);
                if (string.IsNullOrEmpty(ext) || !allowedExts.Contains(ext)) continue;

                if (IsPathInsideExcluded(filePath, excludedPaths, sep, pathComparison)) continue;

                var fi = new FileInfo(filePath);
                if (!fi.Exists || fi.Length <= 0) continue;

                var existing = _dataStore.GetImageFileStateByPath(filePath);
                if (debugPerf) tStatAndState += Stopwatch.GetTimestamp() - tStatStart;

                if (existing != null &&
                    !existing.Unavailable &&
                    existing.FileSize == fi.Length &&
                    Math.Abs((fi.LastWriteTime - existing.ModifiedDate).TotalMilliseconds) < 50)
                {
                    continue;
                }

                try
                {
                    var fileTiming = debugPerf ? new MetadataReadTiming() : null;
                    long tMetaStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
                    if (!BuildImageAndNodes(rootFolderId, filePath, parser, settings, nsfwTags, out var image, out var nodes, out _, fileTiming) || image == null)
                    {
                        continue;
                    }
                    if (debugPerf && fileTiming != null)
                    {
                        tMetadata += Stopwatch.GetTimestamp() - tMetaStart;
                        tHash += fileTiming.FileReadAndHashTicks;
                        tMeta += fileTiming.ContainerReadTicks + fileTiming.TagParseTicks + fileTiming.TxtFallbackTicks;
                        tComfy += fileTiming.ComfyParseTicks;
                        tFfprobe += fileTiming.FfprobeTicks;
                        tStealth += fileTiming.StealthPngTicks;
                    }

                    if (image.HasError)
                    {
                        errors++;
                    }

                    if (existing != null)
                    {
                        toUpdate.Add(image);
                        updatedPaths.Add(filePath);
                        if (existing.Unavailable)
                        {
                            restoredIds.Add(existing.Id);
                        }
                    }
                    else
                    {
                        toInsert.Add(image);
                    }

                    if (nodes.Count > 0)
                    {
                        nodeBatch.AddRange(nodes);
                    }
                }
                catch (Exception ex)
                {
                    errors++;
                    _logger.LogWarning(ex, "Watcher ingest error for {FilePath}", filePath);
                }
            }

            int addedCount = 0;
            int updatedCount = 0;

            long tFlushStart = debugPerf ? Stopwatch.GetTimestamp() : 0;
            if (toInsert.Count > 0 || toUpdate.Count > 0)
            {
                using var conn = _dataStore.OpenConnection();
                var includeProperties = settings.StoreWorkflow
                    ? new[] { nameof(ImageModel.Workflow) }
                    : Array.Empty<string>();

                conn.BeginTransaction();
                try
                {
                    if (toUpdate.Count > 0)
                    {
                        updatedCount = _dataStore.UpdateImagesByPath(conn, toUpdate, includeProperties, folderCache, token, dbTiming);
                        if (settings.StoreWorkflow && nodeBatch.Count > 0)
                        {
                            var updatedSet = toUpdate.ToHashSet();
                            var updateNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && updatedSet.Contains(img)).ToList();
                            if (updateNodes.Count > 0)
                            {
                                _dataStore.UpdateNodes(conn, updateNodes, token, dbTiming);
                            }
                        }
                    }

                    if (toInsert.Count > 0)
                    {
                        addedCount = _dataStore.AddImages(conn, toInsert, includeProperties, folderCache, token, dbTiming);
                        if (settings.StoreWorkflow && nodeBatch.Count > 0)
                        {
                            var addedSet = toInsert.ToHashSet();
                            var addNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && addedSet.Contains(img)).ToList();
                            if (addNodes.Count > 0)
                            {
                                _dataStore.AddNodes(conn, addNodes, token, dbTiming);
                            }
                        }
                    }

                    long tCommit = dbTiming != null ? Stopwatch.GetTimestamp() : 0;
                    conn.Commit();
                    if (dbTiming != null) dbTiming.CommitTicks += Stopwatch.GetTimestamp() - tCommit;

                    foreach (var updatedPath in updatedPaths)
                    {
                        MediaUrl.Touch(updatedPath);
                    }
                }
                catch
                {
                    try { conn.Rollback(); } catch { }
                    throw;
                }
            }

            if (restoredIds.Count > 0)
            {
                _dataStore.SetUnavailable(restoredIds, false);
            }

            if (debugPerf && dbTiming != null)
            {
                tDbFlush = Stopwatch.GetTimestamp() - tFlushStart;
                long tTotal = Stopwatch.GetTimestamp() - tTotalStart;
                _logger.LogDebug(
                    "[ScanPerf] WatcherIngest ({CandidateCount} candidates => +{Added} ins, {Updated} upd, {Restored} restored, {Errors} err) in {TotalMs:F1}ms | " +
                    "lock={LockMs:F1}ms, init={InitMs:F1}ms, stat/dbCheck={StatMs:F1}ms, meta={MetaTotalMs:F1}ms [hash={HashMs:F1}, meta={MetaMs:F1}, comfy={ComfyMs:F1}, ffprobe={FfprobeMs:F1}, stealth={StealthMs:F1}], " +
                    "dbFlush={FlushMs:F1}ms [folder={FolderMs:F1}, imgSql={ImgSqlMs:F1}, nodeSql={NodeSqlMs:F1}, propSql={PropSqlMs:F1}]",
                    deduped.Count, addedCount, updatedCount, restoredIds.Count, errors,
                    ScanPerformanceTracker.Ms(tTotal),
                    ScanPerformanceTracker.Ms(tLockWait),
                    ScanPerformanceTracker.Ms(tInit),
                    ScanPerformanceTracker.Ms(tStatAndState),
                    ScanPerformanceTracker.Ms(tMetadata),
                    ScanPerformanceTracker.Ms(tHash),
                    ScanPerformanceTracker.Ms(tMeta),
                    ScanPerformanceTracker.Ms(tComfy),
                    ScanPerformanceTracker.Ms(tFfprobe),
                    ScanPerformanceTracker.Ms(tStealth),
                    ScanPerformanceTracker.Ms(tDbFlush),
                    dbTiming.EnsureFolderMs,
                    dbTiming.ImageInsertSqlMs + dbTiming.ImageUpdateSqlMs,
                    dbTiming.NodeDeleteMs + dbTiming.NodeInsertMs,
                    dbTiming.NodePropertyInsertMs);
            }

            return (addedCount, updatedCount, restoredIds.Count, errors);
        }
        finally
        {
            _ingestLock.Release();
        }
    }

    private bool BuildImageAndNodes(
        int rootFolderId,
        string filePath,
        ComfyUIParser parser,
        WebSettings settings,
        List<string> nsfwTags,
        out ImageModel? image,
        out List<ComfyNode> nodes,
        out long modelBuildTicks,
        MetadataReadTiming? fileTiming = null)
    {
        image = null;
        nodes = new List<ComfyNode>();
        modelBuildTicks = 0;

        var fp = Metadata.ReadFromFile(filePath, parser, fileTiming);
        if (fp == null)
        {
            return false;
        }

        long tModelStart = fileTiming != null ? Stopwatch.GetTimestamp() : 0;

        var fileInfo = new FileInfo(filePath);
        var isNsfw = nsfwTags.Count > 0 && !string.IsNullOrEmpty(fp.Prompt) &&
                     nsfwTags.Any(t => fp.Prompt.Contains(t, StringComparison.OrdinalIgnoreCase));

        image = new ImageModel
        {
            RootFolderId = rootFolderId,
            Path = fp.Path,
            FileName = Path.GetFileName(fp.Path),
            Prompt = fp.Prompt,
            NegativePrompt = fp.NegativePrompt,
            Steps = fp.Steps,
            Sampler = fp.Sampler,
            CFGScale = fp.CFGScale,
            Seed = fp.Seed,
            Width = fp.Width,
            Height = fp.Height,
            ModelHash = fp.ModelHash,
            Model = fp.Model,
            BatchSize = fp.BatchSize,
            BatchPos = fp.BatchPos,
            AestheticScore = fp.AestheticScore,
            HyperNetwork = fp.HyperNetwork,
            HyperNetworkStrength = fp.HyperNetworkStrength,
            ClipSkip = fp.ClipSkip,
            ENSD = fp.ENSD,
            FileSize = fp.FileSize > 0 ? fp.FileSize : (fileInfo.Exists ? fileInfo.Length : 0),
            NoMetadata = fp.NoMetadata,
            Workflow = settings.StoreWorkflow ? fp.Workflow : null,
            WorkflowId = fp.WorkflowId,
            HasError = fp.HasError,
            Hash = fp.Hash,
            NSFW = isNsfw,
            CreatedDate = fileInfo.Exists ? fileInfo.CreationTime : DateTime.Now,
            ModifiedDate = fileInfo.Exists ? fileInfo.LastWriteTime : DateTime.Now,
            Type = fp.Type
        };

        if (fp.Nodes is { Count: > 0 })
        {
            foreach (var node in fp.Nodes)
            {
                node.ImageRef = image;
                nodes.Add(node);
            }
        }

        if (fileTiming != null)
        {
            modelBuildTicks = Stopwatch.GetTimestamp() - tModelStart;
        }

        if (fp.HasError)
        {
            _logger.LogWarning("Metadata read warning/error for {Path}: {Error}", filePath, fp.ErrorMessage);
        }

        return true;
    }

    private static bool IsPathInsideExcluded(string filePath, HashSet<string> excludedPaths, char sep, StringComparison comparison)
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

    private static int ResolveRootFolderId(Folder folder, List<Folder> allFolders)
    {
        var current = folder;
        var map = allFolders.ToDictionary(f => f.Id);
        while (!current.IsRoot && current.ParentId > 0 && map.TryGetValue(current.ParentId, out var parent))
        {
            current = parent;
        }
        return current.Id;
    }

    private void UpdateStatus(ScanStatus status, ScanPerformanceTracker? perf = null)
    {
        long tStart = perf != null ? Stopwatch.GetTimestamp() : 0;
        Status = status;
        OnStatusChanged?.Invoke();
        if (perf != null)
        {
            perf.RecordStatusUpdate(Stopwatch.GetTimestamp() - tStart);
        }
    }
}
