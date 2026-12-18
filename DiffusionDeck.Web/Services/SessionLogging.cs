using System.Text;

namespace DiffusionDeck.Web.Services;

public sealed class SessionLogWriter : IDisposable
{
    private readonly object _lock = new();
    private readonly StreamWriter _writer;
    private bool _disposed;

    public string LogDirectory { get; }
    public string LogFilePath { get; }
    public bool ConsoleEnabled { get; }
    public bool DebugEnabled { get; }

    public SessionLogWriter(string logDirectory, bool consoleEnabled, bool debugEnabled)
    {
        LogDirectory = logDirectory;
        ConsoleEnabled = consoleEnabled;
        DebugEnabled = debugEnabled;

        Directory.CreateDirectory(logDirectory);

        var fileName = $"diffusiondeck-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log";
        LogFilePath = Path.Combine(logDirectory, fileName);

        var fs = new FileStream(LogFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
    }

    public void WriteLine(string line)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _writer.WriteLine(line);
            if (ConsoleEnabled)
            {
                Console.WriteLine(line);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Flush();
            _writer.Dispose();
        }
    }
}

public sealed class SessionLoggerProvider : ILoggerProvider
{
    private readonly SessionLogWriter _writer;

    public SessionLoggerProvider(SessionLogWriter writer)
    {
        _writer = writer;
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new SessionLogger(categoryName, _writer);
    }

    public void Dispose()
    {
        // Writer lifetime is managed by DI/Program shutdown
    }

    private sealed class SessionLogger : ILogger
    {
        private readonly string _shortCategory;
        private readonly bool _isFrameworkCategory;
        private readonly SessionLogWriter _writer;

        public SessionLogger(string categoryName, SessionLogWriter writer)
        {
            _writer = writer;
            _isFrameworkCategory = categoryName.StartsWith("Microsoft.", StringComparison.Ordinal)
                                   || categoryName.StartsWith("System.", StringComparison.Ordinal);
            var lastDot = categoryName.LastIndexOf('.');
            _shortCategory = lastDot >= 0 && lastDot < categoryName.Length - 1
                ? categoryName[(lastDot + 1)..]
                : categoryName;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            if (logLevel == LogLevel.None) return false;

            if (_isFrameworkCategory)
            {
                return _writer.DebugEnabled
                    ? logLevel >= LogLevel.Information
                    : logLevel >= LogLevel.Warning;
            }

            return _writer.DebugEnabled
                ? logLevel >= LogLevel.Debug
                : logLevel >= LogLevel.Information;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            var message = formatter(state, exception);
            if (string.IsNullOrEmpty(message) && exception == null) return;

            var levelTag = logLevel switch
            {
                LogLevel.Trace => "TRC",
                LogLevel.Debug => "DBG",
                LogLevel.Information => "INF",
                LogLevel.Warning => "WRN",
                LogLevel.Error => "ERR",
                LogLevel.Critical => "CRT",
                _ => "LOG"
            };

            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append(" [").Append(levelTag).Append("] [").Append(_shortCategory).Append("] ");
            sb.Append(message);

            if (exception != null)
            {
                sb.AppendLine();
                sb.Append(exception);
            }

            _writer.WriteLine(sb.ToString());
        }
    }
}
