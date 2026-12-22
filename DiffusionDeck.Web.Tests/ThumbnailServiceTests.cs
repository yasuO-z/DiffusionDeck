using DiffusionDeck.Common;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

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

        // Valid PNG -> generates WebP thumbnail, clamped size, hits cache on second call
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
}
