using System.Diagnostics;
using DiffusionDeck.Common.Query;
using DiffusionDeck.Database;

namespace DiffusionDeck.Web.Services;

public sealed class ThumbnailPrefetchService : IDisposable
{
    private const int DebounceDelayMs = 300;
    private const int MaxPrefetchParallelism = 3;
    private const int ForegroundYieldPollMs = 100;

    private readonly DataStore _dataStore;
    private readonly ThumbnailService _thumbnailService;
    private readonly ILogger<ThumbnailPrefetchService> _logger;
    private readonly Lock _lock = new();

    private CancellationTokenSource? _currentCts;
    private bool _disposed;

    internal Task? CurrentTask { get; private set; }

    public ThumbnailPrefetchService(
        DataStore dataStore,
        ThumbnailService thumbnailService,
        ILogger<ThumbnailPrefetchService> logger)
    {
        _dataStore = dataStore;
        _thumbnailService = thumbnailService;
        _logger = logger;
    }

    public void ScheduleNextPage(
        QueryOptions options,
        Sorting sorting,
        int currentPage,
        int totalPages,
        int pageSize,
        int debounceMs = DebounceDelayMs)
    {
        CancellationTokenSource? prev;
        CancellationTokenSource? next = null;
        CancellationToken token = default;

        lock (_lock)
        {
            prev = _currentCts;
            _currentCts = null;

            if (!_disposed
                && currentPage >= 1
                && currentPage < totalPages
                && pageSize > 0
                && !string.Equals(sorting.SortBy, "RANDOM()", StringComparison.OrdinalIgnoreCase))
            {
                next = new CancellationTokenSource();
                _currentCts = next;
                token = next.Token;
            }
        }

        CancelAndDispose(prev);

        if (next == null)
        {
            return;
        }

        var targetPage = currentPage + 1;
        var task = Task.Run(() => RunPrefetchAsync(options, sorting, targetPage, pageSize, debounceMs, token), CancellationToken.None);
        lock (_lock)
        {
            if (ReferenceEquals(_currentCts, next))
            {
                CurrentTask = task;
            }
        }
    }

    public void Cancel()
    {
        CancellationTokenSource? prev;
        lock (_lock)
        {
            prev = _currentCts;
            _currentCts = null;
        }
        CancelAndDispose(prev);
    }

    private async Task RunPrefetchAsync(
        QueryOptions options,
        Sorting sorting,
        int targetPage,
        int pageSize,
        int debounceMs,
        CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        int generated = 0;
        int cachedSkip = 0;
        int failed = 0;
        int candidatesCount = 0;

        try
        {
            if (debounceMs > 0)
            {
                await Task.Delay(debounceMs, token);
            }

            while (_thumbnailService.IsForegroundBusy())
            {
                await Task.Delay(ForegroundYieldPollMs, token);
            }

            var items = _dataStore.SearchThumbnailInfosEx(
                options,
                sorting,
                new Paging
                {
                    PageSize = pageSize,
                    Offset = (targetPage - 1) * pageSize
                });

            var toGenerate = new List<DataStore.ImageThumbnailInfo>(items.Count);
            foreach (var item in items)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                if (string.IsNullOrEmpty(item.Path) || item.Unavailable)
                {
                    continue;
                }

                if (_thumbnailService.IsCached(item.Path, item.ModifiedDate.Ticks, item.FileSize))
                {
                    cachedSkip++;
                    continue;
                }

                toGenerate.Add(item);
            }

            candidatesCount = toGenerate.Count;
            if (candidatesCount == 0)
            {
                _logger.LogDebug("[ThumbPrefetch] Page {Page}: all {Total} items already cached", targetPage, cachedSkip);
                return;
            }

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxPrefetchParallelism,
                CancellationToken = token
            };

            await Parallel.ForEachAsync(toGenerate, parallelOptions, async (item, ct) =>
            {
                while (_thumbnailService.IsForegroundBusy())
                {
                    await Task.Delay(ForegroundYieldPollMs, ct);
                }

                var result = await _thumbnailService.GetOrCreateThumbnailFromMetadataAsync(
                    item.Path,
                    item.Type,
                    item.ModifiedDate.Ticks,
                    item.FileSize,
                    ThumbnailService.DefaultCacheSize,
                    ct);

                if (result.Status == ThumbnailLookupStatus.Found)
                {
                    Interlocked.Increment(ref generated);
                }
                else
                {
                    Interlocked.Increment(ref failed);
                }
            });

            sw.Stop();
            _logger.LogDebug(
                "[ThumbPrefetch] Completed page {Page}: generated={Generated}, cachedSkip={Skipped}, failed={Failed} in {ElapsedMs:F1}ms",
                targetPage, generated, cachedSkip, failed, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _logger.LogDebug(
                "[ThumbPrefetch] Cancelled page {Page} after generating {Generated}/{Candidates}",
                targetPage, generated, candidatesCount);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[ThumbPrefetch] Failed while prefetching page {Page}", targetPage);
        }
    }

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts == null) return;
        try { cts.Cancel(); } catch { }
        try { cts.Dispose(); } catch { }
    }

    public void Dispose()
    {
        CancellationTokenSource? prev;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            prev = _currentCts;
            _currentCts = null;
        }
        CancelAndDispose(prev);
    }
}
