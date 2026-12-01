using System.Runtime.CompilerServices;

using Confluent.Kafka;

using DataStudio.Kafka.Confluent;

namespace DataStudio.Kafka;

/// <summary>
/// The Confluent.Kafka driver of the Kafka engine (AGENTS.md D36): the calls a host that reads Kafka with Confluent.Kafka makes. A host chooses one driver; each
/// call here that adds a cluster chooses this one, as <see cref="UseConfluent" /> does, and a second, different driver is refused.
/// </summary>
public static class KafkaConfluentExtensions
{
    /// <summary>
    /// Reads Kafka with Confluent.Kafka. Needed once, by a host that adds its clusters another way (a Wolverine application's, through <c>UseWolverineKafka()</c>), and
    /// harmless beside <c>AddCluster</c>, which does the same. Called again, it changes nothing but the options it is given.
    /// </summary>
    /// <param name="options">The Kafka module's options: <c>services.AddKafka(k =&gt; k.UseConfluent())</c>.</param>
    /// <param name="configure">The driver's options.</param>
    /// <returns>These options.</returns>
    /// <exception cref="InvalidOperationException">Another driver was chosen, or DataStudio.Kafka.Core is not the build this DataStudio.Kafka.Confluent was packed with.</exception>
    public static KafkaEngineOptions UseConfluent(this KafkaEngineOptions options, Action<KafkaConfluentOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Names only KafkaEngineOptions, which is public: everything of DataStudio.Kafka.Core's internals is behind the guards (KafkaConfluentVersionGuardTests).
        KafkaConfluentVersionGuard.Ensure();
        ConfluentClientGuard.Ensure();

        return Choose(options, configure);
    }

    /// <summary>Adds a cluster from the host's own client configuration (a consumer, admin or producer config all work), and reads Kafka with Confluent.Kafka.</summary>
    /// <param name="options">The Kafka module's options.</param>
    /// <param name="key">The cluster's key: lower-case letters, digits and hyphens, at most 63 characters. It travels in the address.</param>
    /// <param name="config">The host's configuration, cloned now.</param>
    /// <param name="configure">Describes the cluster and its topics.</param>
    /// <returns>These options.</returns>
    public static KafkaEngineOptions AddCluster(this KafkaEngineOptions options, string key, ClientConfig config, Action<KafkaClusterBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(config);

        KafkaConfluentVersionGuard.Ensure();
        ConfluentClientGuard.Ensure();

        return Add(options, key, config, config, configure);
    }

    /// <summary>Adds a cluster from a host that keeps both a consumer and an admin configuration, as Wolverine's Kafka transport did, and reads Kafka with Confluent.Kafka.</summary>
    /// <param name="options">The Kafka module's options.</param>
    /// <param name="key">The cluster's key: lower-case letters, digits and hyphens, at most 63 characters.</param>
    /// <param name="consumerConfig">The host's consumer configuration, cloned now.</param>
    /// <param name="adminConfig">The host's admin configuration, cloned now.</param>
    /// <param name="configure">Describes the cluster and its topics.</param>
    /// <returns>These options.</returns>
    public static KafkaEngineOptions AddCluster(
        this KafkaEngineOptions options,
        string key,
        ConsumerConfig consumerConfig,
        AdminClientConfig adminConfig,
        Action<KafkaClusterBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(consumerConfig);
        ArgumentNullException.ThrowIfNull(adminConfig);

        KafkaConfluentVersionGuard.Ensure();
        ConfluentClientGuard.Ensure();

        return Add(options, key, consumerConfig, adminConfig, configure);
    }

    /// <summary>
    /// The hook that gives the engine's own clients an OAuth bearer token when librdkafka asks for one. It is applied to the
    /// engine's admin client and scan consumers and to nothing else; the Confluent driver runs none of the host's own builder delegates (D37). A
    /// handler that throws is caught and reported to librdkafka as a failed refresh.
    /// </summary>
    /// <param name="builder">The cluster's builder.</param>
    /// <param name="handler">The refresh handler; sets the token with <c>OAuthBearerSetToken</c> on the client it is given.</param>
    /// <returns>This builder.</returns>
    public static KafkaClusterBuilder OAuthBearerTokenRefresh(this KafkaClusterBuilder builder, Action<IClient, string> handler)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(handler);

        KafkaConfluentVersionGuard.Ensure();

        return Store(builder, handler);
    }

    /// <summary>The bodies below name the engine's internals, so they run only after the version guard has passed.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static KafkaEngineOptions Choose(KafkaEngineOptions options, Action<KafkaConfluentOptions>? configure)
    {
        ConfluentDriver driver = (ConfluentDriver)options.UseDriver(new ConfluentDriver());
        configure?.Invoke(driver.Options);
        return options;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static KafkaEngineOptions Add(
        KafkaEngineOptions options,
        string key,
        IEnumerable<KeyValuePair<string, string>> consumer,
        IEnumerable<KeyValuePair<string, string>> admin,
        Action<KafkaClusterBuilder>? configure)
    {
        Choose(options, configure: null);
        return options.AddRegistration(key, new ConfluentConnection(consumer, admin), configure);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static KafkaClusterBuilder Store(KafkaClusterBuilder builder, Action<IClient, string> handler)
    {
        builder.DriverState = new ConfluentClusterState(handler);
        return builder;
    }
}
