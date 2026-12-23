using System.Diagnostics;
using System.Globalization;

namespace DiffusionDeck.Web.Services;

public sealed class ThumbnailPerformanceTracker : IDisposable
{
    private const double SlowRequestThresholdMs = 250.0;
    private const int MaxSlowLogsPerBurst = 20;
    private const int ProgressLogInterval = 50;
    private static readonly TimeSpan BurstIdleFlushDelay = TimeSpan.FromMilliseconds(1500);

    private readonly ILogger<ThumbnailPerformanceTracker> _logger;
    private readonly Lock _lock = new();
    private readonly Timer _idleTimer;

    private int _activeRequests;
    private bool _disposed;

    private sealed class BurstState
    {
        public long StartTimestamp;
        public long LastEndTimestamp;
        public int TotalRequests;
        public int Hits;
        public int Generated;
        public int VideoCount;
        public int ScaledDecodeCount;
        public int SourceMissing;
        public int Failed;
        public int Cancelled;
        public int MaxInFlight;
        public int SlowLogsEmitted;
        public string Protocol = "-";

        public long TotalReqTicks;
        public long MaxReqTicks;
        public long DbTicks;
        public long MaxDbTicks;
        public long CacheCheckTicks;
        public long MaxCacheCheckTicks;

        public long GenWaitTicks;
        public long MaxGenWaitTicks;
        public long GenStatTicks;
        public long MaxGenStatTicks;
        public long GenReadTicks;
        public long MaxGenReadTicks;
        public long GenDecodeTicks;
        public long MaxGenDecodeTicks;
        public long GenEncodeTicks;
        public long MaxGenEncodeTicks;
        public long GenVideoTicks;
        public long MaxGenVideoTicks;
        public long GenMoveTicks;
        public long MaxGenMoveTicks;
        public long TotalSourceBytes;
    }

    private BurstState _burst = new();

