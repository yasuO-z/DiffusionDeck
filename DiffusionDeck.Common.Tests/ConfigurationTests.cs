using System.Text.Json;
using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class ConfigurationTests : IDisposable
{
    private readonly string _tempDir;

    private class SampleConfig
    {
        public string? Name { get; set; }
        public int Count { get; set; }
        public double Score { get; set; }
    }

    public ConfigurationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckCommonTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Constructor_SetsPortableProperty(bool portable)
    {
        var path = Path.Combine(_tempDir, "config.json");
        var config = new Configuration<SampleConfig>(path, portable);

        Assert.Equal(portable, config.Portable);
    }

    [Fact]
    public void Exists_ReflectsFilePresence()
    {
        var path = Path.Combine(_tempDir, "config.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        Assert.False(config.Exists());

        config.Save(new SampleConfig { Name = "test", Count = 1, Score = 2.5 });

        Assert.True(config.Exists());
    }

    [Fact]
    public void SaveAndLoad_CreatesNestedDirectoryAndRoundTripsIndentedJson()
    {
        var path = Path.Combine(_tempDir, "nested", "dir", "config.json");
        var config = new Configuration<SampleConfig>(path, portable: true);
        var original = new SampleConfig { Name = "alpha", Count = 42, Score = 3.14 };

        config.Save(original);
        var raw = File.ReadAllText(path);
        Assert.Contains(Environment.NewLine, raw);

        config.Load(out var loaded);
        Assert.NotNull(loaded);
        Assert.Equal("alpha", loaded.Name);
        Assert.Equal(42, loaded.Count);
        Assert.Equal(3.14, loaded.Score);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void SaveAndLoad_NamedFloatingPointLiterals_RoundTrip(double score)
    {
        var path = Path.Combine(_tempDir, $"fp_{Guid.NewGuid():N}.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        config.Save(new SampleConfig { Name = "special", Count = 0, Score = score });
        config.Load(out var loaded);

        Assert.NotNull(loaded);
        Assert.Equal(score, loaded.Score);
    }

    [Fact]
    public void Save_ExistingFile_OverwritesContent()
    {
        var path = Path.Combine(_tempDir, "config.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        config.Save(new SampleConfig { Name = "first", Count = 1, Score = 1.0 });
        config.Save(new SampleConfig { Name = "second", Count = 2, Score = 2.0 });

        config.Load(out var loaded);
        Assert.NotNull(loaded);
        Assert.Equal("second", loaded.Name);
        Assert.Equal(2, loaded.Count);
    }

    [Fact]
    public void Load_MissingFile_ThrowsFileNotFoundException()
    {
        var path = Path.Combine(_tempDir, "missing.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        Assert.Throws<FileNotFoundException>(() => config.Load(out _));
    }

    [Fact]
    public void Load_MissingDirectory_ThrowsDirectoryNotFoundException()
    {
        var path = Path.Combine(_tempDir, "missing-dir", "config.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        Assert.Throws<DirectoryNotFoundException>(() => config.Load(out _));
    }

    [Fact]
    public void Load_InvalidJson_ThrowsJsonException()
    {
        var path = Path.Combine(_tempDir, "invalid.json");
        File.WriteAllText(path, "{ not valid json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        Assert.Throws<JsonException>(() => config.Load(out _));
    }

    [Fact]
    public void Load_NullJsonLiteral_SetsNullObject()
    {
        var path = Path.Combine(_tempDir, "null.json");
        File.WriteAllText(path, "null");
        var config = new Configuration<SampleConfig>(path, portable: false);

        config.Load(out var loaded);

        Assert.Null(loaded);
    }

    [Fact]
    public void TryLoad_ValidJson_ReturnsTrueAndObject()
    {
        var path = Path.Combine(_tempDir, "valid.json");
        var config = new Configuration<SampleConfig>(path, portable: false);
        config.Save(new SampleConfig { Name = "ok", Count = 7, Score = 1.5 });

        var result = config.TryLoad(out var loaded);

        Assert.True(result);
        Assert.NotNull(loaded);
        Assert.Equal("ok", loaded.Name);
        Assert.Equal(7, loaded.Count);
        Assert.Equal(1.5, loaded.Score);
    }

    [Fact]
    public void TryLoad_MissingFile_ReturnsFalseAndNull()
    {
        var path = Path.Combine(_tempDir, "missing.json");
        var config = new Configuration<SampleConfig>(path, portable: false);

        var result = config.TryLoad(out var loaded);

        Assert.False(result);
        Assert.Null(loaded);
    }

    [Fact]
    public void TryLoad_InvalidJson_ReturnsFalseAndNull()
    {
        var path = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(path, "<<<corrupt>>>");
        var config = new Configuration<SampleConfig>(path, portable: false);

        var result = config.TryLoad(out var loaded);

        Assert.False(result);
        Assert.Null(loaded);
    }

    [Fact]
    public void TryLoad_NamedFloatingPointLiteralNaN_ReturnsTrueAndValue()
    {
        var path = Path.Combine(_tempDir, "nan.json");
        var config = new Configuration<SampleConfig>(path, portable: false);
        config.Save(new SampleConfig { Name = "nan", Count = 1, Score = double.NaN });

        var result = config.TryLoad(out var loaded);

        Assert.True(result);
        Assert.NotNull(loaded);
        Assert.True(double.IsNaN(loaded.Score));
    }
}
