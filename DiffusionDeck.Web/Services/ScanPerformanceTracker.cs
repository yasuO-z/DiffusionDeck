using System.Diagnostics;
using System.Globalization;
using System.Text;
using DiffusionDeck.Database;
using DiffusionDeck.IO;

namespace DiffusionDeck.Web.Services;

internal sealed class ScanPerformanceTracker
{
    private const int MaxSlowFiles = 10;
    private const double SlowFileThresholdMs = 250.0;
    private const int MaxSlowFileLiveLogs = 50;

    private sealed record FolderDiscoveryStat(
        string Path,
        bool Recursive,
        int ExtensionCount,
        int FileCount,
        long ElapsedTicks);

    private sealed class ExtensionStats
    {
        public int Count;
        public long TotalBytes;
        public long TotalTicks;
        public long MaxTicks;
        public long FileReadAndHashTicks;
        public long ContainerReadTicks;
        public long TagParseTicks;
        public long ComfyParseTicks;
        public long FfprobeTicks;
        public long TxtFallbackTicks;
        public long StealthPngTicks;
        public long ImageSizeTicks;
        public long ModelBuildTicks;
        public long RetryWaitTicks;
        public int FfprobeCount;
        public int StealthPngCount;
        public int ImageSizeCount;
    }

    private sealed record SlowFileEntry(
        string FilePath,
        long FileSizeBytes,
        string DetectedFormat,
        long TotalTicks,
        long FileReadAndHashTicks,
        long ContainerReadTicks,
        long TagParseTicks,
        long ComfyParseTicks,
        long FfprobeTicks,
        long TxtFallbackTicks,
        long StealthPngTicks,
        long ImageSizeTicks,
        long ModelBuildTicks,
        long RetryWaitTicks);

    private readonly List<FolderDiscoveryStat> _folderDiscoveries = [];
    private readonly Dictionary<string, ExtensionStats> _byExtension = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SlowFileEntry> _slowestFiles = new(MaxSlowFiles + 1);
    private int _slowFileLiveLogCount;

    // Phase totals
    public long LockWaitTicks { get; set; }
    public long LoadFoldersTicks { get; set; }
    public long LoadExistingPathsTicks { get; set; }
    public long DiscoverTotalTicks { get; set; }
    public long LoopSetupTicks { get; set; }
    public long DbOpenTicks { get; set; }
    public long PipelineWallTicks { get; set; }
    public int WorkerCount { get; set; } = 1;
    public long StatusUpdateTicks { get; set; }
    public int StatusUpdateCount { get; set; }

    // File read totals
    public long MetadataTotalTicks { get; private set; }
    public long FileReadAndHashTicks { get; private set; }
    public long MagicDetectTicks { get; private set; }
    public long ContainerReadTicks { get; private set; }
    public long TagParseTicks { get; private set; }
    public long ComfyParseTicks { get; private set; }
    public long FfprobeTicks { get; private set; }
    public long TxtFallbackTicks { get; private set; }
    public long StealthPngTicks { get; private set; }
    public long ImageSizeTicks { get; private set; }
    public long FinalizeTicks { get; private set; }
    public long RetryWaitTicks { get; private set; }
    public long ModelBuildTicks { get; private set; }
    public long TotalBytesRead { get; private set; }
    public int FfprobeCount { get; private set; }
    public int StealthPngCount { get; private set; }
    public int ImageSizeCount { get; private set; }
    public int RetryCount { get; private set; }
    public int FilesMeasured { get; private set; }

    // Current batch read accumulators (reset after each batch log)
    private int _batchFileCount;
    private long _batchReadTotalTicks;
    private long _batchHashTicks;
    private long _batchMetaTicks;
    private long _batchComfyTicks;
    private long _batchFfprobeTicks;
    private long _batchStealthTicks;
    private long _batchImgSizeTicks;

    // DB flush totals
    public long DbFlushTotalTicks { get; private set; }
    public long MaxBatchFlushTicks { get; private set; }
    public int BatchCount { get; private set; }
    public int InsertedImages { get; private set; }
    public int UpdatedImages { get; private set; }
    public int FlushedNodes { get; private set; }
    public DbWriteTiming DbTotals { get; } = new();

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public void RecordFolderDiscovery(string path, bool recursive, int extensionCount, int fileCount, long elapsedTicks)
    {
        DiscoverTotalTicks += elapsedTicks;
        _folderDiscoveries.Add(new FolderDiscoveryStat(path, recursive, extensionCount, fileCount, elapsedTicks));
    }

