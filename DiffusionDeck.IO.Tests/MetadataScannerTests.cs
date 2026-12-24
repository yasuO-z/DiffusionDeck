using SkiaSharp;

namespace DiffusionDeck.IO.Tests;

public class MetadataScannerTests : IDisposable
{
    private readonly string _tempDir = TestHelpers.CreateTempDir();
    private readonly string _subDir;
    private readonly string _excludedDir;

    public MetadataScannerTests()
    {
        _subDir = Path.Combine(_tempDir, "sub");
        _excludedDir = Path.Combine(_tempDir, "excluded");
        Directory.CreateDirectory(_subDir);
        Directory.CreateDirectory(_excludedDir);

        File.WriteAllText(Path.Combine(_tempDir, "a.png"), "x");
        File.WriteAllText(Path.Combine(_tempDir, "b.PNG"), "x");
        File.WriteAllText(Path.Combine(_tempDir, "c.jpg"), "x");
        File.WriteAllText(Path.Combine(_tempDir, "d.txt"), "x");
        File.WriteAllText(Path.Combine(_subDir, "e.webp"), "x");
        File.WriteAllText(Path.Combine(_subDir, "f.png"), "x");
        File.WriteAllText(Path.Combine(_excludedDir, "g.png"), "x");
    }

    public void Dispose() => TestHelpers.DeleteTempDir(_tempDir);

    [Fact]
    public void GetFiles_NonExistentDirectory_ReturnsEmpty()
    {
        var files = MetadataScanner.GetFiles(
            Path.Combine(_tempDir, "nope"), ".png", recursive: true, [], CancellationToken.None);

        Assert.Empty(files);
    }

    [Fact]
    public void GetFiles_EmptyExtensions_ReturnsEmpty()
    {
        var files = MetadataScanner.GetFiles(_tempDir, " , ; ", recursive: true, [], CancellationToken.None);

        Assert.Empty(files);
    }

    [Fact]
    public void GetFiles_MultipleExtensionsNonRecursive_MatchesCaseInsensitively()
    {
        var files = MetadataScanner.GetFiles(
            _tempDir, ".png, .jpg ; .webp", recursive: false, [], CancellationToken.None).ToList();

        Assert.Equal(3, files.Count);
        Assert.Contains(Path.Combine(_tempDir, "a.png"), files);
        Assert.Contains(Path.Combine(_tempDir, "b.PNG"), files);
        Assert.Contains(Path.Combine(_tempDir, "c.jpg"), files);
    }

    [Fact]
    public void GetFiles_RecursiveWithExcludePaths_SkipsExcludedDirectoryFiles()
    {
        var excludes = new HashSet<string> { _excludedDir };
        var files = MetadataScanner.GetFiles(
            _tempDir, ".png,.webp", recursive: true, excludes, CancellationToken.None).ToList();

        Assert.Equal(4, files.Count);
        Assert.DoesNotContain(Path.Combine(_excludedDir, "g.png"), files);
        Assert.Contains(Path.Combine(_subDir, "e.webp"), files);
        Assert.Contains(Path.Combine(_subDir, "f.png"), files);
    }

    [Fact]
    public void GetFiles_ExcludeRootStillRecursesWhenRecursiveTrue()
    {
        var excludes = new HashSet<string> { _tempDir };
        var files = MetadataScanner.GetFiles(
            _tempDir, ".png", recursive: true, excludes, CancellationToken.None).ToList();

        Assert.DoesNotContain(Path.Combine(_tempDir, "a.png"), files);
        Assert.Contains(Path.Combine(_subDir, "f.png"), files);
    }

    [Fact]
    public void GetFiles_CanceledToken_ReturnsEmpty()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var files = MetadataScanner.GetFiles(_tempDir, ".png", recursive: true, [], cts.Token).ToList();

        Assert.Empty(files);
    }

    [Fact]
    public void GetFiles_WithIgnoreFiles_ExcludesIgnoredAndAllowsNull()
    {
        var ignore = new HashSet<string> { Path.Combine(_tempDir, "a.png") };

        var filtered = MetadataScanner.GetFiles(
            _tempDir, ".png", ignore, recursive: false, [], CancellationToken.None).ToList();
        Assert.Single(filtered);
        Assert.Equal(Path.Combine(_tempDir, "b.PNG"), filtered[0]);

        var unfiltered = MetadataScanner.GetFiles(
            _tempDir, ".png", ignoreFiles: null, recursive: false, [], CancellationToken.None).ToList();
        Assert.Equal(2, unfiltered.Count);
    }

    [Fact]
    public void GetFiles_WithIgnoreFilesAndCanceledToken_ReturnsEmpty()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var files = MetadataScanner.GetFiles(
            _tempDir, ".png", new HashSet<string>(), recursive: true, [], cts.Token).ToList();

        Assert.Empty(files);
    }

    [Fact]
    public void Scan_EmptySequence_ReturnsEmpty()
    {
        var results = MetadataScanner.Scan([], TestHelpers.CreateParser()).ToList();

        Assert.Empty(results);
    }

    [Fact]
    public void Scan_ValidPngFiles_ReturnsFileParametersForEach()
    {
        var withMeta = Path.Combine(_tempDir, "meta.png");
        var plain = Path.Combine(_tempDir, "plain.png");

        File.WriteAllBytes(withMeta, new PngBuilder(32, 32)
            .AddText("parameters", "a cute cat\nSteps: 20, Sampler: Euler, CFG scale: 7, Seed: 123, Size: 32x32")
            .Build());
        File.WriteAllBytes(plain, ImageFactory.CreateImage(24, 16, SKEncodedImageFormat.Png));

        var results = MetadataScanner.Scan([withMeta, plain], TestHelpers.CreateParser()).ToList();

        Assert.Equal(2, results.Count);
        Assert.False(results[0].NoMetadata);
        Assert.Contains("a cute cat", results[0].Prompt);
        Assert.True(results[1].NoMetadata);
        Assert.Equal(24, results[1].Width);
        Assert.Equal(16, results[1].Height);
    }

    [Fact]
    public void GetFiles_DuplicateAndDotlessExtensions_ReturnsUniquePaths()
    {
        var files = MetadataScanner.GetFiles(
            _tempDir, ".png, PNG, png, .jpg", recursive: false, [], CancellationToken.None).ToList();

        Assert.Equal(3, files.Count);
        Assert.Equal(files.Count, files.Distinct(StringComparer.Ordinal).Count());
    }
}
