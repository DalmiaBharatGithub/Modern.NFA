using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using NFA.Api.Models;

namespace NFA.Api.Logging;

/// <summary>
/// Plain-text daily log files: Logs/Application/Application-yyyy-MM-dd.txt, Logs/Error/Error-…, Logs/API/API-…,
/// Logs/Authentication/Authentication-…. Writes asynchronously through a channel; old files are purged after RetentionDays.
/// </summary>
[ProviderAlias("DailyFile")]
public sealed class DailyFileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    public const string ApiCategory = "NFA.Api.Logging.Api";
    public const string AuthCategory = "NFA.Api.Logging.Authentication";

    private readonly AppLoggingOptions _opt;
    private readonly string _root;
    private readonly Channel<(string Type, string Line)> _channel = Channel.CreateBounded<(string, string)>(
        new BoundedChannelOptions(20000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly ConcurrentDictionary<string, DailyFileLogger> _loggers = new();
    private readonly Task _writer;
    private readonly LogLevel _minimum;
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();
    private DateTime _lastPurge = DateTime.MinValue;

    public DailyFileLoggerProvider(IOptions<AppLoggingOptions> options, IHostEnvironment env)
    {
        _opt = options.Value;
        _root = Path.IsPathRooted(_opt.FilePath) ? _opt.FilePath : Path.Combine(env.ContentRootPath, _opt.FilePath);
        _minimum = Enum.TryParse<LogLevel>(_opt.MinimumLevel, true, out var l) ? l : LogLevel.Information;
        _writer = Task.Run(WriteLoopAsync);
    }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new DailyFileLogger(c, this));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    internal bool IsEnabled(LogLevel level) => level >= _minimum && level != LogLevel.None;

    internal void Write(string category, LogLevel level, string message, Exception? ex)
    {
        string? correlation = null;
        _scopes.ForEachScope((scope, _) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object>> kv)
                foreach (var p in kv) if (p.Key == "CorrelationId") correlation = p.Value?.ToString();
        }, (object?)null);

        var sb = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
            .Append('[').Append(correlation ?? "-").Append("] ")
            .Append(category).Append(" - ").Append(message);
        if (ex is not null) sb.AppendLine().Append(ex);

        var line = sb.ToString();
        var type = category == ApiCategory ? "API" : category == AuthCategory ? "Authentication" : "Application";
        _channel.Writer.TryWrite((type, line));
        if (level >= LogLevel.Error) _channel.Writer.TryWrite(("Error", line));
    }

    private async Task WriteLoopAsync()
    {
        await foreach (var (type, line) in _channel.Reader.ReadAllAsync())
        {
            try
            {
                var dir = Path.Combine(_root, type);
                Directory.CreateDirectory(dir);
                await File.AppendAllTextAsync(Path.Combine(dir, $"{type}-{DateTime.Now:yyyy-MM-dd}.txt"), line + Environment.NewLine);
                if ((DateTime.Now - _lastPurge).TotalHours >= 6) Purge();
            }
            catch
            {
                // Logging must never crash the application.
            }
        }
    }

    private void Purge()
    {
        _lastPurge = DateTime.Now;
        if (!Directory.Exists(_root)) return;
        var cutoff = DateTime.Now.AddDays(-Math.Max(1, _opt.RetentionDays));
        foreach (var f in Directory.EnumerateFiles(_root, "*.txt", SearchOption.AllDirectories))
            if (File.GetLastWriteTime(f) < cutoff) File.Delete(f);
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        try { _writer.Wait(TimeSpan.FromSeconds(3)); } catch { /* shutting down */ }
    }

    private sealed class DailyFileLogger(string category, DailyFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => provider._scopes.Push(state);
        public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            provider.Write(category, logLevel, formatter(state, exception), exception);
        }
    }
}

public static class DailyFileLoggerExtensions
{
    public static ILoggingBuilder AddDailyFile(this ILoggingBuilder builder)
    {
        builder.Services.AddSingleton<ILoggerProvider, DailyFileLoggerProvider>();
        return builder;
    }
}
