using System.Runtime.CompilerServices;
using DiffusionDeck.Common;
using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;
using Microsoft.Extensions.Hosting;
using SkiaSharp;

namespace DiffusionDeck.Web.Tests;

internal static class TestModuleInitializer
{
    public static string TestAppDataDir { get; private set; } = string.Empty;

    [ModuleInitializer]
    internal static void Init()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckWebTests_AppData_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("DIFFUSION_DECK_DATA_DIR", dir);
        TestAppDataDir = dir;
    }
}

[CollectionDefinition("WebServices", DisableParallelization = true)]
public class WebServicesCollection { }

internal static class WebTestHelper
{
    public static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckWebTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void DeleteTempDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
        }
    }

    public static void CleanAppDataFiles()
    {
        var dataDir = AppInfo.DataDir;
        Directory.CreateDirectory(dataDir);
        foreach (var fileName in new[] { "web-config.json", "model-cache.json" })
        {
            var full = Path.Combine(dataDir, fileName);
            if (File.Exists(full))
            {
                File.Delete(full);
            }
        }
    }

    public static async Task<(DataStore Store, string TempDir)> CreateTempDbAsync()
    {
        Logger.Configure(null, _ => { });
        var dir = CreateTempDir();
        var store = new DataStore(Path.Combine(dir, "test.db"));
        await store.Create(() => new object(), _ => { });
        return (store, dir);
    }

    public static byte[] CreateSamplePng(int width, int height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(60, 120, 180, 255));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    public static int SeedImage(DataStore store, int rootId, string dir, string fileName, string? prompt = "test prompt")
    {
        var img = new Image
        {
            RootFolderId = rootId,
            Path = Path.Combine(dir, fileName),
            FileName = fileName,
            Prompt = prompt,
            CreatedDate = DateTime.Now,
            ModifiedDate = DateTime.Now,
            Type = ImageType.Image
        };
        using var db = store.OpenConnection();
        var cache = new Dictionary<string, Folder>();
        store.AddImages(db, [img], [], cache, CancellationToken.None);
        return img.Id;
    }
}

internal sealed class FakeHostApplicationLifetime : IHostApplicationLifetime
{
    private readonly CancellationTokenSource _stoppingCts = new();
    public int StopCallCount { get; private set; }

    public CancellationToken ApplicationStarted => CancellationToken.None;
    public CancellationToken ApplicationStopping => _stoppingCts.Token;
    public CancellationToken ApplicationStopped => CancellationToken.None;

    public void StopApplication()
    {
        StopCallCount++;
        _stoppingCts.Cancel();
    }
}
