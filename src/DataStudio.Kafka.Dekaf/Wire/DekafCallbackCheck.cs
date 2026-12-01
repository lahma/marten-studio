using System.Collections;
using System.Reflection;

using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Metadata;

using Microsoft.Extensions.Logging;

using DekafConsumerBuilder = global::Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>What the read-only check does with one setting of a client's options (D37).</summary>
internal enum DekafPropertyClass
{
    /// <summary>How the client reaches the cluster: a callback may set it, and the driver leaves it as the callback made it (TLS, SASL, timeouts, DNS).</summary>
    Connection,

    /// <summary>A setting the driver makes last, after the callback, so what the callback said is replaced (D37, D41).</summary>
    Override,

    /// <summary>A setting that cannot make the read write or cost more while the client has no group, no interceptor and no filter, whatever the callback sets.</summary>
    Harmless,

    /// <summary>A setting that makes the client write, read other than what the engine asked, or cost more than D41 bounds, and that the driver cannot undo: a callback that changes it refuses the cluster.</summary>
    Refuse,
}

/// <summary>Why a cluster's builder callback was refused: a kind, never a value or an exception's message, because a message can hold a secret.</summary>
internal enum DekafRefusalKind
{
    /// <summary>The client has a group id or a group instance id.</summary>
    Group,

    /// <summary>The client has an interceptor.</summary>
    Interceptor,

    /// <summary>The client has a record filter.</summary>
    RecordFilter,

    /// <summary>The client would connect to servers other than the cluster's.</summary>
    OtherServers,

    /// <summary>The client subscribes to topics.</summary>
    Subscription,

    /// <summary>The client sets an offset reset for newly expanded partitions (KIP-1327), which Dekaf refuses to combine with the manual assignment every scan makes.</summary>
    NewPartitionsReset,

    /// <summary>The client has a setting the driver cannot override and the read-only clients never take: <see cref="DekafRefusal.Detail" /> is the setting's name.</summary>
    Setting,

    /// <summary>The callback threw: <see cref="DekafRefusal.Detail" /> is the exception's type.</summary>
    Threw,

    /// <summary>Dekaf's own <c>Build()</c> refused the options the callback built, which the callback did not throw: <see cref="DekafRefusal.Detail" /> is the exception's type.</summary>
    BuildRefused,

    /// <summary>The built client's options cannot be read by this Dekaf.</summary>
    Unreadable,

    /// <summary>The callback is not an <c>Action</c> of the builder the driver builds.</summary>
    WrongType,
}

/// <summary>A refusal: the kind and, for two kinds, the one name that says which.</summary>
/// <param name="Kind">What was refused.</param>
/// <param name="Detail">The setting's name or the exception's type name, for <see cref="DekafRefusalKind.Setting" />, <see cref="DekafRefusalKind.Threw" /> and <see cref="DekafRefusalKind.BuildRefused" />.</param>
internal sealed record DekafRefusal(DekafRefusalKind Kind, string? Detail = null)
{
    /// <summary>The code an error value carries: <c>CallbackRefused</c> and the kind.</summary>
    public string Code => "CallbackRefused" + Kind;
}

/// <summary>The refusal of a cluster's builder callback, as the exception a client's construction raises; the wire turns it into a value.</summary>
internal sealed class DekafCallbackRefusedException : Exception
{
    /// <summary>Creates the exception for a refusal.</summary>
    /// <param name="refusal">The refusal.</param>
    public DekafCallbackRefusedException(DekafRefusal refusal)
        : base(refusal?.Code)
    {
        Refusal = refusal!;
    }

    /// <summary>The refusal.</summary>
    public DekafRefusal Refusal { get; }
}

/// <summary>What the driver builds an admin client from when a callback shaped it: the options (the callback's, with the driver's overrides applied) and the metadata layer's.</summary>
/// <param name="Options">The options the client is constructed with, and the fresh-metadata pool's connection is made from.</param>
/// <param name="Metadata">The metadata layer's options: auto-creation off.</param>
/// <param name="FreshMetadata">The options of the fresh-metadata pool's manager: as <paramref name="Metadata" />, with no background refresh.</param>
internal sealed record DekafAdminBuild(AdminClientOptions Options, MetadataOptions Metadata, MetadataOptions FreshMetadata);

