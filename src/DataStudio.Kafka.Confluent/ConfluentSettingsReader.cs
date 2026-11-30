using System.Globalization;

using DataStudio.Kafka.Confluent.Wire;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Confluent;

/// <summary>
/// Reads a cluster's configuration for display (decision 3, spec B.6.2: "the raw configuration never leaves the reader"). The cloned
/// dictionaries are read here and nowhere outside <c>DataStudio.Kafka.Core</c>; every value goes through <see cref="KafkaSettingsCatalog" />, so a
/// secret is only "set" or "not set", a path is never opened and a key nobody classified is withheld.
/// </summary>
/// <param name="settings">The engine options as validated.</param>
/// <param name="groupIdPrefix">The scan consumers' group id prefix, as the driver validated it.</param>
internal sealed class ConfluentSettingsReader(KafkaEngineSnapshot settings, string groupIdPrefix) : IKafkaClusterSettingsReader
{
    private const string UserInfoMask = "•••";

    private static readonly Dictionary<string, string> Reasons = new(StringComparer.Ordinal)
    {
        ["allow.auto.create.topics"] = KafkaConfluentText.NoTopicCreation,
        ["enable.auto.commit"] = KafkaConfluentText.NothingCommitted,
        ["enable.auto.offset.store"] = KafkaConfluentText.NothingCommitted,
        ["group.id"] = KafkaConfluentText.GroupIdNeverSubscribed,
        ["group.protocol"] = KafkaConfluentText.OneTestedPath,
        ["client.id"] = KafkaConfluentText.ClientIdTellsApart,
        ["isolation.level"] = KafkaConfluentText.ExplicitNeverInherited,
        ["enable.partition.eof"] = KafkaConfluentText.PartitionRanOut,
        ["auto.offset.reset"] = KafkaConfluentText.OffsetDeletedReported,
        ["statistics.interval.ms"] = KafkaConfluentText.NoStatistics,
        ["enable.metrics.push"] = KafkaConfluentText.NoMetricsPush,
        ["queued.max.messages.kbytes"] = KafkaConfluentText.PrefetchSize,
        ["fetch.max.bytes"] = KafkaConfluentText.PrefetchSize,
        ["max.partition.fetch.bytes"] = KafkaConfluentText.PrefetchSize,
        ["message.max.bytes"] = KafkaConfluentText.MessageMaxBytes,
    };

