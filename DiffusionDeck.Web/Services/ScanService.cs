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
        int addedTotal = 0;
        int processedTotal = 0;
        int errorTotal = 0;
        int videoTotal = 0;

        try
        {
            await _ingestLock.WaitAsync(token);
            try
            {
                var settings = _settingsService.Current;
                var allFolders = _dataStore.GetFoldersSnapshot();
                var rootFolders = targetFolderId.HasValue
                    ? allFolders.Where(f => f.Id == targetFolderId.Value).ToList()
                    : allFolders.Where(f => f.IsRoot && !f.Archived && !f.Excluded).ToList();

                var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                var excludedPaths = allFolders
                    .Where(f => f.Excluded || f.Archived)
                    .Select(f => f.Path)
                    .ToHashSet(pathComparer);

                var dbExistingPaths = _dataStore.GetImagePaths()
                    .Select(p => p.Path)
                    .ToHashSet(pathComparer);

                var ignorePaths = rebuild ? new HashSet<string>(pathComparer) : dbExistingPaths;

                _logger.LogInformation("Scan started (rebuild={Rebuild}, extensions='{Extensions}', folders={FolderCount}, existingInDb={Existing})",
                    rebuild, settings.FileExtensions, rootFolders.Count, dbExistingPaths.Count);

                var workItems = new List<(int RootFolderId, string FilePath)>();
                foreach (var root in rootFolders)
                {
                    if (token.IsCancellationRequested) break;
                    if (!Directory.Exists(root.Path))
                    {
                        _logger.LogWarning("Root folder missing on disk, skipping: {Path}", root.Path);
                        continue;
                    }

                    UpdateStatus(new ScanStatus(true, 0, 0, 0, 0, $"Discovering files in {root.Path}..."));
                    var files = MetadataScanner.GetFiles(
                        root.Path,
                        settings.FileExtensions,
                        ignorePaths,
                        root.Recursive,
                        excludedPaths,
                        token).ToList();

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
                _logger.LogInformation("Total files queued for scan: {Count}", total);
                if (total == 0)
                {
                    UpdateStatus(new ScanStatus(false, 0, 0, 0, 0, "No new media found."));
                    return;
                }

                UpdateStatus(new ScanStatus(true, 0, total, 0, 0, $"Scanning 0 / {total}..."));

                var parser = new ComfyUIParser(_nodePropertyCache);
                var folderCache = allFolders
                    .GroupBy(f => f.Path, pathComparer)
                    .ToDictionary(g => g.Key, g => g.First(), pathComparer);
                var nsfwTags = settings.AutoTagNsfw
                    ? settings.NsfwTags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList()
                    : new List<string>();

                const int batchSize = 50;
                var imageBatch = new List<ImageModel>(batchSize);
                var nodeBatch = new List<ComfyNode>(batchSize * 4);

                using var conn = _dataStore.OpenConnection();

                foreach (var (rootFolderId, filePath) in workItems)
                {
                    if (token.IsCancellationRequested) break;

                    try
                    {
                        if (BuildImageAndNodes(rootFolderId, filePath, parser, settings, nsfwTags, out var image, out var nodes) && image != null)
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
                    }
                    catch (Exception ex)
                    {
                        errorTotal++;
                        _logger.LogWarning(ex, "Scan error for {FilePath}", filePath);
                    }

                    processedTotal++;

                    if (imageBatch.Count >= batchSize)
                    {
                        addedTotal += FlushBatch(conn, imageBatch, nodeBatch, folderCache, dbExistingPaths, token);
                        UpdateStatus(new ScanStatus(true, processedTotal, total, addedTotal, errorTotal,
                            $"Scanning {processedTotal} / {total} (Saved: {addedTotal})"));
                    }
                    else if (processedTotal % 10 == 0)
                    {
                        UpdateStatus(new ScanStatus(true, processedTotal, total, addedTotal, errorTotal,
                            $"Scanning {processedTotal} / {total} (Saved: {addedTotal})"));
                    }
                }

                if (imageBatch.Count > 0)
                {
                    addedTotal += FlushBatch(conn, imageBatch, nodeBatch, folderCache, dbExistingPaths, token);
                }

                sw.Stop();
                var finalMsg = token.IsCancellationRequested
                    ? $"Scan cancelled ({processedTotal} / {total}, Saved: {addedTotal})"
                    : $"Scan complete: {addedTotal} items saved (videos: {videoTotal}, errors: {errorTotal}) in {sw.Elapsed.TotalSeconds:F1}s";
                _logger.LogInformation("{Message}", finalMsg);
                UpdateStatus(new ScanStatus(false, processedTotal, total, addedTotal, errorTotal, finalMsg));
            }
            finally
            {
                _ingestLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
            var cancelMsg = $"Scan cancelled ({processedTotal} / {Status.Total}, Saved: {addedTotal})";
            _logger.LogInformation("{Message}", cancelMsg);
            UpdateStatus(new ScanStatus(false, processedTotal, Status.Total, addedTotal, errorTotal, cancelMsg));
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

    private int FlushBatch(
        SQLite.SQLiteConnection conn,
        List<ImageModel> imageBatch,
        List<ComfyNode> nodeBatch,
        Dictionary<string, Folder> folderCache,
        HashSet<string> dbExistingPaths,
        CancellationToken token)
    {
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

        int count = 0;

        if (toUpdate.Count > 0)
        {
            count += _dataStore.UpdateImagesByPath(conn, toUpdate, includeProperties, folderCache, token);
            if (storeWorkflow && nodeBatch.Count > 0)
            {
                var updatedSet = toUpdate.ToHashSet();
                var updateNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && updatedSet.Contains(img)).ToList();
                if (updateNodes.Count > 0)
                {
                    _dataStore.UpdateNodes(conn, updateNodes, token);
                }
            }
        }

        if (toAdd.Count > 0)
        {
            count += _dataStore.AddImages(conn, toAdd, includeProperties, folderCache, token);
            foreach (var img in toAdd)
            {
                if (img.Id > 0)
                {
                    dbExistingPaths.Add(img.Path);
                }
            }
            if (storeWorkflow && nodeBatch.Count > 0)
            {
                var addedSet = toAdd.ToHashSet();
                var addNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && addedSet.Contains(img)).ToList();
                if (addNodes.Count > 0)
                {
                    _dataStore.AddNodes(conn, addNodes, token);
                }
            }
        }

        imageBatch.Clear();
        nodeBatch.Clear();
        return count;
    }

    public async Task<(int Added, int Updated, int Restored, int Errors)> IngestSpecificFilesAsync(
        IReadOnlyCollection<(int RootFolderId, string FilePath)> items,
        CancellationToken token)
    {
        if (items.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        await _ingestLock.WaitAsync(token);
        try
        {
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

            var toInsert = new List<ImageModel>();
            var toUpdate = new List<ImageModel>();
            var nodeBatch = new List<ComfyNode>();
            var restoredIds = new List<int>();
            var updatedPaths = new List<string>();
            int errors = 0;

            foreach (var (filePath, rootFolderId) in deduped)
            {
                if (token.IsCancellationRequested) break;
                if (!File.Exists(filePath)) continue;

                var ext = Path.GetExtension(filePath);
                if (string.IsNullOrEmpty(ext) || !allowedExts.Contains(ext)) continue;

                if (IsPathInsideExcluded(filePath, excludedPaths, sep, pathComparison)) continue;

                var fi = new FileInfo(filePath);
                if (!fi.Exists || fi.Length <= 0) continue;

                var existing = _dataStore.GetImageFileStateByPath(filePath);
                if (existing != null &&
                    !existing.Unavailable &&
                    existing.FileSize == fi.Length &&
                    Math.Abs((fi.LastWriteTime - existing.ModifiedDate).TotalMilliseconds) < 50)
                {
                    continue;
                }

                try
                {
                    if (!BuildImageAndNodes(rootFolderId, filePath, parser, settings, nsfwTags, out var image, out var nodes) || image == null)
                    {
                        continue;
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

            if (toInsert.Count > 0 || toUpdate.Count > 0)
            {
                using var conn = _dataStore.OpenConnection();
                var includeProperties = settings.StoreWorkflow
                    ? new[] { nameof(ImageModel.Workflow) }
                    : Array.Empty<string>();

                if (toUpdate.Count > 0)
                {
                    updatedCount = _dataStore.UpdateImagesByPath(conn, toUpdate, includeProperties, folderCache, token);
                    if (settings.StoreWorkflow && nodeBatch.Count > 0)
                    {
                        var updatedSet = toUpdate.ToHashSet();
                        var updateNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && updatedSet.Contains(img)).ToList();
                        if (updateNodes.Count > 0)
                        {
                            _dataStore.UpdateNodes(conn, updateNodes, token);
                        }
                    }
                    foreach (var updatedPath in updatedPaths)
                    {
                        MediaUrl.Touch(updatedPath);
                    }
                }

                if (toInsert.Count > 0)
                {
                    addedCount = _dataStore.AddImages(conn, toInsert, includeProperties, folderCache, token);
                    if (settings.StoreWorkflow && nodeBatch.Count > 0)
                    {
                        var addedSet = toInsert.ToHashSet();
                        var addNodes = nodeBatch.Where(n => n.ImageRef is ImageModel img && img.Id > 0 && addedSet.Contains(img)).ToList();
                        if (addNodes.Count > 0)
                        {
                            _dataStore.AddNodes(conn, addNodes, token);
                        }
                    }
                }
            }

            if (restoredIds.Count > 0)
            {
                _dataStore.SetUnavailable(restoredIds, false);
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
        out List<ComfyNode> nodes)
    {
        image = null;
        nodes = new List<ComfyNode>();

        var fp = Metadata.ReadFromFile(filePath, parser);
        if (fp == null)
        {
            return false;
        }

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

    private void UpdateStatus(ScanStatus status)
    {
        Status = status;
        OnStatusChanged?.Invoke();
    }
}
