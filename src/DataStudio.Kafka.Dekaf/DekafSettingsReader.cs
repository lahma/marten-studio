using System.Globalization;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// Reads a cluster's connection for display, as the Confluent driver's reader does for its configuration (spec B.6.2: the raw configuration never leaves the reader). The Dekaf
/// driver reads the neutral connection only, so its rows are the connection's six members; a password is only "set" or "not set", and D37's table is shown in Dekaf's terms.
/// </summary>
/// <param name="settings">The engine options as validated.</param>
internal sealed class DekafSettingsReader(KafkaEngineSnapshot settings) : IKafkaClusterSettingsReader
{
    /// <inheritdoc />
    public KafkaClusterSettingsView Read(KafkaClusterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        KafkaNeutralConnection connection = DekafClientSettings.NeutralOf(definition);
        List<KafkaSettingRow> rows = [];

        Add(rows, "bootstrap.servers", KafkaSettingExposure.Shown, static x => x.BootstrapServers ?? string.Empty, connection);
        Add(rows, "client.id", KafkaSettingExposure.Shown, static x => x.ClientId ?? string.Empty, connection);
        Add(rows, "use.tls", KafkaSettingExposure.Shown, static x => x.UseTls ? "true" : "false", connection);
        Add(rows, "sasl.mechanism", KafkaSettingExposure.Shown, static x => x.SaslMechanism.ToString(), connection);
        Add(rows, "sasl.username", KafkaSettingExposure.Shown, static x => x.SaslUsername ?? string.Empty, connection);
        Add(rows, "sasl.password", KafkaSettingExposure.Secret, static x => string.IsNullOrEmpty(x.SaslPassword) ? string.Empty : "set", connection);

        return new KafkaClusterSettingsView(rows, Overrides(definition), TokenRefreshDeclared: false);
    }

    private static void Add(List<KafkaSettingRow> rows, string key, KafkaSettingExposure exposure, Func<KafkaNeutralEndpoint, string> value, KafkaNeutralConnection connection)
    {
        string scan = value(connection.Consumer);
        string metadata = value(connection.Admin);

        if (string.Equals(scan, metadata, StringComparison.Ordinal))
        {
            rows.Add(Row(key, exposure, scan, KafkaSettingRole.Both));
        }
        else
        {
            rows.Add(Row(key, exposure, scan, KafkaSettingRole.ScansOnly));
            rows.Add(Row(key, exposure, metadata, KafkaSettingRole.MetadataOnly));
        }
    }

    private static KafkaSettingRow Row(string key, KafkaSettingExposure exposure, string value, KafkaSettingRole role) =>
        new(key, exposure, exposure == KafkaSettingExposure.Secret ? (value.Length == 0 ? "not set" : "set") : value, role);

    private static string ReconnectText(DekafConsumerSettings consumer) =>
        ((int)consumer.ReconnectBackoff.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " to " + ((int)consumer.ReconnectBackoffMax.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>D37's table in Dekaf's terms, read from the settings the engine builds (neither client is created).</summary>
    private List<KafkaSettingOverride> Overrides(KafkaClusterDefinition definition)
    {
        KafkaScanLimits limits = settings.Limits;
        DekafConsumerSettings consumer = DekafClientSettings.Consumer(definition, new WireReaderOptions(Guid.Empty, WireIsolation.ReadCommitted, limits), settings.RequestTimeout);
        DekafAdminSettings admin = DekafClientSettings.Admin(definition, settings.RequestTimeout);

        string clientId = consumer.Endpoint.ClientId == admin.Endpoint.ClientId ? consumer.Endpoint.ClientId : consumer.Endpoint.ClientId + " (scans), " + admin.Endpoint.ClientId + " (metadata)";
        string sizes = "the clients' defaults prefetch 143 MiB per consumer";

        return
        [
            new("allow.auto.create.topics", "false", "a metadata request must never create a topic"),
            new("group.id", "none", "the scan consumers join no group, so nothing is committed or stored and no group coordinator is asked"),
            new("auto.offset.reset", "none", "an offset deleted during a scan is reported, never skipped"),
            new("client.id", clientId, "broker metrics and client-id quotas tell the studio apart"),
            new("isolation.level", "read_committed, or read_uncommitted when a scan includes uncommitted records", "explicit, never inherited"),
            new("partition.eof", "true", "the engine must know a partition ran out"),
            new("queued.max.messages.kbytes", consumer.QueuedMaxMessagesKbytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("fetch.max.bytes", consumer.FetchMaxBytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("max.partition.fetch.bytes", consumer.MaxPartitionFetchBytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("default.api.timeout", consumer.ApiTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s", "a connection that never opens would otherwise wait 60 s"),
            new("connections.max.idle.ms", ((int)DekafConnectionSettings.IdleClose.TotalMilliseconds).ToString(CultureInfo.InvariantCulture), "an idle connection is closed here before the four minutes some managed services cut it at"),
            new("reconnect.backoff.ms, reconnect.backoff.max.ms", ReconnectText(consumer), "a client whose broker is away comes back patiently, never waiting past a call's deadline"),
            new("interceptors, host builder delegates and handlers", "none", "the host's code never runs in the studio's clients"),
            new("enable.metrics.push", "false", "the studio's clients never appear in the cluster's client metrics (KIP-714 client telemetry is off in every client, admin and scan)"),
        ];
    }
}
