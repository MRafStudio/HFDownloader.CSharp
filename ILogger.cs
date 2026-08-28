// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

namespace HFDownloader.CSharp;

/// <summary>
/// Logging levels matching common logging frameworks.
/// </summary>
public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Info = 2,
    Warning = 3,
    Error = 4,
    Critical = 5
}

/// <summary>
/// Simple logging interface for dependency injection.
/// Replaces Console.WriteLine throughout the codebase.
/// </summary>
public interface ILogger
{
    /// <summary>
    /// Gets or sets the minimum log level to output.
    /// </summary>
    LogLevel MinLevel { get; set; }

    /// <summary>
    /// Logs a message at the specified level.
    /// </summary>
    void Log(LogLevel level, string category, string message);

    /// <summary>
    /// Logs an informational message.
    /// </summary>
    void Info(string category, string message, params object?[]? args);

    /// <summary>
    /// Logs a warning message.
    /// </summary>
    void Warn(string category, string message, params object?[]? args);

    /// <summary>
    /// Logs an error message.
    /// </summary>
    void Error(string category, string message, params object?[]? args);

    /// <summary>
    /// Logs an error with an exception.
    /// </summary>
    void Error(string category, Exception ex, string message, params object?[]? args);

    /// <summary>
    /// Logs a debug message.
    /// </summary>
    void Debug(string category, string message, params object?[]? args);

    /// <summary>
    /// Logs a trace message.
    /// </summary>
    void Trace(string category, string message, params object?[]? args);

    /// <summary>
    /// Logs a critical message.
    /// </summary>
    void Critical(string category, string message, params object?[]? args);

    /// <summary>
    /// Begins a logical operation scope.
    /// </summary>
    IDisposable? BeginScope(string name, params object?[]? args);

    /// <summary>
    /// Creates a child logger with a category prefix.
    /// </summary>
    ILogger CreateLogger(string category);
}

/// <summary>
/// Console-based logger implementation.
/// Outputs colored log messages to Console with timestamps.
/// </summary>
public class ConsoleLogger : ILogger
{
    private static readonly string[] LevelColors =
    {
        "\x1b[37m", // Trace - white
        "\x1b[36m", // Debug - cyan
        "\x1b[32m", // Info - green
        "\x1b[33m", // Warning - yellow
        "\x1b[31m", // Error - red
        "\x1b[41m"  // Critical - red background
    };

    private static readonly string[] LevelNames =
    {
        "TRACE", "DEBUG", "INFO", "WARN", "ERROR", "CRIT"
    };

    public LogLevel MinLevel { get; set; } = LogLevel.Info;
    private readonly string _categoryPrefix;
    private readonly bool _useColors;

    public ConsoleLogger(string category = "HFDownloader", LogLevel minLevel = LogLevel.Info, bool useColors = true)
    {
        _categoryPrefix = $"[{category,-15}]";
        MinLevel = minLevel;
        _useColors = useColors && Console.IsOutputRedirected == false;
    }

    public void Log(LogLevel level, string category, string message)
    {
        if (level < MinLevel) return;

        var levelIdx = (int)level;
        var color = _useColors ? LevelColors[levelIdx] : "";
        var colorReset = _useColors ? "\x1b[0m" : "";
        var timestamp = DateTime.UtcNow.ToString("HH:mm:ss.fff");

        var fullMessage = $"{timestamp} {color}{LevelNames[levelIdx],4}{colorReset} {_categoryPrefix} {category,-20} {message}";

        if (level >= LogLevel.Error)
            Console.Error.WriteLine(fullMessage);
        else
            Console.WriteLine(fullMessage);
    }

    public void Info(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Info, category, message);
    }

    public void Warn(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Warning, category, message);
    }

    public void Error(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Error, category, message);
    }

    public void Error(string category, Exception ex, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        message += $" | Exception: {ex.Message}";
        Log(LogLevel.Error, category, message);
    }

    public void Debug(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Debug, category, message);
    }

    public void Trace(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Trace, category, message);
    }

    public void Critical(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0)
            message = string.Format(message, args);
        Log(LogLevel.Critical, category, message);
    }

    public IDisposable? BeginScope(string name, params object?[]? args)
    {
        Info("Scope", $"Started: {name}");
        return new ScopeToken(this, name);
    }

    public ILogger CreateLogger(string category)
    {
        return new ConsoleLogger($"{_categoryPrefix.TrimStart('[').Trim()}.{category}", MinLevel, _useColors);
    }

    private class ScopeToken(ConsoleLogger logger, string name) : IDisposable
    {
        public void Dispose() => logger.Info("Scope", $"Ended: {name}");
    }
}

/// <summary>
/// Null logger that discards all messages.
/// Useful for tests where you don't want console output.
/// </summary>
public class NullLogger : ILogger
{
    public LogLevel MinLevel { get; set; } = LogLevel.Trace;
    public void Log(LogLevel level, string category, string message) { }
    public void Info(string category, string message, params object?[]? args) { }
    public void Warn(string category, string message, params object?[]? args) { }
    public void Error(string category, string message, params object?[]? args) { }
    public void Error(string category, Exception ex, string message, params object?[]? args) { }
    public void Debug(string category, string message, params object?[]? args) { }
    public void Trace(string category, string message, params object?[]? args) { }
    public void Critical(string category, string message, params object?[]? args) { }
    public IDisposable? BeginScope(string name, params object?[]? args) => null;
    public ILogger CreateLogger(string category) => this;
}

/// <summary>
/// Test logger that captures log messages for assertions.
/// </summary>
public class TestLogger : ILogger
{
    public LogLevel MinLevel { get; set; } = LogLevel.Trace;
    public List<LogEntry> Entries { get; } = new();

    public void Log(LogLevel level, string category, string message)
    {
        if (level < MinLevel) return;
        Entries.Add(new LogEntry(level, category, message, DateTime.UtcNow));
    }

    public void Info(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Info, category, message);
    }

    public void Warn(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Warning, category, message);
    }

    public void Error(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Error, category, message);
    }

    public void Error(string category, Exception ex, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        message += $" | Exception: {ex.Message}";
        Log(LogLevel.Error, category, message);
    }

    public void Debug(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Debug, category, message);
    }

    public void Trace(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Trace, category, message);
    }

    public void Critical(string category, string message, params object?[]? args)
    {
        if (args != null && args.Length > 0) message = string.Format(message, args);
        Log(LogLevel.Critical, category, message);
    }

    public IDisposable? BeginScope(string name, params object?[]? args) => null;
    public ILogger CreateLogger(string category) => this;

    public bool HasError => Entries.Any(e => e.Level == LogLevel.Error);
    public bool HasWarning => Entries.Any(e => e.Level == LogLevel.Warning);
    public List<string> GetMessages(LogLevel? level = null)
        => level != null ? Entries.Where(e => e.Level == level).Select(e => e.Message).ToList()
                         : Entries.Select(e => e.Message).ToList();

    public record LogEntry(LogLevel Level, string Category, string Message, DateTime Time);
}
