using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

[CollectionDefinition("Logger", DisableParallelization = true)]
public class LoggerCollection { }

[Collection("Logger")]
public class LoggerTests : IDisposable
{
    private readonly string _tempDir;

    public LoggerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckCommonTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        Logger.Configure(null, null);
    }

    public void Dispose()
    {
        Logger.Configure(null, null);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CurrentLogPath_DefaultsToAppInfoLogPathAndReflectsOverride()
    {
        Assert.Equal(AppInfo.LogPath, Logger.CurrentLogPath);

        var overridePath = Path.Combine(_tempDir, "custom.log");
        Logger.Configure(overridePath);

        Assert.Equal(overridePath, Logger.CurrentLogPath);
    }

    [Fact]
    public void Log_WithExternalSink_InvokesSinkAndDoesNotWriteFile()
    {
        var logFile = Path.Combine(_tempDir, "should-not-exist.log");
        var lines = new List<string>();
        Logger.Configure(logFile, lines.Add);

        Logger.Log("hello message");
        Logger.Log(new InvalidOperationException("boom"));
        Logger.Log(string.Empty);
        Logger.Log((string)null!);

        Assert.False(File.Exists(logFile));
        Assert.Equal(4, lines.Count);
        Assert.Contains("[CORE] hello message", lines[0]);
        Assert.Contains("[CORE][ERR]", lines[1]);
        Assert.Contains(nameof(InvalidOperationException), lines[1]);
        Assert.Contains("boom", lines[1]);
        Assert.Contains("[CORE] ", lines[2]);
        Assert.Contains("[CORE] ", lines[3]);
    }

    [Fact]
    public void Log_FileMode_CreatesNestedDirectoryAndAppendsLines()
    {
        var logFile = Path.Combine(_tempDir, "logs", "nested", "app.log");
        Logger.Configure(logFile, externalSink: null);

        Logger.Log("line one");
        Logger.Log(new ArgumentException("bad arg"));

        Assert.True(File.Exists(logFile));
        var content = File.ReadAllLines(logFile);
        Assert.Equal(2, content.Length);
        Assert.Contains("[CORE] line one", content[0]);
        Assert.Contains("[CORE][ERR]", content[1]);
        Assert.Contains("bad arg", content[1]);
    }

    [Fact]
    public void Log_FileMode_ConcurrentWrites_WritesAllLines()
    {
        var logFile = Path.Combine(_tempDir, "concurrent.log");
        Logger.Configure(logFile, externalSink: null);

        const int count = 20;
        Parallel.For(0, count, i => Logger.Log($"msg-{i}"));

        var lines = File.ReadAllLines(logFile);
        Assert.Equal(count, lines.Length);
    }
}
