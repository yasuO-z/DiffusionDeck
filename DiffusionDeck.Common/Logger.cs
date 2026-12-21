using System;
using System.IO;
using System.Threading;

namespace DiffusionDeck.Common;

public static class Logger
{
    private static readonly Lock _lock = new();
    private static string? _overrideLogPath;
    private static Action<string>? _externalSink;

    public static string CurrentLogPath => _overrideLogPath ?? AppInfo.LogPath;

    public static void Configure(string? logPath, Action<string>? externalSink = null)
    {
        lock (_lock)
        {
            _overrideLogPath = logPath;
            _externalSink = externalSink;
        }
    }

    public static void Log(string message)
    {
        WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [CORE] {message}");
    }

    public static void Log(Exception exception)
    {
        WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [CORE][ERR] {exception}");
    }

    private static void WriteLine(string line)
    {
        Action<string>? sink;
        lock (_lock)
        {
            sink = _externalSink;
            if (sink == null)
            {
                var logPath = CurrentLogPath;
                var dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.AppendAllText(logPath, line + Environment.NewLine);
            }
        }

        sink?.Invoke(line);
    }
}