    public ThumbnailPerformanceTracker(ILogger<ThumbnailPerformanceTracker> logger)
    {
        _logger = logger;
        _idleTimer = new Timer(OnIdleFlush, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool IsEnabled => _logger.IsEnabled(LogLevel.Debug);

    public int BeginRequest()
    {
        return Interlocked.Increment(ref _activeRequests);
    }

    public void CompleteRequest(
        int imageId,
        string? path,
        string protocol,
        ThumbnailLookupStatus? status,
        bool cancelled,
        long totalTicks,
        long dbTicks,
        long fileSendDelayHintOrZero,
        ThumbnailTiming? timing,
        int inFlightAtStart)
    {
        _ = fileSendDelayHintOrZero;
        Interlocked.Decrement(ref _activeRequests);

        string? slowLog = null;
        string? progressLog = null;
        long now = Stopwatch.GetTimestamp();

        lock (_lock)
        {
            if (_disposed) return;

            var b = _burst;
            if (b.TotalRequests == 0)
            {
                b.StartTimestamp = now - totalTicks;
            }
            b.LastEndTimestamp = now;
            b.TotalRequests++;
            if (inFlightAtStart > b.MaxInFlight) b.MaxInFlight = inFlightAtStart;
            if (!string.IsNullOrEmpty(protocol)) b.Protocol = protocol;

            b.TotalReqTicks += totalTicks;
            if (totalTicks > b.MaxReqTicks) b.MaxReqTicks = totalTicks;

            b.DbTicks += dbTicks;
            if (dbTicks > b.MaxDbTicks) b.MaxDbTicks = dbTicks;

            long chkTicks = timing?.CacheCheckTicks ?? 0;
            b.CacheCheckTicks += chkTicks;
            if (chkTicks > b.MaxCacheCheckTicks) b.MaxCacheCheckTicks = chkTicks;

            string kind;
            if (cancelled)
            {
                b.Cancelled++;
                kind = "cancel";
            }
            else if (status == ThumbnailLookupStatus.Found && timing?.CacheHit == true)
            {
                b.Hits++;
                kind = "hit";
            }
            else if (status == ThumbnailLookupStatus.Found)
            {
                b.Generated++;
                if (timing?.IsVideo == true)
                {
                    b.VideoCount++;
                    kind = "vid";
                }
                else
                {
                    kind = "img";
                }
                if (timing?.UsedScaledDecode == true)
                {
                    b.ScaledDecodeCount++;
                }

                if (timing != null)
                {
                    b.TotalSourceBytes += timing.SourceBytes;
                    b.GenWaitTicks += timing.ThrottleWaitTicks;
                    if (timing.ThrottleWaitTicks > b.MaxGenWaitTicks) b.MaxGenWaitTicks = timing.ThrottleWaitTicks;

                    b.GenStatTicks += timing.SourceStatTicks;
                    if (timing.SourceStatTicks > b.MaxGenStatTicks) b.MaxGenStatTicks = timing.SourceStatTicks;

                    b.GenReadTicks += timing.SourceReadTicks;
                    if (timing.SourceReadTicks > b.MaxGenReadTicks) b.MaxGenReadTicks = timing.SourceReadTicks;

                    b.GenDecodeTicks += timing.DecodeTicks;
                    if (timing.DecodeTicks > b.MaxGenDecodeTicks) b.MaxGenDecodeTicks = timing.DecodeTicks;

                    b.GenEncodeTicks += timing.ResizeEncodeTicks;
                    if (timing.ResizeEncodeTicks > b.MaxGenEncodeTicks) b.MaxGenEncodeTicks = timing.ResizeEncodeTicks;

                    b.GenVideoTicks += timing.VideoFfmpegTicks;
                    if (timing.VideoFfmpegTicks > b.MaxGenVideoTicks) b.MaxGenVideoTicks = timing.VideoFfmpegTicks;

                    b.GenMoveTicks += timing.CacheMoveTicks;
                    if (timing.CacheMoveTicks > b.MaxGenMoveTicks) b.MaxGenMoveTicks = timing.CacheMoveTicks;
                }
            }
            else if (status == ThumbnailLookupStatus.SourceMissing)
            {
                b.SourceMissing++;
                kind = "missing";
            }
            else
            {
                b.Failed++;
                kind = "fail";
            }

            double totalMs = Ms(totalTicks);
            if (totalMs >= SlowRequestThresholdMs && b.SlowLogsEmitted < MaxSlowLogsPerBurst)
            {
                b.SlowLogsEmitted++;
                var fileName = string.IsNullOrEmpty(path) ? "-" : Path.GetFileName(path);
                slowLog = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[ThumbPerf] Slow id={imageId} kind={kind} total={totalMs:F1}ms (db={Ms(dbTicks):F1}, cacheChk={Ms(chkTicks):F1}, wait={Ms(timing?.ThrottleWaitTicks ?? 0):F1}, stat={Ms(timing?.SourceStatTicks ?? 0):F1}, read={Ms(timing?.SourceReadTicks ?? 0):F1} [{(timing?.SourceBytes ?? 0) / 1024.0:F0}KB], decode={Ms(timing?.DecodeTicks ?? 0):F1}[scaled={timing?.UsedScaledDecode == true}], encode={Ms(timing?.ResizeEncodeTicks ?? 0):F1}, ffmpeg={Ms(timing?.VideoFfmpegTicks ?? 0):F1}, move={Ms(timing?.CacheMoveTicks ?? 0):F1}) inFlight={inFlightAtStart} proto={protocol} path={fileName}");
            }

            if (b.TotalRequests % ProgressLogInterval == 0)
            {
                progressLog = FormatSummary("Progress", b);
            }

            _idleTimer.Change(BurstIdleFlushDelay, Timeout.InfiniteTimeSpan);
        }

        if (slowLog != null)
        {
            _logger.LogDebug("{SlowThumb}", slowLog);
        }

        if (progressLog != null)
        {
            _logger.LogDebug("{ThumbProgress}", progressLog);
        }
    }

    internal string? FlushBurst()
    {
        BurstState snapshot;
        lock (_lock)
        {
            if (_disposed || _burst.TotalRequests == 0)
            {
                return null;
            }
            snapshot = _burst;
            _burst = new BurstState();
        }

        return FormatSummary("BurstSummary", snapshot);
    }

    private void OnIdleFlush(object? state)
    {
        var summary = FlushBurst();
        if (summary != null)
        {
            _logger.LogDebug("{ThumbBurst}", summary);
        }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static string FormatSummary(string label, BurstState b)
    {
        double wallMs = Math.Max(0.1, Ms(Math.Max(1, b.LastEndTimestamp - b.StartTimestamp)));
        double rate = b.TotalRequests * 1000.0 / wallMs;
        double avgReq = b.TotalRequests > 0 ? Ms(b.TotalReqTicks) / b.TotalRequests : 0;
        double avgDb = b.TotalRequests > 0 ? Ms(b.DbTicks) / b.TotalRequests : 0;
        double avgChk = b.TotalRequests > 0 ? Ms(b.CacheCheckTicks) / b.TotalRequests : 0;

        int gen = b.Generated;
        double avgWait = gen > 0 ? Ms(b.GenWaitTicks) / gen : 0;
        double avgStat = gen > 0 ? Ms(b.GenStatTicks) / gen : 0;
        double avgRead = gen > 0 ? Ms(b.GenReadTicks) / gen : 0;
        double avgDec = gen > 0 ? Ms(b.GenDecodeTicks) / gen : 0;
        double avgEnc = gen > 0 ? Ms(b.GenEncodeTicks) / gen : 0;
        double avgVid = b.VideoCount > 0 ? Ms(b.GenVideoTicks) / b.VideoCount : 0;
        double avgMov = gen > 0 ? Ms(b.GenMoveTicks) / gen : 0;
        double totalMb = b.TotalSourceBytes / (1024.0 * 1024.0);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"[ThumbPerf] {label}: reqs={b.TotalRequests} (hit={b.Hits}, gen={b.Generated}[vid={b.VideoCount}, scaled={b.ScaledDecodeCount}], missing={b.SourceMissing}, fail={b.Failed}, cancel={b.Cancelled}) | wall={wallMs:F1}ms ({rate:F1}/s) maxInFlight={b.MaxInFlight} proto={b.Protocol} | avg/max req={avgReq:F1}/{Ms(b.MaxReqTicks):F1}ms | db={avgDb:F1}/{Ms(b.MaxDbTicks):F1}ms, cacheChk={avgChk:F1}/{Ms(b.MaxCacheCheckTicks):F1}ms | gen-only avg/max: wait={avgWait:F1}/{Ms(b.MaxGenWaitTicks):F1}ms, stat={avgStat:F1}/{Ms(b.MaxGenStatTicks):F1}ms, read={avgRead:F1}/{Ms(b.MaxGenReadTicks):F1}ms ({totalMb:F1}MB), decode={avgDec:F1}/{Ms(b.MaxGenDecodeTicks):F1}ms, encode={avgEnc:F1}/{Ms(b.MaxGenEncodeTicks):F1}ms, ffmpeg={avgVid:F1}/{Ms(b.MaxGenVideoTicks):F1}ms, move={avgMov:F1}/{Ms(b.MaxGenMoveTicks):F1}ms");
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _idleTimer.Dispose();
    }
}
