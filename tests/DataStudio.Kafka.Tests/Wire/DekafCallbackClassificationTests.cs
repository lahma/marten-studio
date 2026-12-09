using System.Collections;
using System.Reflection;

using Dekaf.Admin;
using Dekaf.Consumer;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>What the read-only check of a cluster's builder callback does about one setting of a client's options (D37).</summary>
internal enum DekafPropertyClass
{
    /// <summary>The driver sets it last, after the callback, so what the callback said is replaced (D37, D41).</summary>
    Neutralized,

    /// <summary>A public view of the built client shows it, and the check refuses the cluster when it is not what the driver builds (<c>IConsumerConfigurationInfo</c>, <c>IConsumerCommitConfiguration</c>, <c>IAdminClientConfigurationInfo</c>).</summary>
    Shown,

    /// <summary>It cannot make the read write or cost more while the client has no group, no interceptor and no filter, whatever the callback sets.</summary>
    Harmless,

    /// <summary>Dekaf's own <c>Build()</c> refuses it on a client of this kind, so a built client never carries it.</summary>
    BuildRefuses,

    /// <summary>How the client reaches the cluster: authentication, timing, sockets, names and a proxy. The callback's own, which the driver leaves as the callback made it.</summary>
    Connection,
}

/// <summary>
/// The classification of every setting of Dekaf's <c>ConsumerOptions</c> and <c>AdminClientOptions</c>, as a tripwire (decision 8 of 370-D; it was the driver's fail-closed table until Dekaf 1.31.0 gave the check
/// public views to read, SPIKE-370 section 2). The driver reads no private option any more, so a setting of a later Dekaf the check has never judged cannot be refused at run time; it fails <b>this</b> class
/// instead, in CI at the floor and at the latest Dekaf, until someone has read what the setting does and put it in one class. It reads the options types by reflection, in test code only.
/// </summary>
public class DekafCallbackClassificationTests
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static Dictionary<string, DekafPropertyClass> Table(params (DekafPropertyClass Class, string Names)[] rows)
    {
        Dictionary<string, DekafPropertyClass> table = new(StringComparer.Ordinal);

        foreach ((DekafPropertyClass @class, string names) in rows)
        {
            foreach (string name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                table.Add(name, @class);
            }
        }

        return table;
    }

    /// <summary>
    /// <c>ConsumerOptions</c>' public settings at Dekaf 1.31.0 (79). Neutralized: set last by <c>DekafConsumerSettings.CreateBuilder</c>, a rebalance listener because Dekaf calls one that implements
    /// <c>IPartitionStopListener</c> from the close of any consumer, adaptive fetch sizing because no builder call turns it off, so it is bounded by the engine's own sizes (D41), and <c>GroupInstanceId</c> because
    /// no public view shows it. Shown: <c>BootstrapServers</c>, <c>GroupId</c> and <c>RecordFilter</c>. Harmless: commit, rebalance and poll settings are read only by a group member, and the scan reads raw batches,
    /// so deserializers and the retry policy never run; fetch tuning is bounded by the overridden sizes. BuildRefuses: an offset reset for new partitions (KIP-1327) with no group.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerClasses = Table(
        (DekafPropertyClass.Connection, "UseTls TlsConfig RemoteCertificateValidationCallback SaslMechanism SaslUsername SaslPassword SaslCredentialProvider SaslScramTokenAuth SaslScramMaxIterations GssapiConfig OAuthBearerConfig OAuthBearerTokenProvider AwsMskIamConfig"),
        (DekafPropertyClass.Connection, "ConnectionTimeout ConnectionTimeoutMax EnableTcpKeepAlive TcpKeepAliveTime TcpKeepAliveInterval TcpKeepAliveRetryCount SocketSendBufferBytes SocketReceiveBufferBytes"),
        (DekafPropertyClass.Connection, "ClientDnsLookup RequestTimeoutMs MetadataRecoveryStrategy MetadataClusterCheckEnabled MetadataRecoveryRebootstrapTriggerMs Proxy"),
        (DekafPropertyClass.Neutralized, "ClientId AutoOffsetReset IsolationLevel EnablePartitionEof AllowAutoCreateTopics EnableMetricsPush RebalanceListener ConsumerAwareRebalanceListener EnableAdaptiveFetchSizing AdaptiveFetchSizingOptions"),
        (DekafPropertyClass.Neutralized, "FetchMaxBytes MaxPartitionFetchBytes QueuedMaxMessagesKbytes FetchBufferMemoryBytes PrefetchPipelineDepth ConnectionsPerBroker EnableAdaptiveConnections MaxConnectionsPerBroker CheckCrcs"),
        (DekafPropertyClass.Neutralized, "DefaultApiTimeoutMs BootstrapResolveTimeoutMs ConnectionsMaxIdleMs ReconnectBackoffMs ReconnectBackoffMaxMs GroupInstanceId"),
        (DekafPropertyClass.Harmless, "GroupRemoteAssignor ClientRack OffsetCommitMode AutoCommitIntervalMs EnableAutoOffsetStore OffsetStoreTiming SessionTimeoutMs HeartbeatIntervalMs RebalanceTimeoutMs"),
        (DekafPropertyClass.Harmless, "AutoOffsetResetDuration MaxPollRecords MaxPollIntervalMs"),
        (DekafPropertyClass.Harmless, "PartitionStopTimeout CommitObserver RetryPolicy RetryBackoffMs RetryBackoffMaxMs ApplicationMetrics"),
        (DekafPropertyClass.Harmless, "FetchMinBytes FetchMaxWaitMs EnableFetchSessions QueuedMinMessages"),
        (DekafPropertyClass.Shown, "BootstrapServers GroupId RecordFilter"),
        (DekafPropertyClass.BuildRefuses, "AutoOffsetResetNewPartitions AutoOffsetResetNewPartitionsDuration"));

    /// <summary>
    /// <c>ConsumerOptions</c>' public settings that Dekaf 1.33.0 added (absent at the 1.31.0 floor, so <see cref="A_name_in_a_class_is_a_setting_dekaf_still_has" /> does not ask for them): <c>MetadataMaxAgeMs</c>
    /// (thomhurst/Dekaf#4588), which <c>Build()</c> copies from the builder's <c>_metadataMaxAge</c>. The driver sets that field last through <c>WithMetadataMaxAge</c>, so what a callback said is replaced: neutralized.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerClassesSince133 = Table(
        (DekafPropertyClass.Neutralized, "MetadataMaxAgeMs"));

    /// <summary>Every public setting of <c>ConsumerOptions</c> that is classified, at any Dekaf the suites run on.</summary>
    internal static IReadOnlyDictionary<string, DekafPropertyClass> ConsumerAllClasses { get; } =
        ConsumerClasses.Concat(ConsumerClassesSince133).ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal);

    /// <summary><c>ConsumerOptions</c>' internal settings (what a builder can reach beyond its public surface): <c>Interceptors</c> is shown by <c>IConsumerConfigurationInfo.HasInterceptors</c>.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerInternalClasses = Table(
        (DekafPropertyClass.Shown, "Interceptors"),
        (DekafPropertyClass.Harmless, "AdditionalRebalanceListeners DnsResolver IsAutoTuned IsReconnectBackoffMsConfigured IsReconnectBackoffMaxMsConfigured IsConnectionTimeoutMaxConfigured"));

    /// <summary>
    /// <c>ConsumerOptions</c>' internal settings that Dekaf 1.32.0 added (absent at the 1.31.0 floor, so <see cref="A_name_in_a_class_is_a_setting_dekaf_still_has" /> does not ask for them): three flags that say whether
    /// <c>FetchBufferMemoryBytes</c>, <c>MaxConnectionsPerBroker</c> and <c>QueuedMaxMessagesKbytes</c> were set, which only Dekaf's dependency-injection registration reads (the two builders never do). The three settings are classified
    /// above as neutralized (the driver sets their values itself), and a flag changes no setting and is read by no builder, so each is harmless.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerInternalClassesSince132 = Table(
        (DekafPropertyClass.Harmless, "IsFetchBufferMemoryConfigured IsMaxConnectionsPerBrokerConfigured IsQueuedMaxMessagesKbytesConfigured"));

    /// <summary>Every internal setting of <c>ConsumerOptions</c> that is classified, at any Dekaf the suites run on.</summary>
    internal static IReadOnlyDictionary<string, DekafPropertyClass> ConsumerInternalAllClasses { get; } =
        ConsumerInternalClasses.Concat(ConsumerInternalClassesSince132).ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal);

    /// <summary><c>AdminClientOptions</c>' public settings at Dekaf 1.31.0 (37). The admin client has no group at all, and its auto-creation is a setting of the metadata layer, neutralized by the builder's last word.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> AdminClasses = Table(
        (DekafPropertyClass.Connection, "UseTls TlsConfig RemoteCertificateValidationCallback SaslMechanism SaslUsername SaslPassword SaslCredentialProvider SaslScramTokenAuth SaslScramMaxIterations GssapiConfig OAuthBearerConfig OAuthBearerTokenProvider OAuthBearerToken AwsMskIamConfig"),
        (DekafPropertyClass.Connection, "ConnectionTimeout ConnectionTimeoutMax EnableTcpKeepAlive TcpKeepAliveTime TcpKeepAliveInterval TcpKeepAliveRetryCount"),
        (DekafPropertyClass.Connection, "ClientDnsLookup BootstrapResolveTimeoutMs MetadataRecoveryStrategy MetadataClusterCheckEnabled MetadataRecoveryRebootstrapTriggerMs Proxy"),
        (DekafPropertyClass.Neutralized, "ClientId RequestTimeoutMs EnableMetricsPush ConnectionsMaxIdleMs ReconnectBackoffMs ReconnectBackoffMaxMs"),
        (DekafPropertyClass.Harmless, "RetryBackoffMs RetryBackoffMaxMs ApplicationMetrics"),
        (DekafPropertyClass.Shown, "BootstrapServers BootstrapControllers"));

    /// <summary>
    /// <c>AdminClientOptions</c>' public settings that Dekaf 1.33.0 added (absent at the 1.31.0 floor, so <see cref="A_name_in_a_class_is_a_setting_dekaf_still_has" /> does not ask for them): <c>MetadataMaxAgeMs</c>
    /// (thomhurst/Dekaf#4588), which <c>Build()</c> copies from the builder's <c>_metadataMaxAge</c>. The driver sets that field last through <c>WithMetadataMaxAge</c>, so what a callback said is replaced: neutralized.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> AdminClassesSince133 = Table(
        (DekafPropertyClass.Neutralized, "MetadataMaxAgeMs"));

    /// <summary>Every public setting of <c>AdminClientOptions</c> that is classified, at any Dekaf the suites run on.</summary>
    internal static IReadOnlyDictionary<string, DekafPropertyClass> AdminAllClasses { get; } =
        AdminClasses.Concat(AdminClassesSince133).ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal);

    /// <summary><c>AdminClientOptions</c>' internal settings: flags that say whether a value was set.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> AdminInternalClasses = Table(
        (DekafPropertyClass.Harmless, "IsReconnectBackoffMsConfigured IsReconnectBackoffMaxMsConfigured IsConnectionTimeoutMaxConfigured"));

    private static string[] Names(Type type, BindingFlags flags) =>
        [.. type.GetProperties(flags).Where(static x => x.GetIndexParameters().Length == 0).Select(static x => x.Name).Order(StringComparer.Ordinal)];

    /// <summary>Whether two settings differ: values by equality, sequences by their elements, <see langword="null" /> and an empty sequence as one.</summary>
    internal static bool Differs(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return false;
        }

        if (left is string || right is string || (left is not IEnumerable && right is not IEnumerable))
        {
            return !Equals(left, right);
        }

        object?[] leftItems = left is IEnumerable a ? [.. a.Cast<object?>()] : [];
        object?[] rightItems = right is IEnumerable b ? [.. b.Cast<object?>()] : [];

        return leftItems.Length != rightItems.Length || !leftItems.Zip(rightItems).All(static pair => Equals(pair.First, pair.Second));
    }

    [Fact]
    public void Every_public_setting_of_the_consumer_options_is_classified()
    {
        string[] unclassified = [.. Names(typeof(ConsumerOptions), Public).Except(ConsumerAllClasses.Keys, StringComparer.Ordinal)];

        unclassified.Should().BeEmpty("a ConsumerOptions setting that is in no class of ConsumerClasses (or of ConsumerClassesSince133) is a setting a callback could set that nobody has judged: read what it does, then classify it as connection, neutralized, shown, harmless or refused by Build(). Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_internal_setting_of_the_consumer_options_is_classified()
    {
        string[] unclassified = [.. Names(typeof(ConsumerOptions), Internal).Except(ConsumerInternalAllClasses.Keys, StringComparer.Ordinal)];

        unclassified.Should().BeEmpty("the internal members of ConsumerOptions are what a builder can reach beyond its public surface (Interceptors is one): classify each. Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_public_and_internal_setting_of_the_admin_options_is_classified()
    {
        string[] publicOnes = [.. Names(typeof(AdminClientOptions), Public).Except(AdminAllClasses.Keys, StringComparer.Ordinal)];
        string[] internalOnes = [.. Names(typeof(AdminClientOptions), Internal).Except(AdminInternalClasses.Keys, StringComparer.Ordinal)];

        publicOnes.Should().BeEmpty("an AdminClientOptions setting no class names: " + string.Join(", ", publicOnes));
        internalOnes.Should().BeEmpty("an internal AdminClientOptions member no class names: " + string.Join(", ", internalOnes));
    }

    [Fact]
    public void A_name_in_a_class_is_a_setting_dekaf_still_has()
    {
        // The other direction: a setting Dekaf removed or renamed is taken off the list, so the list does not keep a name that no longer guards anything.
        ConsumerClasses.Keys.Except(Names(typeof(ConsumerOptions), Public), StringComparer.Ordinal).Should().BeEmpty();
        ConsumerInternalClasses.Keys.Except(Names(typeof(ConsumerOptions), Internal), StringComparer.Ordinal).Should().BeEmpty();
        AdminClasses.Keys.Except(Names(typeof(AdminClientOptions), Public), StringComparer.Ordinal).Should().BeEmpty();
        AdminInternalClasses.Keys.Except(Names(typeof(AdminClientOptions), Internal), StringComparer.Ordinal).Should().BeEmpty();
    }

    [Fact]
    public void The_settings_a_public_view_shows_and_the_ones_dekaf_refuses_are_these()
    {
        ConsumerClasses.Where(static x => x.Value == DekafPropertyClass.Shown).Select(static x => x.Key).Order(StringComparer.Ordinal)
            .Should().Equal("BootstrapServers", "GroupId", "RecordFilter");
        ConsumerClasses.Where(static x => x.Value == DekafPropertyClass.BuildRefuses).Select(static x => x.Key).Order(StringComparer.Ordinal)
            .Should().Equal("AutoOffsetResetNewPartitions", "AutoOffsetResetNewPartitionsDuration");
        ConsumerInternalClasses.Where(static x => x.Value == DekafPropertyClass.Shown).Select(static x => x.Key).Should().Equal("Interceptors");
        AdminClasses.Where(static x => x.Value == DekafPropertyClass.Shown).Select(static x => x.Key).Order(StringComparer.Ordinal)
            .Should().Equal("BootstrapControllers", "BootstrapServers");
    }

    [Fact]
    public void A_proxy_is_a_connection_setting_of_both_clients()
    {
        // Dekaf 1.31.0 added Proxy (SOCKS5, #4264): a proxy changes who relays the bytes, never which servers (the servers are shown and checked), and the built client carries it itself (decision 5).
        ConsumerClasses["Proxy"].Should().Be(DekafPropertyClass.Connection);
        AdminClasses["Proxy"].Should().Be(DekafPropertyClass.Connection);
    }
}
