using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Core.Logging;

/// <summary>
/// The engine's log events, 9650 to 9699 (decision 11). Engine events carry cluster keys, topic names, partitions, offsets, counts,
/// error code names, exception type names and librdkafka's and Dekaf's own text, each string through <see cref="KafkaLogValue" />. They never carry
/// a predicate, a literal, a key, a header, a value, an owner or a user.
/// </summary>
internal static partial class KafkaEngineLog
{
    [LoggerMessage(EventId = 9650, Level = LogLevel.Debug, Message = "Data Studio created the {Kind} client of cluster {Cluster}")]
    public static partial void AdminClientCreated(ILogger logger, string kind, string cluster);

    [LoggerMessage(EventId = 9651, Level = LogLevel.Debug, Message = "Data Studio disposed the {Kind} client of cluster {Cluster} after {IdleSeconds} s idle")]
    public static partial void AdminClientDisposed(ILogger logger, string kind, string cluster, int idleSeconds);

    /// <summary>9655: logged at Warning the first time within ten minutes and at Debug afterwards (<c>KafkaLogOnce.WarningOrDebug</c>).</summary>
    [LoggerMessage(EventId = 9655, Message = "Kafka cluster {Cluster} refused Data Studio's authentication: {Code}")]
    public static partial void AuthenticationFailed(ILogger logger, LogLevel level, string cluster, string code);

    [LoggerMessage(EventId = 9656, Level = LogLevel.Debug, Message = "librdkafka ({Cluster}, {Client}) {Facility}: {Text}")]
    public static partial void ClientLog(ILogger logger, string cluster, string client, string facility, string text);

    /// <summary>9682: Dekaf's own client log lines, as 9656 is librdkafka's: the same level and properties, and a template that names the right client library.</summary>
    [LoggerMessage(EventId = 9682, Level = LogLevel.Debug, Message = "Dekaf ({Cluster}, {Client}) {Facility}: {Text}")]
    public static partial void DekafClientLog(ILogger logger, string cluster, string client, string facility, string text);

    [LoggerMessage(EventId = 9657, Level = LogLevel.Debug, Message = "Kafka client {Client} of cluster {Cluster} reported {Code}")]
    public static partial void ClientError(ILogger logger, string client, string cluster, string code);

    [LoggerMessage(EventId = 9658, Level = LogLevel.Error, Message = "Kafka client {Client} of cluster {Cluster} failed fatally: {Code}")]
    public static partial void ClientFatalError(ILogger logger, string client, string cluster, string code);

    [LoggerMessage(EventId = 9661, Level = LogLevel.Debug, Message = "Data Studio overrides {Setting} of cluster {Cluster} for its {Client} client")]
    public static partial void HostSettingOverridden(ILogger logger, string setting, string cluster, string client);

    [LoggerMessage(EventId = 9664, Level = LogLevel.Debug, Message = "Data Studio could not dispose the {Kind} client of cluster {Cluster}: {ExceptionKind}")]
    public static partial void AdminClientDisposeFailed(ILogger logger, string kind, string cluster, string exceptionKind);

    [LoggerMessage(EventId = 9680, Level = LogLevel.Debug, Message = "Data Studio replaced the {Kind} client of cluster {Cluster} after {Code}: the group coordinator it knew has moved")]
    public static partial void AdminClientReplaced(ILogger logger, string kind, string cluster, string code);

    [LoggerMessage(EventId = 9662, Level = LogLevel.Debug, Message = "Data Studio is stopping {Count} scans")]
    public static partial void ShutdownStarted(ILogger logger, int count);

    [LoggerMessage(EventId = 9663, Level = LogLevel.Error, Message = "{Count} Data Studio scans did not stop within 10 s of shutdown")]
    public static partial void ShutdownTimedOut(ILogger logger, int count);
}