    public void RecordStatusUpdate(long elapsedTicks)
    {
        StatusUpdateTicks += elapsedTicks;
        StatusUpdateCount++;
    }

    public string? RecordFileRead(string filePath, MetadataReadTiming timing, long modelBuildTicks)
    {
        long totalFileTicks = timing.TotalTicks + modelBuildTicks;

        FilesMeasured++;
        MetadataTotalTicks += totalFileTicks;
        FileReadAndHashTicks += timing.FileReadAndHashTicks;
        MagicDetectTicks += timing.MagicDetectTicks;
        ContainerReadTicks += timing.ContainerReadTicks;
        TagParseTicks += timing.TagParseTicks;
        ComfyParseTicks += timing.ComfyParseTicks;
        FfprobeTicks += timing.FfprobeTicks;
        TxtFallbackTicks += timing.TxtFallbackTicks;
        StealthPngTicks += timing.StealthPngTicks;
        ImageSizeTicks += timing.ImageSizeTicks;
        FinalizeTicks += timing.FinalizeTicks;
        RetryWaitTicks += timing.RetryWaitTicks;
        ModelBuildTicks += modelBuildTicks;
        TotalBytesRead += timing.FileSizeBytes;
        if (timing.FfprobeInvoked) FfprobeCount++;
        if (timing.StealthPngInvoked) StealthPngCount++;
        if (timing.ImageSizeInvoked) ImageSizeCount++;
        RetryCount += timing.RetryCount;

        // Batch accumulators
        _batchFileCount++;
        _batchReadTotalTicks += totalFileTicks;
        _batchHashTicks += timing.FileReadAndHashTicks;
        _batchMetaTicks += timing.ContainerReadTicks + timing.TagParseTicks + timing.TxtFallbackTicks;
        _batchComfyTicks += timing.ComfyParseTicks;
        _batchFfprobeTicks += timing.FfprobeTicks;
        _batchStealthTicks += timing.StealthPngTicks;
        _batchImgSizeTicks += timing.ImageSizeTicks;

        // Extension stats
        var ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext)) ext = "(none)";
        if (!_byExtension.TryGetValue(ext, out var extStat))
        {
            extStat = new ExtensionStats();
            _byExtension[ext] = extStat;
        }
        extStat.Count++;
        extStat.TotalBytes += timing.FileSizeBytes;
        extStat.TotalTicks += totalFileTicks;
        if (totalFileTicks > extStat.MaxTicks) extStat.MaxTicks = totalFileTicks;
        extStat.FileReadAndHashTicks += timing.FileReadAndHashTicks;
        extStat.ContainerReadTicks += timing.ContainerReadTicks;
        extStat.TagParseTicks += timing.TagParseTicks;
        extStat.ComfyParseTicks += timing.ComfyParseTicks;
        extStat.FfprobeTicks += timing.FfprobeTicks;
        extStat.TxtFallbackTicks += timing.TxtFallbackTicks;
        extStat.StealthPngTicks += timing.StealthPngTicks;
        extStat.ImageSizeTicks += timing.ImageSizeTicks;
        extStat.ModelBuildTicks += modelBuildTicks;
        extStat.RetryWaitTicks += timing.RetryWaitTicks;
        if (timing.FfprobeInvoked) extStat.FfprobeCount++;
        if (timing.StealthPngInvoked) extStat.StealthPngCount++;
        if (timing.ImageSizeInvoked) extStat.ImageSizeCount++;

        // Track Top N slowest files
        if (_slowestFiles.Count < MaxSlowFiles || totalFileTicks > _slowestFiles[^1].TotalTicks)
        {
            var entry = new SlowFileEntry(
                filePath,
                timing.FileSizeBytes,
                timing.DetectedFormat,
                totalFileTicks,
                timing.FileReadAndHashTicks,
                timing.ContainerReadTicks,
                timing.TagParseTicks,
                timing.ComfyParseTicks,
                timing.FfprobeTicks,
                timing.TxtFallbackTicks,
                timing.StealthPngTicks,
                timing.ImageSizeTicks,
                modelBuildTicks,
                timing.RetryWaitTicks);

            int insertIdx = _slowestFiles.FindIndex(e => totalFileTicks > e.TotalTicks);
            if (insertIdx < 0) _slowestFiles.Add(entry);
            else _slowestFiles.Insert(insertIdx, entry);

            if (_slowestFiles.Count > MaxSlowFiles)
            {
                _slowestFiles.RemoveAt(_slowestFiles.Count - 1);
            }
        }

        double totalMs = Ms(totalFileTicks);
        if (totalMs >= SlowFileThresholdMs && _slowFileLiveLogCount < MaxSlowFileLiveLogs)
        {
            _slowFileLiveLogCount++;
            return FormatSlowFileLine(filePath, timing.FileSizeBytes, timing.DetectedFormat, totalFileTicks,
                timing.FileReadAndHashTicks, timing.ContainerReadTicks, timing.TagParseTicks,
                timing.ComfyParseTicks, timing.FfprobeTicks, timing.TxtFallbackTicks,
                timing.StealthPngTicks, timing.ImageSizeTicks, modelBuildTicks, timing.RetryWaitTicks);
        }

        return null;
    }

    public string RecordBatchFlush(
        long batchFlushTicks,
        DbWriteTiming batchDbTiming,
        int inserted,
        int updated,
        int nodesFlushed,
        int processedTotal,
        int totalFiles,
        long scanElapsedTicks)
    {
        BatchCount++;
        DbFlushTotalTicks += batchFlushTicks;
        if (batchFlushTicks > MaxBatchFlushTicks) MaxBatchFlushTicks = batchFlushTicks;
        InsertedImages += inserted;
        UpdatedImages += updated;
        FlushedNodes += nodesFlushed;
        DbTotals.AddFrom(batchDbTiming);

        double elapsedSec = scanElapsedTicks / (double)Stopwatch.Frequency;
        double rate = elapsedSec > 0 ? processedTotal / elapsedSec : 0;

        var line = string.Create(CultureInfo.InvariantCulture,
            $"[ScanPerf] Batch #{BatchCount} ({processedTotal}/{totalFiles}, +{inserted} ins/{updated} upd, {nodesFlushed} nodes) | " +
            $"read({_batchFileCount})={Ms(_batchReadTotalTicks):F1}ms " +
            $"[hash={Ms(_batchHashTicks):F1}, meta={Ms(_batchMetaTicks):F1}, comfy={Ms(_batchComfyTicks):F1}, ffprobe={Ms(_batchFfprobeTicks):F1}, stealth={Ms(_batchStealthTicks):F1}, size={Ms(_batchImgSizeTicks):F1}] | " +
            $"flush={Ms(batchFlushTicks):F1}ms " +
            $"[folder={batchDbTiming.EnsureFolderMs:F1}({batchDbTiming.EnsureFolderDbLookups}db), prep={batchDbTiming.PrepareMs:F1}, imgSql={batchDbTiming.ImageInsertSqlMs + batchDbTiming.ImageUpdateSqlMs:F1}, nodeSql={batchDbTiming.NodeDeleteMs + batchDbTiming.NodeInsertMs:F1}, propSql={batchDbTiming.NodePropertyInsertMs:F1}({batchDbTiming.NodePropertyChunks}ch), commit={batchDbTiming.CommitMs:F1}] | " +
            $"elapsed={elapsedSec:F2}s ({rate:F1} files/s)");

        _batchFileCount = 0;
        _batchReadTotalTicks = 0;
        _batchHashTicks = 0;
        _batchMetaTicks = 0;
        _batchComfyTicks = 0;
        _batchFfprobeTicks = 0;
        _batchStealthTicks = 0;
        _batchImgSizeTicks = 0;

        return line;
    }

    public string FormatSummary(long totalScanTicks, int processed, int total, int added, int errors, bool cancelled)
    {
        double totalMs = Math.Max(0.001, Ms(totalScanTicks));
        double totalSec = totalMs / 1000.0;
        double filesPerSec = totalSec > 0 ? processed / totalSec : 0;
        double totalMb = TotalBytesRead / (1024.0 * 1024.0);
        double mbPerSec = totalSec > 0 ? totalMb / totalSec : 0;

        bool isParallel = PipelineWallTicks > 0;
        long dbInitTicks = LoadFoldersTicks + LoadExistingPathsTicks;
        long accountedTicks = isParallel
            ? LockWaitTicks + dbInitTicks + DiscoverTotalTicks + LoopSetupTicks + DbOpenTicks + PipelineWallTicks
            : LockWaitTicks + dbInitTicks + DiscoverTotalTicks + LoopSetupTicks +
              DbOpenTicks + MetadataTotalTicks + DbFlushTotalTicks + StatusUpdateTicks;
        long otherTicks = Math.Max(0, totalScanTicks - accountedTicks);
        double metaPctDenom = isParallel ? Math.Max(0.001, Ms(MetadataTotalTicks)) : totalMs;

        var sb = new StringBuilder();
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"[ScanPerf] === Scan Performance Summary ({(cancelled ? "CANCELLED" : "COMPLETE")}) ==="));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"  Total: {totalMs:F1}ms ({totalSec:F2}s) | Files: {processed}/{total} (saved={added}, ins={InsertedImages}, upd={UpdatedImages}, nodes={FlushedNodes}, err={errors}) | Throughput: {filesPerSec:F1} files/s, {totalMb:F1} MB ({mbPerSec:F1} MB/s)"));

        sb.AppendLine("  Phase breakdown:");
        AppendPhase(sb, "LockWait", LockWaitTicks, totalMs);
        AppendPhase(sb, "DbInit (total)", dbInitTicks, totalMs,
            $"folders={Ms(LoadFoldersTicks):F1}ms, existingPaths={Ms(LoadExistingPathsTicks):F1}ms");
        AppendPhase(sb, "Discovery", DiscoverTotalTicks, totalMs,
            $"{_folderDiscoveries.Count} folder(s)");
        AppendPhase(sb, "LoopSetup", LoopSetupTicks, totalMs);
        AppendPhase(sb, "DbOpen", DbOpenTicks, totalMs);

        if (isParallel)
        {
            long readWaitOverlapTicks = Math.Max(0, PipelineWallTicks - DbFlushTotalTicks - StatusUpdateTicks);
            double effParallel = PipelineWallTicks > 0 ? (double)MetadataTotalTicks / PipelineWallTicks : 1.0;
            AppendPhase(sb, "PipelineWall", PipelineWallTicks, totalMs,
                $"workers={WorkerCount}, readWait/overlap={Ms(readWaitOverlapTicks):F1}ms, dbFlush={Ms(DbFlushTotalTicks):F1}ms, statusUI={Ms(StatusUpdateTicks):F1}ms");
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"    {"MetadataRead+Build",-18}: {Ms(MetadataTotalTicks),8:F1}ms (worker cumulative, effParallel={effParallel:F2}x, workers={WorkerCount}) [{FilesMeasured} files, avg={(FilesMeasured > 0 ? Ms(MetadataTotalTicks) / FilesMeasured : 0):F2}ms/file]"));
        }
        else
        {
            AppendPhase(sb, "MetadataRead+Build", MetadataTotalTicks, totalMs,
                $"{FilesMeasured} files, avg={(FilesMeasured > 0 ? Ms(MetadataTotalTicks) / FilesMeasured : 0):F2}ms/file");
        }

        // Metadata sub-breakdown (relative to MetadataTotalTicks in parallel mode, totalMs in serial mode)
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - FileRead+Hash   : {Ms(FileReadAndHashTicks),8:F1}ms ({Pct(FileReadAndHashTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - MagicDetect     : {Ms(MagicDetectTicks),8:F1}ms ({Pct(MagicDetectTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ContainerRead   : {Ms(ContainerReadTicks),8:F1}ms ({Pct(ContainerReadTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - TagParse        : {Ms(TagParseTicks),8:F1}ms ({Pct(TagParseTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ComfyUIParse    : {Ms(ComfyParseTicks),8:F1}ms ({Pct(ComfyParseTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ffprobe         : {Ms(FfprobeTicks),8:F1}ms ({Pct(FfprobeTicks, metaPctDenom),5:F1}%) [calls={FfprobeCount}]"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - TxtFallback     : {Ms(TxtFallbackTicks),8:F1}ms ({Pct(TxtFallbackTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - StealthPng      : {Ms(StealthPngTicks),8:F1}ms ({Pct(StealthPngTicks, metaPctDenom),5:F1}%) [calls={StealthPngCount}]"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ImageSize       : {Ms(ImageSizeTicks),8:F1}ms ({Pct(ImageSizeTicks, metaPctDenom),5:F1}%) [calls={ImageSizeCount}]"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - Finalize(FileIO): {Ms(FinalizeTicks),8:F1}ms ({Pct(FinalizeTicks, metaPctDenom),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ModelBuild      : {Ms(ModelBuildTicks),8:F1}ms ({Pct(ModelBuildTicks, metaPctDenom),5:F1}%)"));
        if (RetryCount > 0)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"      - IORetryWait     : {Ms(RetryWaitTicks),8:F1}ms ({Pct(RetryWaitTicks, metaPctDenom),5:F1}%) [retries={RetryCount}]"));
        }

        AppendPhase(sb, "DbFlush", DbFlushTotalTicks, totalMs,
            $"{BatchCount} batch(es), avg={(BatchCount > 0 ? Ms(DbFlushTotalTicks) / BatchCount : 0):F1}ms, max={Ms(MaxBatchFlushTicks):F1}ms");

        // DB sub-breakdown
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - EnsureFolder    : {DbTotals.EnsureFolderMs,8:F1}ms ({Pct(DbTotals.EnsureFolderTicks, totalMs),5:F1}%) [calls={DbTotals.EnsureFolderCalls}, dbLookups={DbTotals.EnsureFolderDbLookups}]"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - Prepare/Reflect : {DbTotals.PrepareMs,8:F1}ms ({Pct(DbTotals.PrepareTicks, totalMs),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - ImageInsertSQL  : {DbTotals.ImageInsertSqlMs,8:F1}ms ({Pct(DbTotals.ImageInsertSqlTicks, totalMs),5:F1}%)"));
        if (DbTotals.ImageUpdateSqlTicks > 0)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"      - ImageUpdateSQL  : {DbTotals.ImageUpdateSqlMs,8:F1}ms ({Pct(DbTotals.ImageUpdateSqlTicks, totalMs),5:F1}%)"));
        }
        if (DbTotals.NodeDeleteTicks > 0)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"      - NodeDeleteSQL   : {DbTotals.NodeDeleteMs,8:F1}ms ({Pct(DbTotals.NodeDeleteTicks, totalMs),5:F1}%)"));
        }
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - NodeInsertSQL   : {DbTotals.NodeInsertMs,8:F1}ms ({Pct(DbTotals.NodeInsertTicks, totalMs),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - NodePropSQL     : {DbTotals.NodePropertyInsertMs,8:F1}ms ({Pct(DbTotals.NodePropertyInsertTicks, totalMs),5:F1}%) [chunks={DbTotals.NodePropertyChunks}]"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - CommitSQL       : {DbTotals.CommitMs,8:F1}ms ({Pct(DbTotals.CommitTicks, totalMs),5:F1}%)"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"      - RegisterSamplers: {DbTotals.RegisterSamplersMs,8:F1}ms ({Pct(DbTotals.RegisterSamplersTicks, totalMs),5:F1}%)"));

        AppendPhase(sb, "StatusUpdates(UI)", StatusUpdateTicks, totalMs, $"{StatusUpdateCount} calls");
        AppendPhase(sb, "Other/Overhead", otherTicks, totalMs);

        if (_folderDiscoveries.Count > 0)
        {
            sb.AppendLine("  Discovery per folder:");
            foreach (var f in _folderDiscoveries.OrderByDescending(x => x.ElapsedTicks))
            {
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"    {Ms(f.ElapsedTicks),8:F1}ms | files={f.FileCount,6} | exts={f.ExtensionCount} | recursive={f.Recursive} | {f.Path}"));
            }
        }

        if (_byExtension.Count > 0)
        {
            sb.AppendLine("  Metadata read by extension:");
            foreach (var (ext, st) in _byExtension.OrderByDescending(kv => kv.Value.TotalTicks))
            {
                double avg = st.Count > 0 ? Ms(st.TotalTicks) / st.Count : 0;
                double mb = st.TotalBytes / (1024.0 * 1024.0);
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"    {ext,-6}: count={st.Count,5}, size={mb,7:F1}MB, total={Ms(st.TotalTicks),8:F1}ms, avg={avg,6:F2}ms, max={Ms(st.MaxTicks),7:F1}ms " +
                    $"[hash={Ms(st.FileReadAndHashTicks):F1}, cont={Ms(st.ContainerReadTicks):F1}, tag={Ms(st.TagParseTicks):F1}, comfy={Ms(st.ComfyParseTicks):F1}, " +
                    $"ffprobe={Ms(st.FfprobeTicks):F1}({st.FfprobeCount}), txt={Ms(st.TxtFallbackTicks):F1}, stealth={Ms(st.StealthPngTicks):F1}({st.StealthPngCount}), size={Ms(st.ImageSizeTicks):F1}({st.ImageSizeCount}), model={Ms(st.ModelBuildTicks):F1}]"));
            }
        }

        if (_slowestFiles.Count > 0)
        {
            sb.AppendLine($"  Slowest files (top {_slowestFiles.Count}):");
            for (int i = 0; i < _slowestFiles.Count; i++)
            {
                var e = _slowestFiles[i];
                sb.AppendLine($"    #{i + 1,2}: {FormatSlowFileLine(e.FilePath, e.FileSizeBytes, e.DetectedFormat, e.TotalTicks, e.FileReadAndHashTicks, e.ContainerReadTicks, e.TagParseTicks, e.ComfyParseTicks, e.FfprobeTicks, e.TxtFallbackTicks, e.StealthPngTicks, e.ImageSizeTicks, e.ModelBuildTicks, e.RetryWaitTicks)}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendPhase(StringBuilder sb, string label, long ticks, double totalMs, string? extra = null)
    {
        if (string.IsNullOrEmpty(extra))
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"    {label,-18}: {Ms(ticks),8:F1}ms ({Pct(ticks, totalMs),5:F1}%)"));
        }
        else
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"    {label,-18}: {Ms(ticks),8:F1}ms ({Pct(ticks, totalMs),5:F1}%) [{extra}]"));
        }
    }

    private static double Pct(long ticks, double totalMs) => totalMs > 0 ? Ms(ticks) * 100.0 / totalMs : 0;

    private static string FormatSlowFileLine(
        string filePath,
        long fileSizeBytes,
        string detectedFormat,
        long totalTicks,
        long hashTicks,
        long containerTicks,
        long tagTicks,
        long comfyTicks,
        long ffprobeTicks,
        long txtTicks,
        long stealthTicks,
        long imgSizeTicks,
        long modelBuildTicks,
        long retryTicks)
    {
        var parts = new List<string>(8);
        if (Ms(hashTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"hash={Ms(hashTicks):F1}ms"));
        if (Ms(containerTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"cont={Ms(containerTicks):F1}ms"));
        if (Ms(tagTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"tag={Ms(tagTicks):F1}ms"));
        if (Ms(comfyTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"comfy={Ms(comfyTicks):F1}ms"));
        if (Ms(ffprobeTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"ffprobe={Ms(ffprobeTicks):F1}ms"));
        if (Ms(txtTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"txt={Ms(txtTicks):F1}ms"));
        if (Ms(stealthTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"stealth={Ms(stealthTicks):F1}ms"));
        if (Ms(imgSizeTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"size={Ms(imgSizeTicks):F1}ms"));
        if (Ms(modelBuildTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"model={Ms(modelBuildTicks):F1}ms"));
        if (Ms(retryTicks) >= 0.5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"retry={Ms(retryTicks):F1}ms"));

        double sizeKb = fileSizeBytes / 1024.0;
        string sizeStr = sizeKb >= 1024.0
            ? string.Create(CultureInfo.InvariantCulture, $"{sizeKb / 1024.0:F2}MB")
            : string.Create(CultureInfo.InvariantCulture, $"{sizeKb:F0}KB");

        return string.Create(CultureInfo.InvariantCulture,
            $"{Ms(totalTicks):F1}ms ({sizeStr}, fmt={detectedFormat}) [{string.Join(", ", parts)}] {filePath}");
    }
}
