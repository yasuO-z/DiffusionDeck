using DiffusionDeck.Common;
using SkiaSharp;

namespace DiffusionDeck.IO.Tests;

[Collection("Logger")]
public class MetadataReadFromFileTests : IDisposable
{
    private readonly string _tempDir = TestHelpers.CreateTempDir();

    public MetadataReadFromFileTests()
    {
        Logger.Configure(null, _ => { });
    }

    public void Dispose()
    {
        Logger.Configure(null, null);
        TestHelpers.DeleteTempDir(_tempDir);
    }

    [Fact]
    public void GetImageSize_RealImagesAndInvalidStream()
    {
        var png = ImageFactory.CreateImage(64, 48, SKEncodedImageFormat.Png);
        using (var ms = new MemoryStream(png))
            Assert.Equal((64, 48), Metadata.GetImageSize(ms));

        var jpg = ImageFactory.CreateImage(32, 24, SKEncodedImageFormat.Jpeg);
        using (var ms = new MemoryStream(jpg))
            Assert.Equal((32, 24), Metadata.GetImageSize(ms));

        var webp = ImageFactory.CreateImage(40, 30, SKEncodedImageFormat.Webp);
        using (var ms = new MemoryStream(webp))
            Assert.Equal((40, 30), Metadata.GetImageSize(ms));

        using (var empty = new MemoryStream([]))
            Assert.Equal((0, 0), Metadata.GetImageSize(empty));

        using (var garbage = new MemoryStream([1, 2, 3, 4]))
            Assert.Equal((0, 0), Metadata.GetImageSize(garbage));
    }

    [Fact]
    public void GetDirectoryTextFileCache_CachesPerDirectoryUntilCleared()
    {
        var dir = Path.Combine(_tempDir, "cache_test");
        Directory.CreateDirectory(dir);
        var f1 = Path.Combine(dir, "one.txt");
        File.WriteAllText(f1, "1");

        var first = Metadata.GetDirectoryTextFileCache(dir);
        Assert.Single(first);
        Assert.Contains(f1, first);

        var f2 = Path.Combine(dir, "two.txt");
        File.WriteAllText(f2, "2");

        // Still cached without re-enumerating disk
        var cached = Metadata.GetDirectoryTextFileCache(dir);
        Assert.Single(cached);
        Assert.Contains(f1, cached);

        // After clearing cache, newly added file is discovered
        Metadata.ClearDirectoryTextFileCache();
        var refreshed = Metadata.GetDirectoryTextFileCache(dir);
        Assert.Equal(2, refreshed.Count);
        Assert.Contains(f1, refreshed);
        Assert.Contains(f2, refreshed);
    }

    [Fact]
    public void ReadFromFile_PngWithA1111Metadata_PopulatesFieldsAndTiming()
    {
        var path = Path.Combine(_tempDir, "meta.png");
        var bytes = new PngBuilder(512, 768)
            .AddText("parameters", "mountain sunrise\nSteps: 20, Sampler: Euler, CFG scale: 7, Seed: 123, Size: 512x768")
            .Build();
        File.WriteAllBytes(path, bytes);
        var timing = new MetadataReadTiming();

        var fp = Metadata.ReadFromFile(path, TestHelpers.CreateParser(), timing);

        Assert.NotNull(fp);
        Assert.False(fp.HasError);
        Assert.False(fp.NoMetadata);
        Assert.Equal(path, fp.Path);
        Assert.Equal(ImageType.Image, fp.Type);
        Assert.Equal(bytes.Length, fp.FileSize);
        Assert.Equal(512, fp.Width);
        Assert.Equal(768, fp.Height);
        Assert.Contains("mountain sunrise", fp.Prompt);
        Assert.Equal("PNG", timing.FileType);
        Assert.Equal("A1111", timing.DetectedFormat);
    }

    [Fact]
    public void ReadFromFile_PlainPng_SetsNoMetadataHashAndDimensions()
    {
        var path = Path.Combine(_tempDir, "plain.png");
        File.WriteAllBytes(path, ImageFactory.CreateImage(48, 36, SKEncodedImageFormat.Png));

        var fp = Metadata.ReadFromFile(path, TestHelpers.CreateParser());

        Assert.NotNull(fp);
        Assert.True(fp.NoMetadata);
        Assert.Equal(48, fp.Width);
        Assert.Equal(36, fp.Height);
        Assert.NotNull(fp.Hash);
        Assert.Equal(32, fp.Hash.Length);
    }

    [Fact]
    public void ReadFromFile_StealthPng_ExtractsMetadataAndRecordsTiming()
    {
        var path = Path.Combine(_tempDir, "stealth.png");
        File.WriteAllBytes(path, ImageFactory.CreateStealthPng("stealth forest\nSteps: 14, Sampler: Euler, CFG scale: 6, Seed: 77", alphaMode: true, compress: false));
        var timing = new MetadataReadTiming();

        var fp = Metadata.ReadFromFile(path, TestHelpers.CreateParser(), timing);

        Assert.NotNull(fp);
        Assert.False(fp.NoMetadata);
        Assert.Contains("stealth forest", fp.Prompt);
        Assert.Equal(14, fp.Steps);
        Assert.True(timing.StealthPngInvoked);
        Assert.Equal("StealthPng", timing.DetectedFormat);
    }