/// <summary>
/// The read-only check of a cluster's builder callback (D37, decision 6 of 360-C). A callback runs on Dekaf's own builder, after the neutral connection and before the driver's overrides; the check then
/// reads the options the builder built, before the client connects, and refuses the cluster for everything that would make a read write or cost more than D41 bounds. <b>It fails closed</b>: every public
/// setting of <see cref="ConsumerOptions" /> and of <see cref="AdminClientOptions" /> is classified (<see cref="DekafPropertyClass" />), a setting that is not, or is classified <see cref="DekafPropertyClass.Refuse" />,
/// refuses the cluster when it differs from a reference built the same way without the callback, and <c>DekafCallbackClassificationTests</c> fails on a setting of a later Dekaf that is in neither list.
/// </summary>
internal static class DekafCallbackCheck
{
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
    /// <see cref="ConsumerOptions" />' public settings, each classified (Dekaf 1.30.0's 78). The reasons: connection settings are the callback's (TLS, SASL, timeouts); an override is set last by
    /// <see cref="DekafConsumerSettings.CreateBuilder" />; a setting is harmless when the consumer has no group (commit, rebalance and poll settings are read only by a group member, and the scan reads raw
    /// batches, so deserializers and the retry policy never run) or is a fetch tuning bounded by the overridden sizes; the refused ones are a group, a record filter, other servers and an offset reset for new partitions (KIP-1327), which makes every manual assign throw. A rebalance
    /// listener is an override because Dekaf calls one that implements <c>IPartitionStopListener</c> from the close of any consumer, groupless too, which would run the host's code at the end of every scan; adaptive fetch
    /// sizing is an override because the driver replaces its options with bounds that are the engine's own sizes, which no builder call can turn off but this makes inert (D41).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerClasses = Table(
        (DekafPropertyClass.Connection, "UseTls TlsConfig RemoteCertificateValidationCallback SaslMechanism SaslUsername SaslPassword SaslCredentialProvider SaslScramTokenAuth SaslScramMaxIterations GssapiConfig OAuthBearerConfig OAuthBearerTokenProvider AwsMskIamConfig"),
        (DekafPropertyClass.Connection, "ConnectionTimeout ConnectionTimeoutMax EnableTcpKeepAlive TcpKeepAliveTime TcpKeepAliveInterval TcpKeepAliveRetryCount SocketSendBufferBytes SocketReceiveBufferBytes"),
        (DekafPropertyClass.Connection, "ClientDnsLookup RequestTimeoutMs MetadataRecoveryStrategy MetadataClusterCheckEnabled MetadataRecoveryRebootstrapTriggerMs"),
        (DekafPropertyClass.Override, "ClientId AutoOffsetReset IsolationLevel EnablePartitionEof AllowAutoCreateTopics EnableMetricsPush RebalanceListener ConsumerAwareRebalanceListener EnableAdaptiveFetchSizing AdaptiveFetchSizingOptions"),
        (DekafPropertyClass.Override, "FetchMaxBytes MaxPartitionFetchBytes QueuedMaxMessagesKbytes FetchBufferMemoryBytes PrefetchPipelineDepth ConnectionsPerBroker EnableAdaptiveConnections MaxConnectionsPerBroker CheckCrcs"),
        (DekafPropertyClass.Override, "DefaultApiTimeoutMs BootstrapResolveTimeoutMs ConnectionsMaxIdleMs ReconnectBackoffMs ReconnectBackoffMaxMs"),
        (DekafPropertyClass.Harmless, "GroupRemoteAssignor ClientRack OffsetCommitMode AutoCommitIntervalMs EnableAutoOffsetStore OffsetStoreTiming SessionTimeoutMs HeartbeatIntervalMs RebalanceTimeoutMs"),
        (DekafPropertyClass.Harmless, "AutoOffsetResetDuration MaxPollRecords MaxPollIntervalMs"),
        (DekafPropertyClass.Harmless, "PartitionStopTimeout CommitObserver RetryPolicy RetryBackoffMs RetryBackoffMaxMs ApplicationMetrics"),
        (DekafPropertyClass.Harmless, "FetchMinBytes FetchMaxWaitMs EnableFetchSessions QueuedMinMessages"),
        (DekafPropertyClass.Refuse, "BootstrapServers GroupId GroupInstanceId RecordFilter AutoOffsetResetNewPartitions AutoOffsetResetNewPartitionsDuration"));

    /// <summary><see cref="ConsumerOptions" />' internal settings, classified the same way (what a callback can reach through a builder): <c>Interceptors</c> is the one that makes a client run a host's code.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> ConsumerInternalClasses = Table(
        (DekafPropertyClass.Refuse, "Interceptors"),
        (DekafPropertyClass.Harmless, "AdditionalRebalanceListeners DnsResolver IsAutoTuned IsReconnectBackoffMsConfigured IsReconnectBackoffMaxMsConfigured IsConnectionTimeoutMaxConfigured"));

    /// <summary><see cref="AdminClientOptions" />' public settings, each classified (Dekaf 1.30.0's 36).</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> AdminClasses = Table(
        (DekafPropertyClass.Connection, "UseTls TlsConfig RemoteCertificateValidationCallback SaslMechanism SaslUsername SaslPassword SaslCredentialProvider SaslScramTokenAuth SaslScramMaxIterations GssapiConfig OAuthBearerConfig OAuthBearerTokenProvider OAuthBearerToken AwsMskIamConfig"),
        (DekafPropertyClass.Connection, "ConnectionTimeout ConnectionTimeoutMax EnableTcpKeepAlive TcpKeepAliveTime TcpKeepAliveInterval TcpKeepAliveRetryCount"),
        (DekafPropertyClass.Connection, "ClientDnsLookup BootstrapResolveTimeoutMs MetadataRecoveryStrategy MetadataClusterCheckEnabled MetadataRecoveryRebootstrapTriggerMs"),
        (DekafPropertyClass.Override, "ClientId RequestTimeoutMs EnableMetricsPush ConnectionsMaxIdleMs ReconnectBackoffMs ReconnectBackoffMaxMs"),
        (DekafPropertyClass.Harmless, "RetryBackoffMs RetryBackoffMaxMs ApplicationMetrics"),
        (DekafPropertyClass.Refuse, "BootstrapServers BootstrapControllers"));

    /// <summary><see cref="AdminClientOptions" />' internal settings: flags that say whether a value was set.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafPropertyClass> AdminInternalClasses = Table(
        (DekafPropertyClass.Harmless, "IsReconnectBackoffMsConfigured IsReconnectBackoffMaxMsConfigured IsConnectionTimeoutMaxConfigured"));

    /// <summary>The kind a refused setting is reported as.</summary>
    internal static DekafRefusal Refusal(string property) => property switch
    {
        "GroupId" or "GroupInstanceId" => new DekafRefusal(DekafRefusalKind.Group),
        "RecordFilter" => new DekafRefusal(DekafRefusalKind.RecordFilter),
        "Interceptors" => new DekafRefusal(DekafRefusalKind.Interceptor),
        "AutoOffsetResetNewPartitions" or "AutoOffsetResetNewPartitionsDuration" => new DekafRefusal(DekafRefusalKind.NewPartitionsReset),
        "BootstrapServers" or "BootstrapControllers" => new DekafRefusal(DekafRefusalKind.OtherServers),
        _ => new DekafRefusal(DekafRefusalKind.Setting, property),
    };

    /// <summary>
    /// Checks the consumer a callback shaped: builds it (it connects to nothing), reads its options, compares them with a reference built the same way without the callback, and disposes both.
    /// </summary>
    /// <param name="settings">The consumer's settings; <see cref="DekafEndpoint.Callback" /> is set.</param>
    /// <param name="loggerFactory">The logger factory the clients are built with.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckConsumer(DekafConsumerSettings settings, ILoggerFactory loggerFactory)
    {
        IKafkaConsumer<string, byte[]> probe;

        try
        {
            probe = BuildConsumer(settings, loggerFactory);
        }
        catch (DekafCallbackRefusedException exception)
        {
            return exception.Refusal;
        }

        try
        {
            return CheckBuilt(probe, settings, loggerFactory);
        }
        finally
        {
            DisposeQuietly(probe);
        }
    }

    /// <summary>
    /// Runs a cluster's callback on a consumer builder and builds the consumer (it connects to nothing), telling apart what went wrong: an exception from the callback (or from the driver's own settings) is
    /// <see cref="DekafRefusalKind.Threw" />, and an exception from Dekaf's <c>Build()</c> of what the callback built (Dekaf validates its options there) is <see cref="DekafRefusalKind.BuildRefused" />. Each names the exception's
    /// type and never its message, which can hold a secret.
    /// </summary>
    /// <param name="settings">The consumer's settings; <see cref="DekafEndpoint.Callback" /> is set.</param>
    /// <param name="loggerFactory">The logger factory the client is built with.</param>
    /// <returns>The consumer, built and not connected.</returns>
    /// <exception cref="DekafCallbackRefusedException">The callback was refused, or Dekaf refused what it built.</exception>
    internal static IKafkaConsumer<string, byte[]> BuildConsumer(DekafConsumerSettings settings, ILoggerFactory loggerFactory)
    {
        DekafConsumerBuilder builder;

        try
        {
            builder = settings.CreateBuilder(loggerFactory);
        }
        catch (DekafCallbackRefusedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Threw, exception.GetType().Name));
        }

        try
        {
            return builder.Build();
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.BuildRefused, exception.GetType().Name));
        }
    }

    /// <summary>The admin twin of <see cref="BuildConsumer" />: the callback runs in one <c>try</c> and Dekaf's <c>Build()</c> in another.</summary>
    private static AdminClient BuildAdminProbe(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        AdminClientBuilder builder;

        try
        {
            builder = settings.CreateBuilder(loggerFactory);
        }
        catch (DekafCallbackRefusedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Threw, exception.GetType().Name));
        }

        try
        {
            return builder.Build() as AdminClient ?? throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Unreadable));
        }
        catch (DekafCallbackRefusedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.BuildRefused, exception.GetType().Name));
        }
    }

    /// <summary>
    /// Checks a consumer a callback shaped and a builder has built but not connected: the scan reader runs this between <c>Build()</c> and <c>InitializeAsync</c>, so a refused consumer never reaches the cluster.
    /// </summary>
    /// <param name="built">The built consumer.</param>
    /// <param name="settings">The settings it was built from.</param>
    /// <param name="loggerFactory">The logger factory a reference is built with.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckBuilt(IKafkaConsumer<string, byte[]> built, DekafConsumerSettings settings, ILoggerFactory loggerFactory)
    {
        if (!DekafBuiltOptions.TryReadConsumer(built, out DekafConsumerView? view))
        {
            return new DekafRefusal(DekafRefusalKind.Unreadable);
        }

        // The public views first: a group is what makes a scan consumer commit (measured: a callback's group id with auto-commit left a group with offsets on the broker).
        if (built is IConsumerCommitConfiguration { HasConsumerGroup: true } || !string.IsNullOrEmpty(view.Options.GroupId) || !string.IsNullOrEmpty(view.Options.GroupInstanceId))
        {
            return new DekafRefusal(DekafRefusalKind.Group);
        }

        if (view.Interceptors is { Count: > 0 })
        {
            return new DekafRefusal(DekafRefusalKind.Interceptor);
        }

        if (built.Subscription.Count > 0 || built.SubscriptionPattern is not null)
        {
            return new DekafRefusal(DekafRefusalKind.Subscription);
        }

        // The reference: the same settings with no callback, so that what differs is what the callback did.
        DekafConsumerSettings plain = settings with { Endpoint = settings.Endpoint with { Callback = null } };
        IKafkaConsumer<string, byte[]> reference;

        try
        {
            reference = plain.CreateBuilder(loggerFactory).Build();
        }
        catch (Exception)
        {
            return new DekafRefusal(DekafRefusalKind.Unreadable);
        }

        try
        {
            if (!DekafBuiltOptions.TryReadConsumer(reference, out DekafConsumerView? baseline))
            {
                return new DekafRefusal(DekafRefusalKind.Unreadable);
            }

            return FirstDifference(view.Options, baseline.Options, ConsumerClasses);
        }
        finally
        {
            DisposeQuietly(reference);
        }
    }

    /// <summary>
    /// Builds the admin client a callback shaped, reads its options, checks them, and returns what the real client is constructed from. The builder cannot say two things the driver needs (no auto-creation on the metadata
    /// layer, and the engine's request timeout), so the client is constructed by hand from a copy of the probe's options, as it is today.
    /// </summary>
    /// <param name="settings">The admin settings; <see cref="DekafEndpoint.Callback" /> is set.</param>
    /// <param name="loggerFactory">The logger factory the clients are built with.</param>
    /// <exception cref="DekafCallbackRefusedException">The callback was refused.</exception>
    public static DekafAdminBuild BuildAdmin(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        AdminClient probe = BuildAdminProbe(settings, loggerFactory);

        try
        {
            if (!DekafBuiltOptions.TryReadAdmin(probe, out AdminClientOptions? read))
            {
                throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Unreadable));
            }

            DekafAdminSettings plain = settings with { Endpoint = settings.Endpoint with { Callback = null } };
            AdminClient reference;

            try
            {
                reference = plain.CreateBuilder(loggerFactory).Build() as AdminClient ?? throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Unreadable));
            }
            catch (DekafCallbackRefusedException)
            {
                throw;
            }
            catch (Exception)
            {
                // Fail closed: a reference (no callback runs on it) that cannot be built where the probe could be cannot be compared with it, so the probe's options cannot be checked: a refusal, never an exception out of Validate.
                throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Unreadable));
            }

            AdminClientOptions baseline;

            try
            {
                if (!DekafBuiltOptions.TryReadAdmin(reference, out AdminClientOptions? readReference))
                {
                    throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Unreadable));
                }

                baseline = readReference;
            }
            finally
            {
                DisposeQuietly(reference);
            }

            if (FirstDifference(read, baseline, AdminClasses) is { } refusal)
            {
                throw new DekafCallbackRefusedException(refusal);
            }

            AdminClientOptions copy = Copy(read, settings.RequestTimeoutMs);

            return new DekafAdminBuild(
                copy,
                MetadataOf(copy, background: true),
                MetadataOf(copy, background: false));
        }
        finally
        {
            DisposeQuietly(probe);
        }
    }

    /// <summary>
    /// A copy of <paramref name="source" /> with the engine's request timeout: every public setting named, so that a setting a later Dekaf adds is not silently dropped (<c>DekafCallbackClassificationTests.The_copy_of_the_admin_options_names_every_setting</c> fails on one this
    /// initializer does not name). <c>AdminClientOptions</c> is init-only, and the builder has no call for the request timeout.
    /// </summary>
    /// <param name="source">The options the probe was built with.</param>
    /// <param name="requestTimeoutMs">The engine's request timeout.</param>
    internal static AdminClientOptions Copy(AdminClientOptions source, int requestTimeoutMs) => new()
    {
        BootstrapServers = source.BootstrapServers,
        BootstrapControllers = source.BootstrapControllers,
        ClientId = source.ClientId,
        RequestTimeoutMs = requestTimeoutMs,
        RetryBackoffMs = source.RetryBackoffMs,
        RetryBackoffMaxMs = source.RetryBackoffMaxMs,
        ReconnectBackoffMs = source.ReconnectBackoffMs,
        ReconnectBackoffMaxMs = source.ReconnectBackoffMaxMs,
        ConnectionsMaxIdleMs = source.ConnectionsMaxIdleMs,
        ConnectionTimeout = source.ConnectionTimeout,
        ConnectionTimeoutMax = source.ConnectionTimeoutMax,
        EnableTcpKeepAlive = source.EnableTcpKeepAlive,
        TcpKeepAliveTime = source.TcpKeepAliveTime,
        TcpKeepAliveInterval = source.TcpKeepAliveInterval,
        TcpKeepAliveRetryCount = source.TcpKeepAliveRetryCount,
        UseTls = source.UseTls,
        TlsConfig = source.TlsConfig,
        RemoteCertificateValidationCallback = source.RemoteCertificateValidationCallback,
        SaslMechanism = source.SaslMechanism,
        SaslUsername = source.SaslUsername,
        SaslPassword = source.SaslPassword,
        SaslCredentialProvider = source.SaslCredentialProvider,
        SaslScramTokenAuth = source.SaslScramTokenAuth,
        SaslScramMaxIterations = source.SaslScramMaxIterations,
        GssapiConfig = source.GssapiConfig,
        OAuthBearerConfig = source.OAuthBearerConfig,
        OAuthBearerTokenProvider = source.OAuthBearerTokenProvider,
        OAuthBearerToken = source.OAuthBearerToken,
        AwsMskIamConfig = source.AwsMskIamConfig,
        MetadataRecoveryStrategy = source.MetadataRecoveryStrategy,
        MetadataClusterCheckEnabled = source.MetadataClusterCheckEnabled,
        MetadataRecoveryRebootstrapTriggerMs = source.MetadataRecoveryRebootstrapTriggerMs,
        ClientDnsLookup = source.ClientDnsLookup,
        BootstrapResolveTimeoutMs = source.BootstrapResolveTimeoutMs,
        ApplicationMetrics = source.ApplicationMetrics,
        EnableMetricsPush = source.EnableMetricsPush,
    };

    /// <summary>The metadata layer's options the way <c>AdminClient</c> derives them from its own, with auto-creation off (the one thing the builder cannot say).</summary>
    private static MetadataOptions MetadataOf(AdminClientOptions options, bool background) => new()
    {
        AllowAutoTopicCreation = false,
        EnableBackgroundRefresh = background,
        MetadataRecoveryStrategy = options.MetadataRecoveryStrategy,
        MetadataClusterCheckEnabled = options.MetadataClusterCheckEnabled,
        RetryBackoffMs = options.RetryBackoffMs,
        RetryBackoffMaxMs = options.RetryBackoffMaxMs,
        MetadataRecoveryRebootstrapTriggerMs = options.MetadataRecoveryRebootstrapTriggerMs,
        ClientDnsLookup = options.ClientDnsLookup,
        BootstrapResolveTimeoutMs = options.BootstrapResolveTimeoutMs,
    };

    /// <summary>The first public setting the callback changed that is refused or unclassified, or <see langword="null" />.</summary>
    private static DekafRefusal? FirstDifference<T>(T built, T reference, IReadOnlyDictionary<string, DekafPropertyClass> classes)
        where T : class
    {
        foreach (PropertyInfo property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || (classes.TryGetValue(property.Name, out DekafPropertyClass @class) && @class != DekafPropertyClass.Refuse))
            {
                continue;
            }

            if (Differs(property.GetValue(built), property.GetValue(reference)))
            {
                return Refusal(property.Name);
            }
        }

        return null;
    }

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

    private static void DisposeQuietly(object? client)
    {
        try
        {
            switch (client)
            {
                case IAsyncDisposable asyncDisposable:
                    asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
        catch (Exception)
        {
            // A probe that was never connected has nothing to say when it is disposed.
        }
    }
}
