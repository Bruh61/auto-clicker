namespace AutoClicker.Core.Diagnostics;

public enum LogLevel
{
    Debug,
    Information,
    Warning,
    Error,
    Critical,
}

/// <summary>Minimal structured logger. Implementations must be thread-safe and must never throw or block for long.</summary>
public interface IAppLogger
{
    bool IsEnabled(LogLevel level);

    void Log(LogLevel level, string category, string message, Exception? exception = null, IReadOnlyDictionary<string, object?>? data = null);
}

public static class AppLoggerExtensions
{
    public static void Debug(this IAppLogger logger, string category, string message, IReadOnlyDictionary<string, object?>? data = null)
    {
        if (logger.IsEnabled(LogLevel.Debug)) logger.Log(LogLevel.Debug, category, message, null, data);
    }

    public static void Info(this IAppLogger logger, string category, string message, IReadOnlyDictionary<string, object?>? data = null)
        => logger.Log(LogLevel.Information, category, message, null, data);

    public static void Warn(this IAppLogger logger, string category, string message, Exception? exception = null, IReadOnlyDictionary<string, object?>? data = null)
        => logger.Log(LogLevel.Warning, category, message, exception, data);

    public static void Error(this IAppLogger logger, string category, string message, Exception? exception = null, IReadOnlyDictionary<string, object?>? data = null)
        => logger.Log(LogLevel.Error, category, message, exception, data);
}

public sealed class NullLogger : IAppLogger
{
    public static readonly NullLogger Instance = new();

    public bool IsEnabled(LogLevel level) => false;

    public void Log(LogLevel level, string category, string message, Exception? exception = null, IReadOnlyDictionary<string, object?>? data = null)
    {
    }
}
