using DataStudio.Kafka.Core.Logging;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The engine's logger as Dekaf's own: every line a Dekaf client writes goes to event 9682 at Debug (9656 is librdkafka's, with the same level and properties) and never to the host's logging as Dekaf would write it (D37, SPIKE-310
/// decision 10), with the cluster and the kind of client attached, each string through <see cref="KafkaLogValue" />. A line the engine can do nothing about is dropped: Dekaf
/// warns once per consumer that the process runs Workstation GC. Its own event, so that each event keeps one template (D49): 9656 says librdkafka.
/// </summary>
/// <param name="loggers">The engine's loggers.</param>
internal sealed class DekafClientLoggers(KafkaEngineLoggers loggers)
{
    /// <summary>The line Dekaf writes at Warning for each consumer when the process uses Workstation GC (SPIKE-310 Q3).</summary>
    internal const string WorkstationGcMarker = "Workstation GC";

    /// <summary>A logger factory for one client of one cluster.</summary>
    /// <param name="cluster">The cluster's key.</param>
    /// <param name="client">The kind of client, <c>admin</c> or <c>scan</c>.</param>
    public ILoggerFactory For(string cluster, string client) => new Factory(loggers.Clients, cluster, client);

    /// <summary>Whether the engine drops a line.</summary>
    /// <param name="text">The formatted line.</param>
    internal static bool IsDropped(string text) => text.Contains(WorkstationGcMarker, StringComparison.Ordinal);

    private sealed class Factory(ILogger target, string cluster, string client) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => new Adapter(target, cluster, client, categoryName);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class Adapter(ILogger target, string cluster, string client, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && target.IsEnabled(LogLevel.Debug);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string text = formatter(state, exception);

            if (IsDropped(text))
            {
                return;
            }

            // The exception is dropped on purpose: its message may quote a host value (D37's log rule); its type name is what the line may carry.
            string line = exception is null ? text : text + " (" + exception.GetType().Name + ")";
            string facility = KafkaLogValue.Cap(category) ?? string.Empty;
            string capped = KafkaLogValue.CapText(line) ?? string.Empty;
            string clusterText = KafkaLogValue.Cap(cluster) ?? string.Empty;
            KafkaEngineLog.DekafClientLog(target, clusterText, client, facility, capped);
        }
    }
}