    [Fact]
    public void ReadFromFile_SidecarTxtA1111AndStableDiffusion_UsesTxtFallback()
    {
        var a111Img = Path.Combine(_tempDir, "side_a111.png");
        File.WriteAllBytes(a111Img, ImageFactory.CreateImage(20, 20, SKEncodedImageFormat.Png));
        File.WriteAllText(Path.Combine(_tempDir, "side_a111.txt"), "txt prompt\nSteps: 18, Sampler: Euler, CFG scale: 7, Seed: 9");
        var timing = new MetadataReadTiming();

        var fpA111 = Metadata.ReadFromFile(a111Img, TestHelpers.CreateParser(), timing);
        Assert.NotNull(fpA111);
        Assert.Contains("txt prompt", fpA111.Prompt);
        Assert.Equal(18, fpA111.Steps);
        Assert.Equal("TxtFallback", timing.DetectedFormat);

        var sdImg = Path.Combine(_tempDir, "side_sd.png");
        File.WriteAllBytes(sdImg, ImageFactory.CreateImage(20, 20, SKEncodedImageFormat.Png));
        File.WriteAllText(
            Path.Combine(_tempDir, "side_sd.txt"),
            "sd prompt\nNegative prompt: sd neg\nWidth: 640\nHeight: 480\nSeed: 555\nSteps: 22\nGuidance Scale: 8.5");

        var fpSd = Metadata.ReadFromFile(sdImg, TestHelpers.CreateParser());
        Assert.NotNull(fpSd);
        Assert.Contains("sd prompt", fpSd.Prompt);
        Assert.Contains("sd neg", fpSd.NegativePrompt);
        // PNG IHDR dimensions (20x20) take precedence over sidecar text Width/Height.
        Assert.Equal(20, fpSd.Width);
        Assert.Equal(20, fpSd.Height);
        Assert.Equal(555L, fpSd.Seed);
        Assert.Equal(22, fpSd.Steps);
        Assert.Equal(8.5m, fpSd.CFGScale);
    }

    [Fact]
    public void ReadFromFile_PrefixMatchedTxt_UsesDirectoryCache()
    {
        var sub = Path.Combine(_tempDir, "prefix_dir");
        Directory.CreateDirectory(sub);
        var img = Path.Combine(sub, "sample_01.png");
        File.WriteAllBytes(img, ImageFactory.CreateImage(16, 16, SKEncodedImageFormat.Png));
        File.WriteAllText(Path.Combine(sub, "sample.txt"), "prefix prompt\nSteps: 13, Sampler: Euler, CFG scale: 7, Seed: 4");

        var fp = Metadata.ReadFromFile(img, TestHelpers.CreateParser());

        Assert.NotNull(fp);
        Assert.Contains("prefix prompt", fp.Prompt);
        Assert.Equal(13, fp.Steps);
    }

    [Fact]
    public void ReadFromFile_PlainJpegAndWebp_UsesGetImageSize()
    {
        var jpg = Path.Combine(_tempDir, "plain.jpg");
        File.WriteAllBytes(jpg, ImageFactory.CreateImage(32, 24, SKEncodedImageFormat.Jpeg));
        var tJpg = new MetadataReadTiming();

        var fpJpg = Metadata.ReadFromFile(jpg, TestHelpers.CreateParser(), tJpg);
        Assert.NotNull(fpJpg);
        Assert.True(fpJpg.NoMetadata);
        Assert.Equal(32, fpJpg.Width);
        Assert.Equal(24, fpJpg.Height);
        Assert.True(tJpg.ImageSizeInvoked);

        var webp = Path.Combine(_tempDir, "plain.webp");
        File.WriteAllBytes(webp, ImageFactory.CreateImage(40, 30, SKEncodedImageFormat.Webp));
        var tWebp = new MetadataReadTiming();

        var fpWebp = Metadata.ReadFromFile(webp, TestHelpers.CreateParser(), tWebp);
        Assert.NotNull(fpWebp);
        Assert.True(fpWebp.NoMetadata);
        Assert.Equal(40, fpWebp.Width);
        Assert.Equal(30, fpWebp.Height);
        Assert.True(tWebp.ImageSizeInvoked);
    }

    [Fact]
    public void ReadFromFile_UnknownBinaryFile_ReturnsNoMetadataWithHash()
    {
        var bin = Path.Combine(_tempDir, "unknown.bin");
        File.WriteAllBytes(bin, [0x01, 0x02, 0x03, 0x04, 0x05]);

        var fp = Metadata.ReadFromFile(bin, TestHelpers.CreateParser());

        Assert.NotNull(fp);
        Assert.True(fp.NoMetadata);
        Assert.Equal(0, fp.Width);
        Assert.Equal(0, fp.Height);
        Assert.NotNull(fp.Hash);
        Assert.Equal(32, fp.Hash.Length);
    }

    [Fact]
    public void ReadFromFileInternal_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "does_not_exist.png");

        Assert.Throws<FileNotFoundException>(() =>
            Metadata.ReadFromFileInternal(missing, TestHelpers.CreateParser()));
    }

    [Fact]
    public void ReadFromFile_EmptyPath_SetsHasErrorWithoutThrowingOrRetrying()
    {
        var timing = new MetadataReadTiming();
        var fp = Metadata.ReadFromFile(string.Empty, TestHelpers.CreateParser(), timing);

        Assert.NotNull(fp);
        Assert.True(fp.HasError);
        Assert.False(string.IsNullOrEmpty(fp.ErrorMessage));
        Assert.Equal(0, fp.FileSize);
        Assert.Equal(0, timing.RetryCount);
    }

    [Fact]
    public void ReadFromFile_DirectoryPath_SetsHasErrorWithoutRetrying()
    {
        var timing = new MetadataReadTiming();
        var fp = Metadata.ReadFromFile(_tempDir, TestHelpers.CreateParser(), timing);

        Assert.NotNull(fp);
        Assert.True(fp.HasError);
        Assert.False(string.IsNullOrEmpty(fp.ErrorMessage));
        Assert.Equal(0, timing.RetryCount);
    }
}