    /// <inheritdoc />
    public KafkaClusterSettingsView Read(KafkaClusterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        IReadOnlyDictionary<string, string> consumer = ConfluentCluster.ConsumerSettings(definition);
        IReadOnlyDictionary<string, string> admin = ConfluentCluster.AdminSettings(definition);
        List<KafkaSettingRow> rows = [];

        foreach (string key in consumer.Keys.Union(admin.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool inConsumer = consumer.TryGetValue(key, out string? scanValue);
            bool inAdmin = admin.TryGetValue(key, out string? metadataValue);

            if (inConsumer && inAdmin)
            {
                if (string.Equals(scanValue, metadataValue, StringComparison.Ordinal))
                {
                    rows.Add(Row(key, scanValue!, KafkaSettingRole.Both));
                }
                else
                {
                    // Two configurations that disagree: each client's value is shown, as the client it is.
                    rows.Add(Row(key, scanValue!, KafkaSettingRole.ScansOnly));
                    rows.Add(Row(key, metadataValue!, KafkaSettingRole.MetadataOnly));
                }
            }
            else
            {
                rows.Add(Row(key, (inConsumer ? scanValue : metadataValue)!, inConsumer ? KafkaSettingRole.ScansOnly : KafkaSettingRole.MetadataOnly));
            }
        }

        return new KafkaClusterSettingsView(rows, Overrides(definition), ConfluentCluster.TokenRefresh(definition) is not null);
    }

    private static KafkaSettingRow Row(string key, string value, KafkaSettingRole role)
    {
        KafkaSettingExposure exposure = KafkaSettingsCatalog.Classify(key);

        string shown = exposure switch
        {
            KafkaSettingExposure.Shown => MaskUserInfo(value),
            KafkaSettingExposure.Secret => string.IsNullOrEmpty(value) ? "not set" : "set",
            KafkaSettingExposure.Path => value,
            KafkaSettingExposure.Removed => KafkaConfluentText.SettingRemoved,
            _ => KafkaConfluentText.SettingWithheld,
        };

        return new KafkaSettingRow(key, exposure, shown, role);
    }

    /// <summary>A value that is a URL with user info shows <c>•••</c> in its place: <c>https://•••@idp.example</c>.</summary>
    private static string MaskUserInfo(string value)
    {
        int scheme = value.IndexOf("://", StringComparison.Ordinal);

        if (scheme < 0)
        {
            return value;
        }

        // Everything up to the last '@' is masked, however the password is spelled: a '/', '?' or '#' in an unescaped password must not end
        // the user info early and leave its tail on the page. Over-masking a host is the safe side.
        int authorityStart = scheme + 3;
        int at = value.LastIndexOf('@');

        return at < authorityStart ? value : string.Concat(value.AsSpan(0, authorityStart), UserInfoMask, value.AsSpan(at));
    }

    /// <summary>D37's table, read from the configurations the engine builds (neither client is created).</summary>
    private List<KafkaSettingOverride> Overrides(KafkaClusterDefinition definition)
    {
        KafkaScanLimits limits = settings.Limits;
        string prefix = groupIdPrefix;
        Guid scanId = Guid.Empty;

        IReadOnlyList<KeyValuePair<string, string>> consumer = ConfluentClientSettings.ConsumerEngineSettings(definition, scanId, WireIsolation.ReadCommitted, limits, prefix);
        IReadOnlyList<KeyValuePair<string, string>> admin = ConfluentClientSettings.AdminEngineSettings(definition);
        Dictionary<string, string> adminValues = admin.ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal);
        List<KafkaSettingOverride> overrides = [];

        foreach ((string key, string value) in consumer)
        {
            string shown = key switch
            {
                "group.id" => prefix + "{scan id}",
                "isolation.level" => KafkaConfluentText.IsolationValue,
                _ => value,
            };

            if (adminValues.Remove(key, out string? adminValue) && !string.Equals(adminValue, value, StringComparison.Ordinal))
            {
                shown = string.Create(CultureInfo.InvariantCulture, $"{shown} (scans), {adminValue} (metadata)");
            }

            overrides.Add(new KafkaSettingOverride(key, shown, Reasons.GetValueOrDefault(key, KafkaConfluentText.SetByTheEngine)));
        }

        // What only the admin client sets (nothing today, but the table is read, not assumed).
        foreach ((string key, string value) in adminValues)
        {
            overrides.Add(new KafkaSettingOverride(key, value, Reasons.GetValueOrDefault(key, KafkaConfluentText.SetByTheEngine)));
        }

        overrides.Add(new KafkaSettingOverride("group.instance.id", "removed", KafkaConfluentText.NoStaticMembership));
        overrides.Add(new KafkaSettingOverride("debug", "removed", KafkaConfluentText.DebugContextsNotTheStudios));
        overrides.Add(new KafkaSettingOverride("dotnet.consumer.consume.result.fields", "removed", KafkaConfluentText.EveryConsumeResultField));
        overrides.Add(new KafkaSettingOverride("plugin.library.paths", "removed", KafkaConfluentText.InterceptorWouldProduce));
        overrides.Add(new KafkaSettingOverride("confluent.monitoring.interceptor.*", "removed", KafkaConfluentText.InterceptorWouldProduce));
        overrides.Add(new KafkaSettingOverride("fetch.message.max.bytes", "removed", KafkaConfluentText.OneSettingTwoNames));
        overrides.Add(new KafkaSettingOverride("auto.commit.enable", "removed", KafkaConfluentText.OneSettingTwoNames));

        return overrides;
    }
}
