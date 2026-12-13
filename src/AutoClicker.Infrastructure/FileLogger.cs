using System.Text.Json;
using System.Threading.Channels;
using AutoClicker.Core.Diagnostics;

namespace AutoClicker.Infrastructure;

/// <summary>
/// Structured logger writing JSON lines to daily files. Logging never blocks the caller: entries go through a bounded
/// channel (oldest dropped under flood) and are written by one background task. Keeps the last 14 files.
/// </summary>
public sealed class FileLogger : IAppLogger, IDisposable
{
    private const int RetainedFiles = 14;

    private readonly string _directory;
    private readonly LogLevel _minimumLevel;
    private readonly Channel<LogEntry> _channel;
    private readonly Task _writer;

    public FileLogger(string directory, LogLevel minimumLevel = LogLevel.Information)
    {
        _directory = directory;
        _minimumLevel = minimumLevel;
        Directory.CreateDirectory(directory);
        _channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(10_000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        _writer = Task.Run(WriteLoopAsync);
        CleanupOldFiles();
    }

    public string CurrentFile => Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd}.log");

    public bool IsEnabled(LogLevel level) => level >= _minimumLevel;

    public void Log(LogLevel level, string category, string message, Exception? exception = null, IReadOnlyDictionary<string, object?>? data = null)
    {
        if (!IsEnabled(level)) return;
        _channel.Writer.TryWrite(new LogEntry(DateTimeOffset.Now, level, category, message, exception?.ToString(), data, Environment.CurrentManagedThreadId));
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        try
        {
            _writer.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
    }

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        string? openFile = null;
        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var entry))
                {
                    var file = Path.Combine(_directory, $"app-{entry.Time:yyyyMMdd}.log");
                    if (file != openFile)
                    {
                        writer?.Dispose();
                        writer = OpenWriter(file);
                        openFile = writer is null ? null : file;
                    }

                    writer?.WriteLine(Serialize(entry));
                }

                writer?.Flush();
            }
        }
        catch (Exception)
        {
            // Logging must never take the application down.
        }
        finally
        {
            writer?.Dispose();
        }
    }

    private static StreamWriter? OpenWriter(string file)
    {
        try
        {
            var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            return new StreamWriter(stream) { AutoFlush = false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string Serialize(LogEntry entry)
    {
        var payload = new Dictionary<string, object?>
        {
            ["t"] = entry.Time.ToString("O"),
            ["lvl"] = entry.Level.ToString(),
            ["cat"] = entry.Category,
            ["msg"] = entry.Message,
            ["tid"] = entry.ThreadId,
        };
        if (entry.Data is not null)
        {
            foreach (var (key, value) in entry.Data) payload[key] = value;
        }

        if (entry.Exception is not null) payload["ex"] = entry.Exception;
        try
        {
            return JsonSerializer.Serialize(payload);
        }
        catch (Exception)
        {
            return JsonSerializer.Serialize(new { t = entry.Time.ToString("O"), lvl = entry.Level.ToString(), cat = entry.Category, msg = entry.Message });
        }
    }

    private void CleanupOldFiles()
    {
        try
        {
            foreach (var file in new DirectoryInfo(_directory).GetFiles("app-*.log").OrderByDescending(f => f.Name).Skip(RetainedFiles))
            {
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Category, string Message, string? Exception, IReadOnlyDictionary<string, object?>? Data, int ThreadId);
}
