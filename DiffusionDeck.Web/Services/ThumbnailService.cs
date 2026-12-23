using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DiffusionDeck.Common;
using SkiaSharp;

namespace DiffusionDeck.Web.Services;

public sealed class ThumbnailTiming
{
    public bool CacheHit { get; set; }
    public bool IsVideo { get; set; }
    public bool UsedScaledDecode { get; set; }
    public long SourceBytes { get; set; }
    public int SourceWidth { get; set; }
    public int SourceHeight { get; set; }
    public long CacheCheckTicks { get; set; }
    public long ThrottleWaitTicks { get; set; }
    public long SourceStatTicks { get; set; }
    public long SourceReadTicks { get; set; }
    public long DecodeTicks { get; set; }
    public long ResizeEncodeTicks { get; set; }
    public long VideoFfmpegTicks { get; set; }
    public long CacheMoveTicks { get; set; }
}

public enum ThumbnailLookupStatus
{
    Found,
    SourceMissing,
    Failed
}

public readonly record struct ThumbnailLookupResult(ThumbnailLookupStatus Status, string? CachePath);

public class ThumbnailService
{
    public const int DefaultCacheSize = 384;
    private const long MaxAsyncReadBytes = 64L * 1024 * 1024;

    private readonly string _cacheRoot;
    private readonly SemaphoreSlim _throttler;
    private readonly ILogger<ThumbnailService> _logger;
    private int _activeForegroundRequests;
    private long _lastForegroundActivityTimestamp;
    private const int WebpQuality = 80;
    private static readonly SKSamplingOptions ResizeSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm", ".mov", ".mkv", ".m4v"
    };

    public ThumbnailService(ILogger<ThumbnailService> logger)
    {
        _logger = logger;
        var baseDir = AppInfo.DataDir;
        _cacheRoot = Path.Combine(baseDir, "thumb-cache");
        Directory.CreateDirectory(_cacheRoot);
        _throttler = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount, 4, 8));
        _logger.LogInformation("Thumbnail cache directory: {CacheRoot}", _cacheRoot);
    }

    public static int NormalizeSize(int size)
    {
        return size <= DefaultCacheSize ? DefaultCacheSize : Math.Clamp(size, DefaultCacheSize, 640);
    }

    private string BuildCachePath(string imagePath, long modifiedDateTicks, long fileSize, int normalizedSize)
    {
        var keyBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{imagePath}|m:{modifiedDateTicks}|l:{fileSize}|s:{normalizedSize}"));
        var key = Convert.ToHexString(keyBytes).ToLowerInvariant();
        var bucketDir = Path.Combine(_cacheRoot, key[..2]);
        return Path.Combine(bucketDir, $"{key}.webp");
    }

    public void BeginForegroundRequest()
    {
        Interlocked.Increment(ref _activeForegroundRequests);
        Volatile.Write(ref _lastForegroundActivityTimestamp, Stopwatch.GetTimestamp());
    }

    public void EndForegroundRequest()
    {
        Volatile.Write(ref _lastForegroundActivityTimestamp, Stopwatch.GetTimestamp());
        Interlocked.Decrement(ref _activeForegroundRequests);
    }

    public bool IsForegroundBusy(int quietWindowMs = 250)
    {
        if (Volatile.Read(ref _activeForegroundRequests) > 0)
        {
            return true;
        }

        var last = Volatile.Read(ref _lastForegroundActivityTimestamp);
        if (last == 0)
        {
            return false;
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - last) * 1000.0 / Stopwatch.Frequency;
        return elapsedMs < quietWindowMs;
    }

    public bool IsCached(string imagePath, long modifiedDateTicks, long fileSize, int size = DefaultCacheSize)
    {
        var cachePath = BuildCachePath(imagePath, modifiedDateTicks, fileSize, NormalizeSize(size));
        return File.Exists(cachePath);
    }

    public bool InvalidateThumbnail(string imagePath, long modifiedDateTicks, long fileSize, int size = DefaultCacheSize)
    {
        var cachePath = BuildCachePath(imagePath, modifiedDateTicks, fileSize, NormalizeSize(size));
        if (!File.Exists(cachePath))
        {
            return false;
        }

        try
        {
            File.Delete(cachePath);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete cached thumbnail {CachePath}", cachePath);
            return false;
        }
    }

    public int ClearCache()
    {
        if (!Directory.Exists(_cacheRoot))
        {
            Directory.CreateDirectory(_cacheRoot);
            return 0;
        }

        int removed = 0;
        foreach (var file in Directory.EnumerateFiles(_cacheRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(file);
                removed++;
            }
            catch { }
        }

        foreach (var dir in Directory.EnumerateDirectories(_cacheRoot))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch { }
        }

        Directory.CreateDirectory(_cacheRoot);
        return removed;
    }

    public async Task<string?> GetOrCreateThumbnailPathAsync(string imagePath, ImageType mediaType, int size, CancellationToken cancellationToken)
    {
        var fi = new FileInfo(imagePath);
        if (!fi.Exists)
        {
            return null;
        }

        var result = await GetOrCreateThumbnailFromMetadataAsync(
            imagePath,
            mediaType,
            fi.LastWriteTimeUtc.Ticks,
            fi.Length,
            size,
            cancellationToken);
        return result.CachePath;
    }

    public async Task<ThumbnailLookupResult> GetOrCreateThumbnailFromMetadataAsync(
        string imagePath,
        ImageType mediaType,
        long modifiedDateTicks,
        long fileSize,
        int size,
        CancellationToken cancellationToken,
        ThumbnailTiming? timing = null)
    {
        var normalizedSize = NormalizeSize(size);
        var cachePath = BuildCachePath(imagePath, modifiedDateTicks, fileSize, normalizedSize);

        long tChk0 = timing != null ? Stopwatch.GetTimestamp() : 0;
        bool existsFast = File.Exists(cachePath);
        if (timing != null) timing.CacheCheckTicks += Stopwatch.GetTimestamp() - tChk0;

        if (existsFast)
        {
            if (timing != null) timing.CacheHit = true;
            return new ThumbnailLookupResult(ThumbnailLookupStatus.Found, cachePath);
        }

        var sw = Stopwatch.StartNew();
        long tWait0 = timing != null ? Stopwatch.GetTimestamp() : 0;
        await _throttler.WaitAsync(cancellationToken);
        if (timing != null) timing.ThrottleWaitTicks += Stopwatch.GetTimestamp() - tWait0;

        string? tempPath = null;
        try
        {
            long tChk1 = timing != null ? Stopwatch.GetTimestamp() : 0;
            bool existsAfterWait = File.Exists(cachePath);
            if (timing != null) timing.CacheCheckTicks += Stopwatch.GetTimestamp() - tChk1;

            if (existsAfterWait)
            {
                if (timing != null) timing.CacheHit = true;
                return new ThumbnailLookupResult(ThumbnailLookupStatus.Found, cachePath);
            }

            long tStat0 = timing != null ? Stopwatch.GetTimestamp() : 0;
            var fi = new FileInfo(imagePath);
            bool sourceExists = fi.Exists;
            long sourceLength = sourceExists ? fi.Length : 0;
            if (timing != null)
            {
                timing.SourceStatTicks += Stopwatch.GetTimestamp() - tStat0;
                timing.SourceBytes = sourceLength;
            }

            if (!sourceExists)
            {
                return new ThumbnailLookupResult(ThumbnailLookupStatus.SourceMissing, null);
            }

            var bucketDir = Path.GetDirectoryName(cachePath)!;
            Directory.CreateDirectory(bucketDir);
            tempPath = cachePath + $".{Guid.NewGuid():N}.tmp";

            var isVideo = mediaType == ImageType.Video || VideoExtensions.Contains(Path.GetExtension(imagePath));
            if (timing != null) timing.IsVideo = isVideo;

            if (isVideo)
            {
                long tVid0 = timing != null ? Stopwatch.GetTimestamp() : 0;
                var ok = await GenerateVideoThumbnailAsync(imagePath, tempPath, normalizedSize, cancellationToken);
                if (timing != null) timing.VideoFfmpegTicks += Stopwatch.GetTimestamp() - tVid0;
                if (!ok)
                {
                    return new ThumbnailLookupResult(ThumbnailLookupStatus.Failed, null);
                }
            }
            else
            {
                var ok = await GenerateImageThumbnailAsync(imagePath, sourceLength, tempPath, normalizedSize, cancellationToken, timing);
                if (!ok)
                {
                    return new ThumbnailLookupResult(ThumbnailLookupStatus.Failed, null);
                }
            }

            long tMove0 = timing != null ? Stopwatch.GetTimestamp() : 0;
            File.Move(tempPath, cachePath, overwrite: true);
            if (timing != null) timing.CacheMoveTicks += Stopwatch.GetTimestamp() - tMove0;
            tempPath = null;
            sw.Stop();
            if (timing == null)
            {
                _logger.LogDebug("Generated {Kind} thumbnail for {Path} (size={Size}) in {ElapsedMs}ms",
                    isVideo ? "video" : "image", imagePath, normalizedSize, sw.ElapsedMilliseconds);
            }
            return new ThumbnailLookupResult(ThumbnailLookupStatus.Found, cachePath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Thumbnail generation failed for {Path}", imagePath);
            return new ThumbnailLookupResult(ThumbnailLookupStatus.Failed, null);
        }
        finally
        {
            if (tempPath != null && File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
            _throttler.Release();
        }
    }

    private async Task<bool> GenerateImageThumbnailAsync(string imagePath, long sourceLength, string outputPath, int maxSize, CancellationToken cancellationToken, ThumbnailTiming? timing)
    {
        if (sourceLength <= MaxAsyncReadBytes)
        {
            long tRead0 = timing != null ? Stopwatch.GetTimestamp() : 0;
            var bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
            if (timing != null)
            {
                timing.SourceReadTicks += Stopwatch.GetTimestamp() - tRead0;
                timing.SourceBytes = bytes.LongLength;
            }
            return await Task.Run(() => EncodeThumbnailFromBytes(bytes, imagePath, outputPath, maxSize, timing), cancellationToken);
        }

        return await Task.Run(() => EncodeThumbnailFromPath(imagePath, outputPath, maxSize, timing), cancellationToken);
    }

    private bool EncodeThumbnailFromBytes(byte[] bytes, string imagePath, string outputPath, int maxSize, ThumbnailTiming? timing)
    {
        long tDec0 = timing != null ? Stopwatch.GetTimestamp() : 0;
        using var skData = SKData.CreateCopy(bytes);
        if (skData == null)
        {
            if (timing != null) timing.DecodeTicks += Stopwatch.GetTimestamp() - tDec0;
            _logger.LogWarning("SkiaSharp failed to wrap image bytes: {Path}", imagePath);
            return false;
        }

        var scaled = DecodeScaledBitmap(skData, maxSize, timing);
        if (scaled != null)
        {
            if (timing != null)
            {
                timing.UsedScaledDecode = true;
                timing.DecodeTicks += Stopwatch.GetTimestamp() - tDec0;
            }
            using (scaled)
            {
                return ResizeAndEncodeWebp(scaled, imagePath, outputPath, maxSize, timing);
            }
        }

        using var source = SKBitmap.Decode(skData);
        if (timing != null)
        {
            timing.DecodeTicks += Stopwatch.GetTimestamp() - tDec0;
            if (source != null)
            {
                timing.SourceWidth = source.Width;
                timing.SourceHeight = source.Height;
            }
        }
        return ResizeAndEncodeWebp(source, imagePath, outputPath, maxSize, timing);
    }

    private bool EncodeThumbnailFromPath(string imagePath, string outputPath, int maxSize, ThumbnailTiming? timing)
    {
        long tDec0 = timing != null ? Stopwatch.GetTimestamp() : 0;
        using var source = SKBitmap.Decode(imagePath);
        if (timing != null)
        {
            timing.DecodeTicks += Stopwatch.GetTimestamp() - tDec0;
            if (source != null)
            {
                timing.SourceWidth = source.Width;
                timing.SourceHeight = source.Height;
            }
        }
        return ResizeAndEncodeWebp(source, imagePath, outputPath, maxSize, timing);
    }

    private static SKBitmap? DecodeScaledBitmap(SKData skData, int maxSize, ThumbnailTiming? timing)
    {
        using var codec = SKCodec.Create(skData);
        if (codec == null || codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var info = codec.Info;
        if (timing != null)
        {
            timing.SourceWidth = info.Width;
            timing.SourceHeight = info.Height;
        }

        if (info.Width <= 0 || info.Height <= 0 || (info.Width <= maxSize && info.Height <= maxSize))
        {
            return null;
        }

        float scale = Math.Min((float)maxSize / info.Width, (float)maxSize / info.Height);
        var scaledSize = codec.GetScaledDimensions(scale);
        if (scaledSize.Width <= 0 || scaledSize.Height <= 0 ||
            (scaledSize.Width >= info.Width && scaledSize.Height >= info.Height))
        {
            return null;
        }

        var decodeInfo = new SKImageInfo(scaledSize.Width, scaledSize.Height, info.ColorType, info.AlphaType);
        var bitmap = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (result == SKCodecResult.Success || result == SKCodecResult.IncompleteInput)
        {
            return bitmap;
        }

        bitmap.Dispose();
        return null;
    }

    private bool ResizeAndEncodeWebp(SKBitmap? source, string imagePath, string outputPath, int maxSize, ThumbnailTiming? timing)
    {
        if (source == null || source.Width <= 0 || source.Height <= 0)
        {
            _logger.LogWarning("SkiaSharp failed to decode image: {Path}", imagePath);
            return false;
        }

        long tEnc0 = timing != null ? Stopwatch.GetTimestamp() : 0;

        int targetW = source.Width;
        int targetH = source.Height;
        if (targetW > maxSize || targetH > maxSize)
        {
            double scale = Math.Min((double)maxSize / targetW, (double)maxSize / targetH);
            targetW = Math.Max(1, (int)Math.Round(targetW * scale));
            targetH = Math.Max(1, (int)Math.Round(targetH * scale));
        }

        SKBitmap? resized = null;
        try
        {
            SKBitmap target = source;
            if (targetW != source.Width || targetH != source.Height)
            {
                var resizeInfo = new SKImageInfo(targetW, targetH, source.ColorType, source.AlphaType);
                resized = source.Resize(resizeInfo, ResizeSampling);
                if (resized == null)
                {
                    _logger.LogWarning("SkiaSharp failed to resize image: {Path}", imagePath);
                    return false;
                }
                target = resized;
            }

            using var skImage = SKImage.FromBitmap(target);
            using var encoded = skImage.Encode(SKEncodedImageFormat.Webp, WebpQuality);
            if (encoded == null)
            {
                _logger.LogWarning("SkiaSharp failed to encode WebP thumbnail: {Path}", imagePath);
                return false;
            }

            using var outStream = File.OpenWrite(outputPath);
            encoded.SaveTo(outStream);
            return true;
        }
        finally
        {
            resized?.Dispose();
            if (timing != null) timing.ResizeEncodeTicks += Stopwatch.GetTimestamp() - tEnc0;
        }
    }

    private async Task<bool> GenerateVideoThumbnailAsync(string videoPath, string outputPath, int size, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));

        var psi = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"scale='min({size},iw)':'min({size},ih)':force_original_aspect_ratio=decrease");
        psi.ArgumentList.Add("-c:v");
        psi.ArgumentList.Add("libwebp");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("80");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("webp");
        psi.ArgumentList.Add(outputPath);

        using var proc = Process.Start(psi);
        if (proc == null)
        {
            Logger.Log("Failed to start ffmpeg process.");
            return false;
        }

        var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stderr = await stderrTask;
        if (proc.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            _logger.LogWarning("ffmpeg thumbnail failed (exit={ExitCode}) for {VideoPath}: {Stderr}", proc.ExitCode, videoPath, stderr.Trim());
            return false;
        }

        return true;
    }
}
