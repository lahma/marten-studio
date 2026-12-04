using Microsoft.Extensions.Logging;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>One line a test's logger was given: the event id, the level and the formatted text.</summary>
/// <param name="EventId">The event's id.</param>
/// <param name="Level">The level it was written at.</param>
/// <param name="Message">The formatted message.</param>
internal sealed record CapturedLine(int EventId, LogLevel Level, string Message);

/// <summary>An <see cref="ILoggerProvider" /> that keeps every line written through its loggers, at any level, for a test to read.</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<CapturedLine> lines = [];

    /// <summary>A snapshot of the lines written so far.</summary>
    public IReadOnlyList<CapturedLine> Lines
    {
        get
        {
            lock (lines)
            {
                return [.. lines];
            }
        }
    }

    /// <summary>A factory that writes into this provider.</summary>
    public ILoggerFactory CreateFactory() => LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(this));

    public ILogger CreateLogger(string categoryName) => new Capture(this);

    public void Dispose()
    {
    }

    private sealed class Capture(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (owner.lines)
            {
                owner.lines.Add(new CapturedLine(eventId.Id, logLevel, formatter(state, exception)));
            }
        }
    }
}
