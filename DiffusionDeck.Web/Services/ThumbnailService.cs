using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DiffusionDeck.Common;
using SkiaSharp;

namespace DiffusionDeck.Web.Services;

public class ThumbnailService
{
    private readonly string _cacheRoot;
    private readonly SemaphoreSlim _throttler;
    private readonly ILogger<ThumbnailService> _logger;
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
        _throttler = new SemaphoreSlim(Math.Max(2, Environment.ProcessorCount / 2));
        _logger.LogInformation("Thumbnail cache directory: {CacheRoot}", _cacheRoot);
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
        if (!File.Exists(imagePath))
        {
            return null;
        }

        size = Math.Clamp(size, 96, 640);
        var lastWriteTicks = File.GetLastWriteTimeUtc(imagePath).Ticks;
        var keyBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{imagePath}|{lastWriteTicks}|{size}"));
        var key = Convert.ToHexString(keyBytes).ToLowerInvariant();

        var bucketDir = Path.Combine(_cacheRoot, key[..2]);
        var cachePath = Path.Combine(bucketDir, $"{key}.webp");

        if (File.Exists(cachePath))
        {
            _logger.LogDebug("Thumbnail cache hit: {Path} (size={Size})", imagePath, size);
            return cachePath;
        }

        var sw = Stopwatch.StartNew();
        await _throttler.WaitAsync(cancellationToken);
        string? tempPath = null;
        try
        {
            if (File.Exists(cachePath))
            {
                return cachePath;
            }

            Directory.CreateDirectory(bucketDir);
            tempPath = cachePath + $".{Guid.NewGuid():N}.tmp";

            var isVideo = mediaType == ImageType.Video || VideoExtensions.Contains(Path.GetExtension(imagePath));
            if (isVideo)
            {
                var ok = await GenerateVideoThumbnailAsync(imagePath, tempPath, size, cancellationToken);
                if (!ok)
                {
                    return null;
                }
            }
            else
            {
                var ok = GenerateImageThumbnail(imagePath, tempPath, size);
                if (!ok)
                {
                    return null;
                }
            }

            File.Move(tempPath, cachePath, overwrite: true);
            tempPath = null;
            sw.Stop();
            _logger.LogDebug("Generated {Kind} thumbnail for {Path} (size={Size}) in {ElapsedMs}ms",
                isVideo ? "video" : "image", imagePath, size, sw.ElapsedMilliseconds);
            return cachePath;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Thumbnail generation failed for {Path}", imagePath);
            return null;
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

    private bool GenerateImageThumbnail(string imagePath, string outputPath, int maxSize)
    {
        using var source = SKBitmap.Decode(imagePath);
        if (source == null || source.Width <= 0 || source.Height <= 0)
        {
            _logger.LogWarning("SkiaSharp failed to decode image: {Path}", imagePath);
            return false;
        }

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
