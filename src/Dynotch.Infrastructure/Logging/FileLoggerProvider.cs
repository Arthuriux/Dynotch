using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Dynotch.Infrastructure.Logging;

/// <summary>
/// Minimal asynchronous rolling file logger (one file per day, old files pruned).
/// Privacy rule (spec §49): callers must never log passwords, tokens, clipboard content, file contents, audio or images.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _folder;
    private readonly LogLevel _minimum;
    private readonly int _retentionDays;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(4096)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly Task _writer;

    public FileLoggerProvider(string folder, LogLevel minimum = LogLevel.Information, int retentionDays = 7)
    {
        _folder = folder;
        _minimum = minimum;
        _retentionDays = retentionDays;
        Directory.CreateDirectory(folder);
        PruneOldFiles();
        _writer = Task.Run(WriteLoopAsync);
    }

    public string CurrentFile => Path.Combine(_folder, $"dynotch-{DateTime.Now:yyyyMMdd}.log");

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new FileLogger(c, this));

    internal bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= _minimum;

    internal void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        var reader = _queue.Reader;
        var buffer = new StringBuilder();
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            buffer.Clear();
            while (reader.TryRead(out var line))
            {
                buffer.AppendLine(line);
            }

            // Retry briefly: another Dynotch process (e.g. one shutting down) may be appending at the same moment.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    // Shared access so concurrent processes and log viewers never lock each other out.
                    await using var stream = new FileStream(CurrentFile, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: true);
                    await using var writer = new StreamWriter(stream);
                    await writer.WriteAsync(buffer.ToString()).ConfigureAwait(false);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Logging must never crash the app nor stop the writer loop.
                    break;
                }
            }
        }
    }

    private void PruneOldFiles()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-_retentionDays);
            foreach (var file in Directory.EnumerateFiles(_folder, "dynotch-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        try
        {
            _writer.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
    }

    private sealed class FileLogger(string category, FileLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => owner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var line = string.Create(CultureInfo.InvariantCulture,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level(logLevel)}] {category}: {formatter(state, exception)}");
            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            owner.Enqueue(line);
        }

        private static string Level(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRACE",
            LogLevel.Debug => "DEBUG",
            LogLevel.Information => "INFO",
            LogLevel.Warning => "WARNING",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "CRITICAL",
            _ => level.ToString().ToUpperInvariant(),
        };
    }
}
