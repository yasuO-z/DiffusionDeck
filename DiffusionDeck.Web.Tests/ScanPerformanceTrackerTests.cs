using System.Diagnostics;
using DiffusionDeck.Database;
using DiffusionDeck.IO;
using DiffusionDeck.Web.Services;

namespace DiffusionDeck.Web.Tests;

public class ScanPerformanceTrackerTests
{
    [Fact]
    public void Ms_ConvertsTicksAccurately()
    {
        Assert.Equal(0.0, ScanPerformanceTracker.Ms(0));
        Assert.Equal(1000.0, ScanPerformanceTracker.Ms(Stopwatch.Frequency), precision: 6);
    }

    [Fact]
    public void RecordAndFormatSummary_CoversFastSlowExtensionsBatchAndCancel()
    {
        var tracker = new ScanPerformanceTracker();
        tracker.RecordFolderDiscovery("/imgs", recursive: true, extensionCount: 4, fileCount: 12, elapsedTicks: Stopwatch.Frequency / 10);
        tracker.RecordStatusUpdate(Stopwatch.Frequency / 100);

        // Fast file returns null
        var fastTiming = new MetadataReadTiming
        {
            TotalTicks = Stopwatch.Frequency / 1000, // 1ms
            FileSizeBytes = 2048,
            DetectedFormat = "A1111"
        };
        Assert.Null(tracker.RecordFileRead("/imgs/fast.png", fastTiming, modelBuildTicks: 0));

        // Slow file (>= 250ms) returns formatted slow line
        var slowTicks = Stopwatch.Frequency / 2; // 500ms
        var slowTiming = new MetadataReadTiming
        {
            TotalTicks = slowTicks,
            FileReadAndHashTicks = slowTicks / 2,
            FfprobeTicks = slowTicks / 4,
            FfprobeInvoked = true,
            StealthPngInvoked = true,
            ImageSizeInvoked = true,
            RetryCount = 1,
            RetryWaitTicks = slowTicks / 10,
            FileSizeBytes = 2 * 1024 * 1024,
            DetectedFormat = "ComfyUI"
        };
        var slowLine = tracker.RecordFileRead("/imgs/noext", slowTiming, modelBuildTicks: 1000);
        Assert.NotNull(slowLine);
        Assert.Contains("2.00MB", slowLine);
        Assert.Contains("fmt=ComfyUI", slowLine);

        // Exceed MaxSlowFiles (10)
        for (int i = 0; i < 12; i++)
        {
            tracker.RecordFileRead($"/imgs/s{i}.png", new MetadataReadTiming
            {
                TotalTicks = slowTicks + i * 1000,
                FileSizeBytes = 512 * 1024,
                DetectedFormat = "PNG"
            }, 0);
        }

        var batchLine = tracker.RecordBatchFlush(
            batchFlushTicks: Stopwatch.Frequency / 20,
            batchDbTiming: new DbWriteTiming { EnsureFolderCalls = 2, NodePropertyChunks = 1 },
            inserted: 5, updated: 1, nodesFlushed: 10,
            processedTotal: 6, totalFiles: 14,
            scanElapsedTicks: Stopwatch.Frequency);
        Assert.Contains("[ScanPerf] Batch #1", batchLine);
        Assert.Equal(1, tracker.BatchCount);
        Assert.Equal(5, tracker.InsertedImages);
        Assert.Equal(1, tracker.UpdatedImages);
        Assert.Equal(10, tracker.FlushedNodes);

        var summary = tracker.FormatSummary(Stopwatch.Frequency, 14, 14, 14, 0, cancelled: false);
        Assert.Contains("COMPLETE", summary);
        Assert.Contains("Discovery per folder:", summary);
        Assert.Contains("Metadata read by extension:", summary);
        Assert.Contains("(none)", summary);
        Assert.Contains("Slowest files (top 10):", summary);
        Assert.Contains("IORetryWait", summary);

        var cancelledSummary = tracker.FormatSummary(Stopwatch.Frequency, 5, 14, 5, 1, cancelled: true);
        Assert.Contains("CANCELLED", cancelledSummary);
    }

    [Fact]
    public void FormatSummary_ParallelMode_ReportsPipelineWallAndEffectiveParallelism()
    {
        var tracker = new ScanPerformanceTracker
        {
            WorkerCount = 4,
            PipelineWallTicks = Stopwatch.Frequency // 1s wall
        };

        // Record cumulative worker time > wall time (4 workers x 750ms = 3s)
        var workerTicks = Stopwatch.Frequency * 3 / 4;
        for (int i = 0; i < 4; i++)
        {
            tracker.RecordFileRead($"/imgs/p{i}.png", new MetadataReadTiming
            {
                TotalTicks = workerTicks,
                ContainerReadTicks = workerTicks / 2,
                MagicDetectTicks = workerTicks / 4,
                FileSizeBytes = 1024 * 1024,
                DetectedFormat = "ComfyUI"
            }, 0);
        }

        var summary = tracker.FormatSummary(Stopwatch.Frequency, 4, 4, 4, 0, cancelled: false);
        Assert.Contains("PipelineWall", summary);
        Assert.Contains("workers=4", summary);
        Assert.Contains("effParallel=3.00x", summary);
    }
}
