using System.Collections.Concurrent;
using System.Text;

namespace DermaCare.CloudServer.Logging;

public sealed class DailyFileLoggerProvider : ILoggerProvider
{
    private readonly string _logsDirectory;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<string, DailyFileLogger> _loggers = new(StringComparer.OrdinalIgnoreCase);

    public DailyFileLoggerProvider(string logsDirectory)
    {
        _logsDirectory = logsDirectory;
        Directory.CreateDirectory(_logsDirectory);
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new DailyFileLogger(name, this));

    internal void WriteLine(string category, LogLevel level, EventId eventId, string message, Exception? exception)
    {
        var now = DateTimeOffset.UtcNow;
        var filePath = Path.Combine(_logsDirectory, $"cloudserver-{now:yyyy-MM-dd}.txt");

        var shortLevel = level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "INF"
        };

        var sb = new StringBuilder();
        sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
        sb.Append(" [").Append(shortLevel).Append(']');
        sb.Append(" [T").Append(Environment.CurrentManagedThreadId).Append(']');
        sb.Append(" [").Append(category).Append("] ");
        sb.AppendLine(message);

        if (exception is not null)
            sb.AppendLine(exception.ToString());

        lock (_writeLock)
        {
            Directory.CreateDirectory(_logsDirectory);
            File.AppendAllText(filePath, sb.ToString(), Encoding.UTF8);
        }
    }

    public void Dispose() => _loggers.Clear();

    private sealed class DailyFileLogger(string category, DailyFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var msg = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(msg) && exception is null) return;
            provider.WriteLine(category, logLevel, eventId, msg, exception);
        }
    }
}
