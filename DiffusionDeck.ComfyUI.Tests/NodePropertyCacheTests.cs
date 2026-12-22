using System.Text.Json;

namespace DiffusionDeck.ComfyUI.Tests;

public class NodePropertyCacheTests : IDisposable
{
    private readonly string _tempDir;

    public NodePropertyCacheTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckComfyUITests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void GetPropertiesLookup_BeforeLoad_ReturnsEmptyDictionary()
    {
        var cache = new NodePropertyCache();

        Assert.Empty(cache.GetPropertiesLookup());
    }

    [Fact]
    public void Load_ValidJson_PopulatesLookup()
    {
        var path = Path.Combine(_tempDir, "nodes.json");
        File.WriteAllText(path, """{"KSampler":["seed","steps","cfg"],"CLIPTextEncode":["text"]}""");

        var cache = new NodePropertyCache();
        cache.Load(path);

        var lookup = cache.GetPropertiesLookup();
        Assert.Equal(2, lookup.Count);
        Assert.Equal(["seed", "steps", "cfg"], lookup["KSampler"]);
        Assert.Equal(["text"], lookup["CLIPTextEncode"]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    public void Load_EmptyObjectOrNullLiteral_ResultsInEmptyLookup(string json)
    {
        var path = Path.Combine(_tempDir, $"empty_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);

        var cache = new NodePropertyCache();
        cache.Load(path);

        Assert.Empty(cache.GetPropertiesLookup());
    }

    [Fact]
    public void Load_BundledComfyNodesJson_LoadsNonEmptyLookup()
    {
        var bundledPath = Path.Combine(AppContext.BaseDirectory, "comfy-nodes.json");
        Assert.True(File.Exists(bundledPath));

        var cache = new NodePropertyCache();
        cache.Load(bundledPath);

        Assert.NotEmpty(cache.GetPropertiesLookup());
    }

    [Fact]
    public void Load_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "missing.json");
        var cache = new NodePropertyCache();

        Assert.Throws<FileNotFoundException>(() => cache.Load(missing));
    }

    [Fact]
    public void Load_InvalidJson_ThrowsJsonException()
    {
        var path = Path.Combine(_tempDir, "invalid.json");
        File.WriteAllText(path, "{broken json");
        var cache = new NodePropertyCache();

        Assert.ThrowsAny<JsonException>(() => cache.Load(path));
    }
}
