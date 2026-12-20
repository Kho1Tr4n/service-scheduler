using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Scheduler.IntegrationTests.Infrastructure;

public sealed record CapturedLog(string Category, LogLevel Level, EventId EventId, IReadOnlyDictionary<string, object?> State, string Message,
    Exception? Exception = null);

/// <summary>
/// Captures structured log entries. Tests assert on event ids and named fields, not on message text
/// (the message is kept only to check that no personal data appears anywhere).
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyList<CapturedLog> Entries => _entries.ToList();
    public IReadOnlyList<CapturedLog> WithEventId(int id) => Entries.Where(e => e.EventId.Id == id).ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);
    public void Dispose() { }

    private sealed class Logger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> kv
                ? kv.ToDictionary(p => p.Key, p => p.Value)
                : new Dictionary<string, object?>();
            entries.Enqueue(new CapturedLog(category, logLevel, eventId, fields, formatter(state, exception), exception));
        }
    }
}
