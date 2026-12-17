using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace CadMcp.Server.Diagnostics;

/// <summary>
/// Lightweight, zero-dependency rolling daily file logger that writes structured diagnostic
/// entries without ever touching stdout (preserving clean MCP JSON-RPC stdio framing).
/// </summary>
public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private readonly string _logDirectory;
    private readonly LogLevel _minLevel;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<string, RollingFileLogger> _loggers = new(StringComparer.Ordinal);

    public string CurrentLogFilePath =>
        Path.Combine(_logDirectory, $"solidedge-mcp-{DateTime.Now:yyyyMMdd}.log");

    public RollingFileLoggerProvider(string? logDirectory = null, LogLevel minLevel = LogLevel.Information)
    {
        _logDirectory = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidEdgeMcp", "logs")
            : logDirectory;
        _minLevel = minLevel;
        try { Directory.CreateDirectory(_logDirectory); } catch { /* fall back silently if read-only */ }
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new RollingFileLogger(name, this));

    internal bool IsEnabled(LogLevel logLevel) => logLevel >= _minLevel && logLevel != LogLevel.None;

    internal void WriteLine(string category, LogLevel level, EventId eventId, string message, Exception? exception)
    {
        string line = $"{DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz} [{level,-11}] [{category}] ({eventId.Id}) {message}";
        if (exception is not null)
            line += $"{Environment.NewLine}{exception}";

        lock (_writeLock)
        {
            try
            {
                File.AppendAllText(CurrentLogFilePath, line + Environment.NewLine);
            }
            catch
            {
                // Never crash the MCP server due to file I/O lock
            }
        }
    }

    public void Dispose() => _loggers.Clear();

    private sealed class RollingFileLogger(string category, RollingFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            provider.WriteLine(category, logLevel, eventId, formatter(state, exception), exception);
        }
    }
}
