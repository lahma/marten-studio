using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

using DataStudio.Kafka.Core.Clusters;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;

namespace DataStudio.Kafka.Internal;

/// <summary><see cref="KafkaWolverineOptions" /> as <c>UseWolverineKafka</c> found them: a copy, so a later write to the host's object reaches nothing.</summary>
internal sealed class WolverineSourceSettings
{
    private WolverineSourceSettings(
        string clusterKey,
        bool includeTenants,
        IReadOnlyList<Action<string?, KafkaClusterBuilder>> hooks,
        IReadOnlyList<Type> cloudEventsSerializers,
        IReadOnlySet<string> excludedBrokers)
    {
        ClusterKey = clusterKey;
        IncludeTenants = includeTenants;
        Hooks = hooks;
        CloudEventsSerializers = cloudEventsSerializers;
        ExcludedBrokers = excludedBrokers;
    }

    /// <summary>The default transport's cluster key.</summary>
    public string ClusterKey { get; }

    /// <summary>Whether broker-per-tenant registrations are listed.</summary>
    public bool IncludeTenants { get; }

    /// <summary>The host's callbacks for each cluster's builder.</summary>
    public IReadOnlyList<Action<string?, KafkaClusterBuilder>> Hooks { get; }

    /// <summary>The serializer types the host declared to write structured CloudEvents.</summary>
    public IReadOnlyList<Type> CloudEventsSerializers { get; }

    /// <summary>The names of the brokers left out of discovery, ordinal.</summary>
    public IReadOnlySet<string> ExcludedBrokers { get; }

    /// <summary>Copies <paramref name="options" />.</summary>
    /// <param name="options">The host's options.</param>
    /// <exception cref="ArgumentException">The cluster key is not a valid one.</exception>
    public static WolverineSourceSettings Take(KafkaWolverineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!KafkaClusterKey.IsValid(options.ClusterKey))
        {
            throw new ArgumentException(
                "KafkaWolverineOptions.ClusterKey must be lower-case letters, digits and hyphens, starting with a letter or digit, at most 63 characters.",
                nameof(options));
        }

        return new WolverineSourceSettings(
            options.ClusterKey,
            options.IncludeTenants,
            [.. options.Hooks],
            [.. options.CloudEventsSerializers],
            new HashSet<string>(options.ExcludedBrokers, StringComparer.Ordinal));
    }
}

/// <summary>
/// The Kafka module's view of a Wolverine application's Kafka configuration (D43, decision 5): one cluster per Kafka transport, one per broker-per-tenant
/// registration, and each transport's topics. It reads the built <c>WolverineOptions</c> once, when the cluster registry is first built, and starts,
/// connects and writes nothing: it reads no message store, envelope table, handler graph or runtime agent, runs none of Wolverine's builder callbacks (it hands
/// the consumer and admin ones, unrun, to the driver that can run them, which checks them before anything connects) and calls no method that completes or
/// inherits configuration. Every failure is a note, never an exception.
/// </summary>
/// <param name="services">The application's services.</param>
/// <param name="settings">How the clusters are listed.</param>
internal sealed class WolverineClusterSource(IServiceProvider services, WolverineSourceSettings settings) : IKafkaClusterSource
{
    /// <summary>The source's name.</summary>
    public const string SourceName = "Wolverine";

    /// <summary>The name Wolverine gives its default Kafka transport (<c>new KafkaTransport()</c>).</summary>
    private const string DefaultProtocol = "kafka";

    /// <summary>The most consumer groups a cluster takes from discovery: the engine's own bound.</summary>
    private const int MaxConsumerGroups = KafkaClusterDefinition.MaxDiscoveredConsumerGroups;

    /// <inheritdoc />
    public string Name => SourceName;

    /// <summary>The transport type whose shape is checked before anything of it is read: Wolverine's, and a stand-in only in a test.</summary>
    internal Type TransportType { get; init; } = typeof(KafkaTransport);

