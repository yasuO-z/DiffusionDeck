using DiffusionDeck.Web.Services;

namespace DiffusionDeck.Web.Tests;

public class ComfyExtraModelPathsParserTests : IDisposable
{
    private readonly string _tempDir = WebTestHelper.CreateTempDir();

    public void Dispose() => WebTestHelper.DeleteTempDir(_tempDir);

    [Theory]
    [InlineData("")]
    [InlineData("   \n# just a comment\n   ")]
    public void ParseContent_EmptyOrCommentsOnly_ReturnsEmpty(string yaml)
    {
        Assert.Empty(ComfyExtraModelPathsParser.ParseContent(yaml));
    }

    [Fact]
    public void ParseContent_SupportsFormatsBasePathCommentsQuotesDedupAndExclusions()
    {
        var baseDir = Path.Combine(_tempDir, "models_base");
        var ckptDir = Path.Combine(baseDir, "Stable-diffusion");
        var loraDir = Path.Combine(baseDir, "Lora");
        Directory.CreateDirectory(ckptDir);

        var yaml = $"""
            # Top comment
            a1111:
              base_path: "{baseDir}" # inline comment
              is_default: true
              custom_nodes: custom_nodes
              datasets: datasets
              configs: configs
              checkpoints: |
                Stable-diffusion
                "missing#hash" # comment after quoted value
              loras:
                - 'Lora'
                - Lora
              vae: VAE # single-line entry

            other_section:
              checkpoints:
                - {ckptDir}
            """;

        var entries = ComfyExtraModelPathsParser.ParseContent(yaml);

        Assert.Equal(4, entries.Count);

        var ckpt = entries.Single(e => e.Category == "checkpoints" && e.Path == ckptDir);
        Assert.Equal("a1111", ckpt.Section);
        Assert.True(ckpt.ExistsOnDisk);

        var hashDir = entries.Single(e => e.Category == "checkpoints" && e.Path.EndsWith("missing#hash"));
        Assert.False(hashDir.ExistsOnDisk);

        Assert.Single(entries, e => e.Category == "loras" && e.Path == loraDir);
        Assert.Single(entries, e => e.Category == "vae" && e.Path == Path.Combine(baseDir, "VAE"));

        Assert.DoesNotContain(entries, e => ComfyExtraModelPathsParser.NonModelCategories.Contains(e.Category));
    }

    [Fact]
    public void ParseContent_RelativeBasePathUsesFallback_AndExpandsHome()
    {
        var yaml = """
            sec:
              base_path: sub
              checkpoints: ckpts
            home_sec:
              loras: ~/my_loras
            """;

        var entries = ComfyExtraModelPathsParser.ParseContent(yaml, _tempDir);

        Assert.Contains(entries, e => e.Path == Path.Combine(_tempDir, "sub", "ckpts"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            Assert.Contains(entries, e => e.Path == Path.Combine(home, "my_loras"));
        }
    }

    [Fact]
    public void ParseFile_ReadsFileAndResolvesRelativeToYamlDirectory()
    {
        var yamlPath = Path.Combine(_tempDir, "extra_model_paths.yaml");
        var relDir = Path.Combine(_tempDir, "rel_ckpts");
        Directory.CreateDirectory(relDir);

        File.WriteAllText(yamlPath, """
            local:
              checkpoints: rel_ckpts
            """);

        var entries = ComfyExtraModelPathsParser.ParseFile(yamlPath);

        Assert.Single(entries);
        Assert.Equal(relDir, entries[0].Path);
        Assert.True(entries[0].ExistsOnDisk);
    }

    [Fact]
    public void ParseFile_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "nope.yaml");

        Assert.Throws<FileNotFoundException>(() => ComfyExtraModelPathsParser.ParseFile(missing));
    }
}
