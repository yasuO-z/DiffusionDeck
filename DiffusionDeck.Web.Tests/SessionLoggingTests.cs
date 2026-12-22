using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging;

namespace DiffusionDeck.Web.Tests;

public class SessionLoggingTests : IDisposable
{
    private readonly string _tempDir = WebTestHelper.CreateTempDir();

    public void Dispose() => WebTestHelper.DeleteTempDir(_tempDir);

    [Fact]
    public void SessionLogWriter_CreatesFileWritesLinesAndHandlesDispose()
    {
        var logDir = Path.Combine(_tempDir, "logs");
        string logPath;

        using (var writer = new SessionLogWriter(logDir, consoleEnabled: false, debugEnabled: false))
        {
            logPath = writer.LogFilePath;
            Assert.True(File.Exists(logPath));
            writer.WriteLine("first line");
            writer.Dispose();
            writer.Dispose(); // safe double dispose
            writer.WriteLine("after dispose ignored");
        }

        var lines = File.ReadAllLines(logPath);
        Assert.Equal(["first line"], lines);
    }

    [Fact]
    public void SessionLoggerProvider_FiltersLevelsByCategoryAndDebugFlag()
    {
        var logDir = Path.Combine(_tempDir, "logs_non_debug");
        using var writer = new SessionLogWriter(logDir, consoleEnabled: false, debugEnabled: false);
        using var provider = new SessionLoggerProvider(writer);

        var appLogger = provider.CreateLogger("DiffusionDeck.Web.Services.ScanService");
        var fwLogger = provider.CreateLogger("Microsoft.AspNetCore.Hosting");

        Assert.False(appLogger.IsEnabled(LogLevel.None));
        Assert.False(appLogger.IsEnabled(LogLevel.Debug));
        Assert.True(appLogger.IsEnabled(LogLevel.Information));
        Assert.False(fwLogger.IsEnabled(LogLevel.Information));
        Assert.True(fwLogger.IsEnabled(LogLevel.Warning));

        appLogger.LogDebug("skip debug");
        appLogger.LogInformation("hello info");
        appLogger.LogError(new InvalidOperationException("boom"), "failed op");
        appLogger.LogInformation(""); // empty message skipped

        writer.Dispose();
        var content = File.ReadAllText(writer.LogFilePath);

        Assert.DoesNotContain("skip debug", content);
        Assert.Contains("[INF] [ScanService] hello info", content);
        Assert.Contains("[ERR] [ScanService] failed op", content);
        Assert.Contains("InvalidOperationException: boom", content);
    }

    [Fact]
    public void SessionLoggerProvider_DebugEnabled_LogsAppDebugAndFrameworkInfo()
    {
        var logDir = Path.Combine(_tempDir, "logs_debug");
        using var writer = new SessionLogWriter(logDir, consoleEnabled: false, debugEnabled: true);
        using var provider = new SessionLoggerProvider(writer);

        var appLogger = provider.CreateLogger("DiffusionDeck.Web.MyService");
        var fwLogger = provider.CreateLogger("System.Net.Http.HttpClient");

        Assert.True(appLogger.IsEnabled(LogLevel.Debug));
        Assert.True(fwLogger.IsEnabled(LogLevel.Information));

        appLogger.LogDebug("debug msg");
        fwLogger.LogInformation("fw info");
        writer.Dispose();

        var content = File.ReadAllText(writer.LogFilePath);
        Assert.Contains("[DBG] [MyService] debug msg", content);
        Assert.Contains("[INF] [HttpClient] fw info", content);
    }
}