    /// <inheritdoc />
    public KafkaClusterContribution Contribute()
    {
        List<KafkaContributedCluster> clusters = [];
        List<KafkaSourceNote> notes = [];
        HashSet<string> usedKeys = new(StringComparer.Ordinal);

        // Tenants are read only once the application has started: a broker-per-tenant registration has no configuration until Wolverine's runtime
        // has connected the parent, and that is part of starting. With no host lifetime registered there is nothing to wait for.
        IHostApplicationLifetime? lifetime = services.GetService<IHostApplicationLifetime>();
        bool started = lifetime is null || lifetime.ApplicationStarted.IsCancellationRequested;
        bool incomplete = !started && settings.IncludeTenants;
        bool serversPending = false;

        try
        {
            // The built options, as Wolverine registered them. Nothing is resolved that could start or connect anything.
            WolverineOptions? wolverine = services.GetService<WolverineOptions>();

            if (wolverine is null)
            {
                notes.Add(KafkaWolverineText.WolverineNotRegistered());
                return new KafkaClusterContribution(clusters, notes);
            }

            // Before any member of a KafkaTransport whose type changed in Wolverine 7 is touched (#103): a Wolverine this build cannot read is one note, never an exception.
            KafkaSourceNote? refusal = ShapeRefusal(
                TransportType,
                KafkaWolverineVersionGuard.ReleaseVersion(KafkaWolverineVersionGuard.InformationalVersion(typeof(WolverineOptions).Assembly)),
                KafkaWolverineVersionGuard.ReleaseVersion(KafkaWolverineVersionGuard.InformationalVersion(typeof(WolverineClusterSource).Assembly)));

            if (refusal is not null)
            {
                notes.Add(refusal);
                return new KafkaClusterContribution(clusters, notes);
            }

            foreach (KafkaTransport transport in wolverine.Transports.OfType<KafkaTransport>().ToArray())
            {
                serversPending |= AddTransport(clusters, notes, usedKeys, wolverine, transport, started);
            }

            incomplete |= serversPending;

            if (clusters.Count == 0 && notes.Count == 0 && !serversPending)
            {
                notes.Add(KafkaWolverineText.NoKafkaTransport());
            }
        }
        catch (Exception e)
        {
            // Never thrown from a source, cancellation included: the host's own clusters must still list.
            notes.Add(KafkaWolverineText.ReadingFailed(e.GetType().Name));
        }

        return incomplete
            ? new KafkaClusterContribution(clusters, notes, Incomplete: true, IncompleteNote: serversPending ? ClustersNote : IncompleteNote, CompleteWhen: lifetime!.ApplicationStarted)
            : new KafkaClusterContribution(clusters, notes);
    }

    /// <summary>The Settings page's sentence while the tenants are not read yet.</summary>
    internal const string IncompleteNote = KafkaWolverineText.TenantClustersListedAfterStart;

    /// <summary>The Settings page's sentence while a transport's servers are not set yet (with or without tenants pending).</summary>
    internal const string ClustersNote = KafkaWolverineText.ClustersListedAfterStart;

    /// <summary>Whether a transport has bootstrap servers on either client: the test <see cref="TryConnection" /> makes.</summary>
    private static bool HasBootstrapServers(KafkaTransport transport) =>
        !string.IsNullOrWhiteSpace(transport.ConsumerConfig.BootstrapServers) || !string.IsNullOrWhiteSpace(transport.AdminClientConfig.BootstrapServers);

