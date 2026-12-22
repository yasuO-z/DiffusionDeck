using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class SemanticVersionHelperTests : IDisposable
{
    private readonly string _tempDir;

    public SemanticVersionHelperTests()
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
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("  v2.4.1 \r\n", 2, 4, 1)]
    public void GetLocalVersion_ValidVersionFile_ReturnsParsedVersion(
        string content, int major, int minor, int build)
    {
        File.WriteAllText(Path.Combine(_tempDir, "version.txt"), content);

        var version = SemanticVersionHelper.GetLocalVersion(_tempDir);

        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Fact]
    public void GetLocalVersion_MissingVersionFile_ReturnsDefaultVersion()
    {
        var version = SemanticVersionHelper.GetLocalVersion(_tempDir);

        Assert.Equal(0, version.Major);
        Assert.Equal(0, version.Minor);
        Assert.Equal(0, version.Build);
    }

    [Fact]
    public void GetLocalVersion_NonExistentDirectory_ReturnsDefaultVersion()
    {
        var missingDir = Path.Combine(_tempDir, "does-not-exist");

        var version = SemanticVersionHelper.GetLocalVersion(missingDir);

        Assert.Equal(0, version.Major);
        Assert.Equal(0, version.Minor);
        Assert.Equal(0, version.Build);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n")]
    [InlineData("not-a-version")]
    public void GetLocalVersion_InvalidOrEmptyVersionFile_ReturnsDefaultVersion(string content)
    {
        File.WriteAllText(Path.Combine(_tempDir, "version.txt"), content);

        var version = SemanticVersionHelper.GetLocalVersion(_tempDir);

        Assert.Equal(0, version.Major);
        Assert.Equal(0, version.Minor);
        Assert.Equal(0, version.Build);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetLocalVersion_NullOrWhitespacePath_FallsBackToBaseDirectory(string? path)
    {
        var version = SemanticVersionHelper.GetLocalVersion(path);

        Assert.NotNull(version);
    }
}
