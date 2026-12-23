using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;
using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class ThumbnailServiceTests : IDisposable
{
    private readonly string _tempDir = WebTestHelper.CreateTempDir();

    public void Dispose() => WebTestHelper.DeleteTempDir(_tempDir);

    [Fact]
    public async Task GetOrCreateThumbnail_MissingAndCorruptAndValidAndCacheAndClear()
    {
        var svc = new ThumbnailService(NullLogger<ThumbnailService>.Instance);
        svc.ClearCache();

        // Missing file -> null
        Assert.Null(await svc.GetOrCreateThumbnailPathAsync(Path.Combine(_tempDir, "missing.png"), ImageType.Image, 224, CancellationToken.None));

        // Corrupt image -> null
        var corrupt = Path.Combine(_tempDir, "corrupt.png");
        File.WriteAllBytes(corrupt, [1, 2, 3, 4]);
        Assert.Null(await svc.GetOrCreateThumbnailPathAsync(corrupt, ImageType.Image, 224, CancellationToken.None));

        // Valid PNG -> generates WebP thumbnail, clamped/normalized size, hits cache on second call
        var png = Path.Combine(_tempDir, "valid.png");
        File.WriteAllBytes(png, WebTestHelper.CreateSamplePng(400, 200));

        var thumb1 = await svc.GetOrCreateThumbnailPathAsync(png, ImageType.Image, size: 10, CancellationToken.None);
        Assert.NotNull(thumb1);
        Assert.True(File.Exists(thumb1));
        Assert.EndsWith(".webp", thumb1);

        var thumb2 = await svc.GetOrCreateThumbnailPathAsync(png, ImageType.Image, size: 96, CancellationToken.None);
        Assert.Equal(thumb1, thumb2);

        // ClearCache removes cached file(s)
        var removed = svc.ClearCache();
        Assert.True(removed >= 1);
        Assert.Equal(0, svc.ClearCache());
    }

    [Fact]
    public async Task GetOrCreateThumbnailFromMetadata_CacheHitWithoutSource_NormalizeAndInvalidate_AndJpegScaled()
    {
        var svc = new ThumbnailService(NullLogger<ThumbnailService>.Instance);
        svc.ClearCache();

        var png = Path.Combine(_tempDir, "meta_test.png");
        var pngBytes = WebTestHelper.CreateSamplePng(600, 400);
        File.WriteAllBytes(png, pngBytes);
        var fi = new FileInfo(png);
        var modTicks = fi.LastWriteTimeUtc.Ticks;
        var fileSize = fi.Length;

        var res1 = await svc.GetOrCreateThumbnailFromMetadataAsync(png, ImageType.Image, modTicks, fileSize, 128, CancellationToken.None);
        Assert.Equal(ThumbnailLookupStatus.Found, res1.Status);
        Assert.NotNull(res1.CachePath);
        Assert.True(File.Exists(res1.CachePath));

        // Delete source file from disk; cache hit must still succeed without accessing the source file
        File.Delete(png);

        var res2 = await svc.GetOrCreateThumbnailFromMetadataAsync(png, ImageType.Image, modTicks, fileSize, 224, CancellationToken.None);
        Assert.Equal(ThumbnailLookupStatus.Found, res2.Status);
        Assert.Equal(res1.CachePath, res2.CachePath);

        var res3 = await svc.GetOrCreateThumbnailFromMetadataAsync(png, ImageType.Image, modTicks, fileSize, 384, CancellationToken.None);
        Assert.Equal(ThumbnailLookupStatus.Found, res3.Status);
        Assert.Equal(res1.CachePath, res3.CachePath);

        // Invalidate cache -> next lookup sees SourceMissing
        Assert.True(svc.InvalidateThumbnail(png, modTicks, fileSize));
        Assert.False(svc.InvalidateThumbnail(png, modTicks, fileSize));

        var resMissing = await svc.GetOrCreateThumbnailFromMetadataAsync(png, ImageType.Image, modTicks, fileSize, 224, CancellationToken.None);
        Assert.Equal(ThumbnailLookupStatus.SourceMissing, resMissing.Status);
        Assert.Null(resMissing.CachePath);

        // Large JPEG goes through SKCodec scaled decode path
        var jpg = Path.Combine(_tempDir, "large.jpg");
        var info = new SKImageInfo(1200, 800, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var bitmap = new SKBitmap(info))
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(200, 80, 40, 255));
            using var skImage = SKImage.FromBitmap(bitmap);
            using var encoded = skImage.Encode(SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(jpg, encoded.ToArray());
        }

        var jpgInfo = new FileInfo(jpg);
        var jpgRes = await svc.GetOrCreateThumbnailFromMetadataAsync(jpg, ImageType.Image, jpgInfo.LastWriteTimeUtc.Ticks, jpgInfo.Length, 224, CancellationToken.None);
        Assert.Equal(ThumbnailLookupStatus.Found, jpgRes.Status);
        Assert.NotNull(jpgRes.CachePath);
        using (var decodedThumb = SKBitmap.Decode(jpgRes.CachePath))
        {
            Assert.NotNull(decodedThumb);
            Assert.Equal(ThumbnailService.DefaultCacheSize, Math.Max(decodedThumb.Width, decodedThumb.Height));
        }

        svc.ClearCache();
    }

    [Fact]
    public async Task ThumbnailTiming_AndPerformanceTracker_RecordMetricsAndFormatSummary()
    {
        var svc = new ThumbnailService(NullLogger<ThumbnailService>.Instance);
        svc.ClearCache();

        var png = Path.Combine(_tempDir, "timed.png");
        File.WriteAllBytes(png, WebTestHelper.CreateSamplePng(500, 300));
        var fi = new FileInfo(png);

        var missTiming = new ThumbnailTiming();
        var missRes = await svc.GetOrCreateThumbnailFromMetadataAsync(
            png, ImageType.Image, fi.LastWriteTimeUtc.Ticks, fi.Length, ThumbnailService.DefaultCacheSize, CancellationToken.None, missTiming);
        Assert.Equal(ThumbnailLookupStatus.Found, missRes.Status);
        Assert.False(missTiming.CacheHit);
        Assert.False(missTiming.IsVideo);
        Assert.True(missTiming.SourceBytes > 0);
        Assert.Equal(500, missTiming.SourceWidth);
        Assert.Equal(300, missTiming.SourceHeight);
        Assert.True(missTiming.SourceReadTicks > 0);
        Assert.True(missTiming.DecodeTicks > 0);
        Assert.True(missTiming.ResizeEncodeTicks > 0);
        Assert.True(missTiming.CacheMoveTicks > 0);

        var hitTiming = new ThumbnailTiming();
        var hitRes = await svc.GetOrCreateThumbnailFromMetadataAsync(
            png, ImageType.Image, fi.LastWriteTimeUtc.Ticks, fi.Length, ThumbnailService.DefaultCacheSize, CancellationToken.None, hitTiming);
        Assert.Equal(ThumbnailLookupStatus.Found, hitRes.Status);
        Assert.True(hitTiming.CacheHit);
        Assert.Equal(0, hitTiming.SourceReadTicks);
        Assert.Equal(0, hitTiming.DecodeTicks);
        Assert.Equal(0, hitTiming.ResizeEncodeTicks);

        using var tracker = new ThumbnailPerformanceTracker(NullLogger<ThumbnailPerformanceTracker>.Instance);
        var f1 = tracker.BeginRequest();
        tracker.CompleteRequest(1, png, "HTTP/1.1", missRes.Status, false, 1000, 100, 0, missTiming, f1);
        var f2 = tracker.BeginRequest();
        tracker.CompleteRequest(2, png, "HTTP/1.1", hitRes.Status, false, 200, 50, 0, hitTiming, f2);
        var f3 = tracker.BeginRequest();
        tracker.CompleteRequest(3, png, "HTTP/1.1", ThumbnailLookupStatus.SourceMissing, false, 150, 40, 0, new ThumbnailTiming(), f3);
        var f4 = tracker.BeginRequest();
        tracker.CompleteRequest(4, png, "HTTP/1.1", null, true, 120, 30, 0, new ThumbnailTiming(), f4);

        var summary = tracker.FlushBurst();
        Assert.NotNull(summary);
        Assert.StartsWith("[ThumbPerf] BurstSummary:", summary);
        Assert.Contains("reqs=4", summary);
        Assert.Contains("hit=1", summary);
        Assert.Contains("gen=1", summary);
        Assert.Contains("missing=1", summary);
        Assert.Contains("cancel=1", summary);
        Assert.Null(tracker.FlushBurst());

        svc.ClearCache();
    }

    [Fact]
    public async Task IsCached_ForegroundBusy_AndPrefetchService_NextPageOnly()
    {
        var svc = new ThumbnailService(NullLogger<ThumbnailService>.Instance);
        svc.ClearCache();

        // Foreground activity tracking
        Assert.False(svc.IsForegroundBusy(quietWindowMs: 0));
        svc.BeginForegroundRequest();
        Assert.True(svc.IsForegroundBusy(quietWindowMs: 0));
        svc.EndForegroundRequest();
        Assert.False(svc.IsForegroundBusy(quietWindowMs: 0));

        // Seed 2 images across 2 pages (pageSize = 1)
        var (store, dbDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var rootId = store.AddRootFolder(_tempDir, watched: false, recursive: true);
            var img1Path = Path.Combine(_tempDir, "page1.png");
            var img2Path = Path.Combine(_tempDir, "page2.png");
            File.WriteAllBytes(img1Path, WebTestHelper.CreateSamplePng(300, 200));
            File.WriteAllBytes(img2Path, WebTestHelper.CreateSamplePng(300, 200));

            var fi1 = new FileInfo(img1Path);
            var fi2 = new FileInfo(img2Path);

            var img1 = new Image
            {
                RootFolderId = rootId,
                Path = img1Path,
                FileName = "page1.png",
                CreatedDate = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc),
                ModifiedDate = fi1.LastWriteTimeUtc,
                FileSize = fi1.Length,
                Type = ImageType.Image
            };
            var img2 = new Image
            {
                RootFolderId = rootId,
                Path = img2Path,
                FileName = "page2.png",
                CreatedDate = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                ModifiedDate = fi2.LastWriteTimeUtc,
                FileSize = fi2.Length,
                Type = ImageType.Image
            };

            using (var db = store.OpenConnection())
            {
                store.AddImages(db, [img1, img2], [], new Dictionary<string, Folder>(), CancellationToken.None);
            }

            Assert.False(svc.IsCached(img1.Path, img1.ModifiedDate.Ticks, img1.FileSize));
            Assert.False(svc.IsCached(img2.Path, img2.ModifiedDate.Ticks, img2.FileSize));

            using var prefetch = new ThumbnailPrefetchService(store, svc, NullLogger<ThumbnailPrefetchService>.Instance);
            var opts = new QueryOptions { HideDeleted = true, HideUnavailable = true };

            // Random sort must not schedule prefetch
            prefetch.ScheduleNextPage(opts, new Sorting("Random", "Z-A"), currentPage: 1, totalPages: 2, pageSize: 1, debounceMs: 0);
            Assert.Null(prefetch.CurrentTask);

            // Schedule prefetch for page 2 (Date Created DESC => page1=img1, page2=img2)
            prefetch.ScheduleNextPage(opts, new Sorting("Date Created", "Z-A"), currentPage: 1, totalPages: 2, pageSize: 1, debounceMs: 0);
            Assert.NotNull(prefetch.CurrentTask);
            await prefetch.CurrentTask!;

            Assert.False(svc.IsCached(img1.Path, img1.ModifiedDate.Ticks, img1.FileSize));
            Assert.True(svc.IsCached(img2.Path, img2.ModifiedDate.Ticks, img2.FileSize));

            // Invalidate makes IsCached return false again
            Assert.True(svc.InvalidateThumbnail(img2.Path, img2.ModifiedDate.Ticks, img2.FileSize));
            Assert.False(svc.IsCached(img2.Path, img2.ModifiedDate.Ticks, img2.FileSize));

            prefetch.Cancel();
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(dbDir);
            svc.ClearCache();
        }
    }
}