    /// <summary>
    /// Whether a transport type keeps its Kafka configuration the way this build reads it: the public instance properties <c>ConsumerConfig</c>, <c>ProducerConfig</c> and
    /// <c>AdminClientConfig</c> exist and are Wolverine 7's own option types (<c>KafkaConsumerOptions</c>, <c>KafkaProducerOptions</c>, <c>KafkaAdminClientOptions</c>), compared by
    /// <see cref="Type" /> and not by name. Wolverine 6 keeps them in Confluent's. The properties are looked up by name and their types read, never invoked; the names are
    /// literals so that <c>ForbiddenWolverineCallsTests</c> can check them.
    /// </summary>
    /// <param name="transport">The transport type: <c>typeof(KafkaTransport)</c>, or a test's stand-in for another Wolverine's.</param>
    internal static bool HasWolverine7Shape(Type transport)
    {
        ArgumentNullException.ThrowIfNull(transport);

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;

        return transport.GetProperty("ConsumerConfig", flags)?.PropertyType == typeof(KafkaConsumerOptions)
            && transport.GetProperty("ProducerConfig", flags)?.PropertyType == typeof(KafkaProducerOptions)
            && transport.GetProperty("AdminClientConfig", flags)?.PropertyType == typeof(KafkaAdminClientOptions);
    }

    /// <summary>The note that says why no cluster is listed from a Wolverine whose Kafka configuration this build cannot read, or <see langword="null" /> when it can.</summary>
    /// <param name="transport">The transport type to check.</param>
    /// <param name="wolverineVersion">Wolverine's own version, as the sentence names it.</param>
    /// <param name="ownVersion">This adapter's version, as the sentence names it.</param>
    internal static KafkaSourceNote? ShapeRefusal(Type transport, string wolverineVersion, string ownVersion) =>
        HasWolverine7Shape(transport)
            ? null
            : KafkaWolverineText.ShapeRefused(wolverineVersion, ownVersion);

