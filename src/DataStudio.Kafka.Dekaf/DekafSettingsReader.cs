using System.Globalization;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// Reads a cluster's connection for display, as the Confluent driver's reader does for its configuration (spec B.6.2: the raw configuration never leaves the reader). The Dekaf
/// driver reads the neutral connection and the authentication given to its <c>AddCluster</c>, so its rows are the connection's six members; a password is only "set" or "not set", and D37's table is shown in Dekaf's terms.
/// </summary>
/// <param name="settings">The engine options as validated.</param>
internal sealed class DekafSettingsReader(KafkaEngineSnapshot settings) : IKafkaClusterSettingsReader
{
    private static readonly string OAuthBearerMechanism = DekafSaslMechanism.OAuthBearer.ToString();

    /// <inheritdoc />
    public KafkaClusterSettingsView Read(KafkaClusterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        KafkaNeutralConnection connection = DekafClientSettings.NeutralOf(definition);
        List<KafkaSettingRow> rows = [];

        Add(rows, "bootstrap.servers", KafkaSettingExposure.Shown, static x => x.BootstrapServers ?? string.Empty, connection);
        Add(rows, "client.id", KafkaSettingExposure.Shown, static x => x.ClientId ?? string.Empty, connection);
        Add(rows, "use.tls", KafkaSettingExposure.Shown, static x => x.UseTls ? "true" : "false", connection);
        Add(rows, "sasl.mechanism", KafkaSettingExposure.Shown, static x => x.MechanismInCallbacks ?? x.SaslMechanism.ToString(), connection);
        Add(rows, "sasl.username", KafkaSettingExposure.Shown, static x => x.SaslUsername ?? string.Empty, connection);
        Add(rows, "sasl.password", KafkaSettingExposure.Secret, static x => string.IsNullOrEmpty(x.SaslPassword) ? string.Empty : "set", connection);

        // A callback is a setting of its own: whether the cluster has one is shown, never what it does (its values can hold a secret).
        Add(rows, "builder callback", KafkaSettingExposure.Shown, static x => x.ClientCallback is null ? KafkaDekafText.NoCallback : DekafAuthentication.Of(x.ClientCallback) is not null ? KafkaDekafText.AuthenticationSet : KafkaDekafText.CallbackSet, connection);

        return new KafkaClusterSettingsView(rows, Overrides(definition), TokenRefreshDeclared: connection.Consumer.MechanismInCallbacks == OAuthBearerMechanism || connection.Admin.MechanismInCallbacks == OAuthBearerMechanism);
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

    private static bool HasCallback(KafkaClusterDefinition definition) =>
        DekafClientSettings.NeutralOf(definition) is { } connection && (connection.Consumer.ClientCallback is not null || connection.Admin.ClientCallback is not null);

    private static string CallbackText(KafkaClusterDefinition definition)
    {
        KafkaNeutralConnection connection = DekafClientSettings.NeutralOf(definition);

        return !HasCallback(definition) ? KafkaDekafText.NoCallback
            : DekafAuthentication.Of(connection.Admin.ClientCallback) is not null ? KafkaDekafText.AuthenticationRunsChecked
            : KafkaDekafText.CallbackRunsChecked;
    }

    private static string PinnedText(DekafConsumerSettings consumer) =>
        string.Create(CultureInfo.InvariantCulture, $"{DekafConsumerSettings.PrefetchPipelineDepth}, {DekafConsumerSettings.ConnectionsPerBroker}, {consumer.FetchBufferMemoryBytes / (1024 * 1024)} MiB, {DekafConsumerSettings.CheckCrcs}, {DekafConsumerSettings.QueuedMinMessages}");

    private static string ReconnectText(DekafConsumerSettings consumer) =>
        ((int)consumer.ReconnectBackoff.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " to " + ((int)consumer.ReconnectBackoffMax.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>D37's table in Dekaf's terms, read from the settings the engine builds (neither client is created).</summary>
    private List<KafkaSettingOverride> Overrides(KafkaClusterDefinition definition)
    {
        KafkaScanLimits limits = settings.Limits;
        DekafConsumerSettings consumer = DekafClientSettings.Consumer(definition, new WireReaderOptions(Guid.Empty, WireIsolation.ReadCommitted, limits), settings.RequestTimeout);
        DekafAdminSettings admin = DekafClientSettings.Admin(definition, settings.RequestTimeout);

        string clientId = consumer.Endpoint.ClientId == admin.Endpoint.ClientId ? consumer.Endpoint.ClientId : consumer.Endpoint.ClientId + " (scans), " + admin.Endpoint.ClientId + " (metadata)";
        const string sizes = KafkaDekafText.PrefetchSize;

        return
        [
            new("allow.auto.create.topics", "false", KafkaDekafText.NoTopicCreation),
            new("group.id", "none", KafkaDekafText.NoGroup),
            new("auto.offset.reset", "none", KafkaDekafText.OffsetDeletedReported),
            new("client.id", clientId, KafkaDekafText.ClientIdTellsApart),
            new("isolation.level", KafkaDekafText.IsolationValue, KafkaDekafText.ExplicitNeverInherited),
            new("partition.eof", "true", KafkaDekafText.PartitionRanOut),
            new("queued.max.messages.kbytes", consumer.QueuedMaxMessagesKbytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("fetch.max.bytes", consumer.FetchMaxBytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("max.partition.fetch.bytes", consumer.MaxPartitionFetchBytes.ToString(CultureInfo.InvariantCulture), sizes),
            new("default.api.timeout", consumer.ApiTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s", KafkaDekafText.ConnectionNeverOpens),
            new("connections.max.idle.ms", ((int)DekafConnectionSettings.IdleClose.TotalMilliseconds).ToString(CultureInfo.InvariantCulture), KafkaDekafText.IdleClosedFirst),
            new("reconnect.backoff.ms, reconnect.backoff.max.ms", ReconnectText(consumer), KafkaDekafText.ComesBackPatiently),
            new("prefetch.pipeline.depth, connections.per.broker, fetch.buffer.memory, check.crcs, queued.min.messages", PinnedText(consumer), KafkaDekafText.DefaultsPinned),
            new("max.decompressed.batch.bytes", DekafConsumerSettings.MaxDecompressedBatchBytes.ToString(CultureInfo.InvariantCulture), KafkaDekafText.BatchTooLarge),
            new("interceptors, host handlers and a builder callback", CallbackText(definition), KafkaDekafText.HostCodeNeverRuns),
            new("enable.metrics.push", "false", KafkaDekafText.NoMetricsPush),
        ];
    }
}
