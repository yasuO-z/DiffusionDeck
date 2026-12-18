using System.Diagnostics;
using DiffusionDeck.Database;

namespace DiffusionDeck.Web.Services;

public enum UnavailableScanAction
{
    MarkUnavailable,
    MarkForDeletion,
    RemoveFromDatabase
}

public record UnavailableScanResult(
    int CheckedCount,
    int MissingCount,
    int RestoredCount,
    int OfflineRootCount,
    UnavailableScanAction Action,
    long ElapsedMs);

public class UnavailableFilesService
{
    private readonly DataStore _dataStore;
    private readonly ILogger<UnavailableFilesService> _logger;

    public UnavailableFilesService(DataStore dataStore, ILogger<UnavailableFilesService> logger)
    {
        _dataStore = dataStore;
        _logger = logger;
    }

    public int GetUnavailableCount()
    {
        return _dataStore.CountUnavailable();
    }

    public Task<UnavailableScanResult> ScanAsync(
        IEnumerable<int> rootFolderIds,
        bool includeOfflineRoots,
        UnavailableScanAction action,
        CancellationToken cancellationToken = default)
    {
        var targetIdSet = rootFolderIds.ToHashSet();
        return Task.Run(() => ScanInternal(targetIdSet, includeOfflineRoots, action, cancellationToken), cancellationToken);
    }

    public Task<int> RestoreAvailableAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var currentlyUnavailable = _dataStore.GetUnavailable(true).ToList();
            var restored = new List<int>();
            foreach (var item in currentlyUnavailable)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (!string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path))
                {
                    restored.Add(item.Id);
                }
            }

            if (restored.Count > 0)
            {
                _dataStore.SetUnavailable(restored, false);
                _logger.LogInformation("Restored {Count} previously unavailable media item(s) found back on disk", restored.Count);
            }
            _dataStore.SyncSubfolderAvailability();
            return restored.Count;
        }, cancellationToken);
    }

    public int PurgeAllUnavailableFromDatabase()
    {
        var ids = _dataStore.GetUnavailable(true).Select(i => i.Id).Distinct().ToList();
        if (ids.Count > 0)
        {
            _dataStore.RemoveImages(ids);
            _logger.LogInformation("Purged {Count} unavailable media record(s) from database", ids.Count);
        }

        var prunedFolders = _dataStore.PruneMissingEmptySubfolders();
        if (prunedFolders > 0)
        {
            _logger.LogInformation("Pruned {Count} empty missing subfolder(s) from database", prunedFolders);
        }
        return ids.Count;
    }

    private UnavailableScanResult ScanInternal(
        HashSet<int> rootFolderIds,
        bool includeOfflineRoots,
        UnavailableScanAction action,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var sep = Path.DirectorySeparatorChar;

        var allFolders = _dataStore.GetFolders().ToList();
        var excludedPaths = allFolders
            .Where(f => f.Excluded || f.Archived)
            .Select(f => NormalizePath(f.Path))
            .ToHashSet(comparer);

        var roots = allFolders
            .Where(f => f.IsRoot && (rootFolderIds.Count == 0 || rootFolderIds.Contains(f.Id)))
            .ToList();

        var missingIds = new List<int>();
        var restoredIds = new List<int>();
        int checkedCount = 0;
        int offlineRoots = 0;

        foreach (var root in roots)
        {
            if (ct.IsCancellationRequested) break;

            var normRoot = NormalizePath(root.Path);
            var rootPrefix = normRoot.EndsWith(sep) ? normRoot : normRoot + sep;
            var rootExists = Directory.Exists(root.Path);

            if (!rootExists)
            {
                offlineRoots++;
                if (!includeOfflineRoots)
                {
                    _logger.LogInformation("Skipping offline root folder during unavailable scan: {Path}", root.Path);
                    continue;
                }
            }

            var folderImages = _dataStore.GetAllPathImages(root.Path).ToList();
            foreach (var img in folderImages)
            {
                if (ct.IsCancellationRequested) break;
                if (string.IsNullOrWhiteSpace(img.Path)) continue;

                // Enforce directory boundary so /img doesn't accidentally match /img2
                if (!img.Path.StartsWith(rootPrefix, comparison) && !NormalizePath(img.Path).Equals(normRoot, comparison))
                {
                    continue;
                }

                // Skip images located inside excluded or archived directories
                var dir = NormalizePath(Path.GetDirectoryName(img.Path) ?? string.Empty);
                if (IsExcluded(dir, excludedPaths, comparison, sep))
                {
                    continue;
                }

                checkedCount++;

                if (rootExists && File.Exists(img.Path))
                {
                    if (img.Unavailable)
                    {
                        restoredIds.Add(img.Id);
                    }
                }
                else
                {
                    missingIds.Add(img.Id);
                }
            }
        }

        if (restoredIds.Count > 0)
        {
            _dataStore.SetUnavailable(restoredIds, false);
        }

        if (missingIds.Count > 0)
        {
            switch (action)
            {
                case UnavailableScanAction.MarkUnavailable:
                    _dataStore.SetUnavailable(missingIds, true);
                    break;
                case UnavailableScanAction.MarkForDeletion:
                    _dataStore.SetUnavailable(missingIds, true);
                    _dataStore.SetDeleted(missingIds, true);
                    break;
                case UnavailableScanAction.RemoveFromDatabase:
                    _dataStore.RemoveImages(missingIds);
                    break;
            }
        }

        var onlineRootIds = roots.Where(r => Directory.Exists(r.Path)).Select(r => r.Id).ToList();
        if (onlineRootIds.Count > 0)
        {
            _dataStore.SyncSubfolderAvailability(onlineRootIds);
        }

        sw.Stop();
        _logger.LogInformation(
            "Unavailable scan finished (action={Action}, checked={Checked}, missing={Missing}, restored={Restored}, offlineRoots={OfflineRoots}) in {ElapsedMs}ms",
            action, checkedCount, missingIds.Count, restoredIds.Count, offlineRoots, sw.ElapsedMilliseconds);

        return new UnavailableScanResult(checkedCount, missingIds.Count, restoredIds.Count, offlineRoots, action, sw.ElapsedMilliseconds);
    }

    private static bool IsExcluded(string dir, HashSet<string> excludedPaths, StringComparison comparison, char sep)
    {
        if (excludedPaths.Count == 0) return false;
        foreach (var ex in excludedPaths)
        {
            if (dir.Equals(ex, comparison) || dir.StartsWith(ex + sep, comparison))
            {
                return true;
            }
        }
        return false;
    }

    private static string NormalizePath(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        var trimmed = path.TrimEnd(sep, Path.AltDirectorySeparatorChar);
        return string.IsNullOrEmpty(trimmed) ? sep.ToString() : trimmed;
    }
}