    /// <summary>Lists one transport, and its tenants once the application has started.</summary>
    /// <returns>
    /// <see langword="true" /> when the transport has no bootstrap servers yet and the application has not started: Wolverine sets some when it starts
    /// (<c>UseKafkaUsingNamedConnection</c>), so the transport is neither listed nor noted now and the second read lists it, whatever <c>IncludeTenants</c> says.
    /// It has taken its cluster key by then, so the two reads agree which of two brokers with one slug owns it.
    /// </returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AddTransport(
        List<KafkaContributedCluster> clusters,
        List<KafkaSourceNote> notes,
        HashSet<string> usedKeys,
        WolverineOptions wolverine,
        KafkaTransport transport,
        bool started)
    {
        bool listTenants = settings.IncludeTenants && started;

        string? broker = string.Equals(transport.Protocol, DefaultProtocol, StringComparison.Ordinal) ? null : transport.Protocol;

        // A broker the host left out is not discovered at all (#72): no cluster, topics, groups or tenants, and no note.
        if (broker is not null && settings.ExcludedBrokers.Contains(broker))
        {
            return false;
        }

        string? key = KeyFor(broker);
        string label = broker is null ? "the default Kafka transport" : "the Kafka transport '" + broker + "'";

        if (key is null)
        {
            notes.Add(KafkaWolverineText.BrokerNameMakesNoKey(broker!));
            return false;
        }

        // Two named brokers whose names make one slug: the second is not listed, and neither are its tenants, which would otherwise stand under the first's cluster.
        if (!usedKeys.Add(key))
        {
            notes.Add(KafkaWolverineText.BrokerKeyAlreadyUsed(broker!, key));
            return false;
        }

        if (!started && !HasBootstrapServers(transport))
        {
            return true;
        }

        if (!TryConnection(transport, label, notes, out KafkaNeutralConnection? connection))
        {
            return false;
        }

        WolverineTopicRead read = WolverineTopicReader.Read(transport, wolverine.ServiceName, wolverine.V6DefaultsRestored, settings.CloudEventsSerializers);
        notes.AddRange(read.Notes);

        if (read.ConsumerGroups.Count > MaxConsumerGroups)
        {
            notes.Add(KafkaWolverineText.TooManyConsumerGroups(MaxConsumerGroups, label));
        }

        clusters.Add(Build(key, tenantId: null, broker, connection, read, notes));

        if (!listTenants)
        {
            return false;
        }

        WolverineTenantProbeResult tenants = WolverineTenantProbe.Probe(transport);
        notes.AddRange(tenants.Notes);

        foreach (WolverineProbedTenant tenant in tenants.Tenants)
        {
            if (!TryConnection(tenant.Transport, "the tenant '" + tenant.TenantId + "' of " + label, notes, out KafkaNeutralConnection? tenantConnection))
            {
                continue;
            }

            // A tenant shares its parent's topology: the topics and groups found on the parent are the tenant's too (KafkaTenant.Compile).
            clusters.Add(Build(key, tenant.TenantId, broker, tenantConnection, WolverineTopicReader.ForTenant(read, transport, tenant.Transport, wolverine.ServiceName, wolverine.V6DefaultsRestored), notes));
        }

        return false;
    }

    private KafkaContributedCluster Build(
        string key,
        string? tenantId,
        string? broker,
        KafkaNeutralConnection connection,
        WolverineTopicRead read,
        List<KafkaSourceNote> notes)
    {
        KafkaClusterBuilder builder = new();
        builder.DisplayName(Truncate(broker is null ? "Wolverine" : "Wolverine · " + broker, 100));

        // The groups the listeners use are not declared here: each travels with the topic whose listener names it (KafkaDiscoveredTopic.ConsumerGroup),
        // so a topic's page reads its own group and not every group of the application (#73). A group the host declares in a callback is the host's.
        foreach (Action<string?, KafkaClusterBuilder> hook in settings.Hooks)
        {
            try
            {
                hook(broker, builder);
            }
            catch (Exception e)
            {
                notes.Add(KafkaWolverineText.ClusterCallbackThrew(e.GetType().Name));
            }
        }

        return new KafkaContributedCluster(key, tenantId, connection, builder, read.Topics, CanBeLeftOut: broker is not null);
    }

    /// <summary>
    /// The neutral connection the engine takes (D36), built from the transport's own options as copies - nothing handed over can write to Wolverine's objects - from the
    /// plain getters of Wolverine 7's <c>KafkaConsumerOptions</c> and <c>KafkaAdminClientOptions</c> (never <c>GetEffectiveConsumerConfig</c>, which writes). A transport that set bootstrap
    /// servers on only one of the two is read with the other's whole connection (its servers, TLS and SASL), because the other was never configured.
    /// A SASL mechanism the options cannot carry (GSSAPI, OAuth bearer, AWS MSK IAM: Wolverine completes those in builder callbacks, which this source hands to the Dekaf driver unrun) is carried by name on the endpoint, beside the callbacks
    /// themselves: the cluster is contributed, the Dekaf driver runs the callbacks behind its read-only check and lists it, and any other driver refuses it in <c>Validate</c> with its own sentence.
    /// What a driver makes of the connection is the driver's (the Confluent driver: <c>security.protocol</c> from TLS and SASL, <c>sasl.mechanism</c>, <c>sasl.username</c> and <c>sasl.password</c>).
    /// </summary>
    private static bool TryConnection(KafkaTransport transport, string label, List<KafkaSourceNote> notes, [NotNullWhen(true)] out KafkaNeutralConnection? connection)
    {
        connection = null;

        KafkaClientOptions consumerOptions = transport.ConsumerConfig;
        KafkaClientOptions adminOptions = transport.AdminClientConfig;

        bool hasConsumer = !string.IsNullOrWhiteSpace(consumerOptions.BootstrapServers);
        bool hasAdmin = !string.IsNullOrWhiteSpace(adminOptions.BootstrapServers);

        if (!HasBootstrapServers(transport))
        {
            notes.Add(KafkaWolverineText.NoBootstrapServers(label));
            return false;
        }

        if (!hasConsumer)
        {
            consumerOptions = adminOptions;
        }
        else if (!hasAdmin)
        {
            adminOptions = consumerOptions;
        }

        // Wolverine's own getters, composed with += by its public methods: a transport with none holds one invocation, its default no-op, so a list of more than one is the host's. The producer's is never read: the studio has no producer.
        KafkaNeutralEndpoint consumer = Endpoint(consumerOptions, HostCallback(transport.ConfigureConsumerBuilders));
        KafkaNeutralEndpoint admin = Endpoint(adminOptions, HostCallback(transport.ConfigureAdminClientBuilders));

        connection = new KafkaNeutralConnection(consumer, admin);
        return true;
    }

    /// <summary>
    /// The host's builder callback out of one of Wolverine's composed callbacks, unrun: the delegate itself when it holds more than Wolverine's default no-op, <see langword="null" /> when it holds nothing but that.
    /// </summary>
    /// <param name="composed">The transport's <c>ConfigureConsumerBuilders</c> or <c>ConfigureAdminClientBuilders</c>.</param>
    private static Delegate? HostCallback(Delegate? composed) => composed is not null && composed.GetInvocationList().Length > 1 ? composed : null;

    /// <summary>
    /// One client's connection: its servers and client id, TLS, and the SASL mechanism with its user name and password for PLAIN, SCRAM-SHA-256 and SCRAM-SHA-512; a mechanism only a callback completes (GSSAPI,
    /// OAuth bearer, AWS MSK IAM) is carried by name, with no credentials, and the host's builder callback for this client when it has one.
    /// </summary>
    private static KafkaNeutralEndpoint Endpoint(KafkaClientOptions options, Delegate? callback)
    {
        KafkaSaslMechanism mechanism = KafkaSaslMechanism.None;
        string? inCallbacks = null;

        // None is no SASL, exactly as Wolverine's own applySecurity reads it (is null or None).
        if (options.SaslMechanism is { } sasl && sasl != Dekaf.Security.Sasl.SaslMechanism.None)
        {
            KafkaSaslMechanism? mapped = sasl switch
            {
                Dekaf.Security.Sasl.SaslMechanism.Plain => KafkaSaslMechanism.Plain,
                Dekaf.Security.Sasl.SaslMechanism.ScramSha256 => KafkaSaslMechanism.ScramSha256,
                Dekaf.Security.Sasl.SaslMechanism.ScramSha512 => KafkaSaslMechanism.ScramSha512,
                _ => null,
            };

            if (mapped is null)
            {
                inCallbacks = sasl.ToString();
            }
            else
            {
                mechanism = mapped.Value;
            }
        }

        return new KafkaNeutralEndpoint(
            options.BootstrapServers,
            string.IsNullOrWhiteSpace(options.ClientId) ? null : options.ClientId,
            options.UseTls == true,
            mechanism,
            mechanism == KafkaSaslMechanism.None ? null : options.SaslUsername,
            mechanism == KafkaSaslMechanism.None ? null : options.SaslPassword)
        {
            ClientCallback = callback,
            MechanismInCallbacks = inCallbacks,
        };
    }

    /// <summary>The cluster key of a transport: the configured key, or <c>{key}-{slug}</c> for a named broker; <see langword="null" /> when the name leaves no slug.</summary>
    private string? KeyFor(string? broker)
    {
        if (broker is null)
        {
            return settings.ClusterKey;
        }

        string slug = Slug(broker);

        return slug.Length == 0 ? null : settings.ClusterKey + "-" + slug;
    }

    /// <summary>The broker's name lower-cased, each character outside <c>[a-z0-9-]</c> replaced by <c>-</c>, runs collapsed and the ends trimmed.</summary>
    internal static string Slug(string name)
    {
        StringBuilder slug = new(name.Length);

        foreach (char character in name.ToLowerInvariant())
        {
            char next = character is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? character : '-';

            if (next != '-' || (slug.Length > 0 && slug[^1] != '-'))
            {
                slug.Append(next);
            }
        }

        return slug.ToString().Trim('-');
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];
}
