using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DUMB.Services;

/// <summary>
/// Simple logging service for debugging and diagnostics.
/// </summary>
public sealed class LoggingService
{
    private static readonly Lazy<LoggingService> _instance = new(() => new LoggingService());
    public static LoggingService Instance => _instance.Value;

    private readonly ConcurrentQueue<LogEntry> _logs = new();
    private readonly object _fileLock = new();
    private string? _logFilePath;

    private LoggingService()
    {
        try
        {
            var cwd = Directory.GetCurrentDirectory();
            var logDir = Path.Combine(cwd, "Logs");
            Directory.CreateDirectory(logDir);
            _logFilePath = Path.Combine(logDir, $"dumb_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        }
        catch
        {
            try
            {
                var baseDir = AppDomain.CurrentDomain.BaseDirectory;
                var logDir = Path.Combine(baseDir, "Logs");
                Directory.CreateDirectory(logDir);
                _logFilePath = Path.Combine(logDir, $"dumb_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            }
            catch
            {
                // If we can't create log file, continue without file logging
            }
        }
    }

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        var entry = new LogEntry
        {
            Timestamp = DateTime.Now,
            Level = level,
            Message = message,
            Exception = exception
        };

        _logs.Enqueue(entry);

        // Keep only last 1000 entries in memory
        while (_logs.Count > 1000)
        {
            _logs.TryDequeue(out _);
        }

        // Write to file
        if (_logFilePath != null)
        {
            try
            {
                lock (_fileLock)
                {
                    File.AppendAllText(_logFilePath, entry.ToString() + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // Ignore file write errors
            }
        }

        // Also write to debug output
        System.Diagnostics.Debug.WriteLine($"[{level}] {message}");
        if (exception != null)
        {
            System.Diagnostics.Debug.WriteLine($"Exception: {exception}");
        }
    }

    public void LogInfo(string message) => Log(LogLevel.Info, message);
    public void LogWarning(string message) => Log(LogLevel.Warning, message);
    public void LogError(string message, Exception? ex = null) => Log(LogLevel.Error, message, ex);
    public void LogDebug(string message) => Log(LogLevel.Debug, message);

    public IReadOnlyList<LogEntry> GetRecentLogs(int count = 100)
    {
        return _logs.TakeLast(count).ToList();
    }

    public string GetLogFilePath() => _logFilePath ?? string.Empty;

    public string GetAllLogsAsString()
    {
        var sb = new StringBuilder();
        foreach (var entry in _logs)
        {
            sb.AppendLine(entry.ToString());
        }
        return sb.ToString();
    }
}

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}

public sealed class LogEntry
{
    public DateTime Timestamp { get; init; }
    public LogLevel Level { get; init; }
    public string Message { get; init; } = string.Empty;
    public Exception? Exception { get; init; }

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append($"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{Level}] {Message}");
        if (Exception != null)
        {
            sb.AppendLine();
            sb.Append($"Exception: {Exception.GetType().Name}: {Exception.Message}");
            if (Exception.StackTrace != null)
            {
                sb.AppendLine();
                sb.Append(Exception.StackTrace);
            }
        }
        return sb.ToString();
    }
}
