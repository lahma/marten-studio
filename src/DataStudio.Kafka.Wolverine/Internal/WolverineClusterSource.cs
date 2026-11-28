using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

using Confluent.Kafka;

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
/// connects and writes nothing: it reads no message store, envelope table, handler graph or runtime agent, runs none of Wolverine's builder callbacks
/// and calls no method that completes or inherits configuration. Every failure is a note, never an exception.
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
        bool incomplete = settings.IncludeTenants && !started;

        try
        {
            // The built options, as Wolverine registered them. Nothing is resolved that could start or connect anything.
            WolverineOptions? wolverine = services.GetService<WolverineOptions>();

            if (wolverine is null)
            {
                notes.Add(new KafkaSourceNote("clusters", "Wolverine is not registered in this application", "Wolverine is not registered in this application, so no cluster was listed."));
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
                AddTransport(clusters, notes, usedKeys, wolverine, transport, listTenants: settings.IncludeTenants && started);
            }

            if (clusters.Count == 0 && notes.Count == 0)
            {
                notes.Add(new KafkaSourceNote("clusters", "Wolverine has no Kafka transport", "Wolverine has no Kafka transport in this application, so no cluster was listed."));
            }
        }
        catch (Exception e)
        {
            // Never thrown from a source, cancellation included: the host's own clusters must still list.
            notes.Add(new KafkaSourceNote("clusters", "reading Wolverine's configuration failed (" + e.GetType().Name + ")", "Reading Wolverine's configuration failed (" + e.GetType().Name + "), so some clusters were not listed."));
        }

        return incomplete
            ? new KafkaClusterContribution(clusters, notes, Incomplete: true, IncompleteNote: IncompleteNote, CompleteWhen: lifetime!.ApplicationStarted)
            : new KafkaClusterContribution(clusters, notes);
    }

    /// <summary>The Settings page's sentence while the tenants are not read yet.</summary>
    internal const string IncompleteNote = "Tenant clusters are listed once the application has started.";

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
            : new KafkaSourceNote(
                "clusters",
                "this Wolverine version keeps its Kafka configuration in a form Data Studio cannot read",
                "Wolverine " + wolverineVersion + " keeps its Kafka configuration in a form Data Studio " + ownVersion + " cannot read, so no cluster was listed.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddTransport(
        List<KafkaContributedCluster> clusters,
        List<KafkaSourceNote> notes,
        HashSet<string> usedKeys,
        WolverineOptions wolverine,
        KafkaTransport transport,
        bool listTenants)
    {
        string? broker = string.Equals(transport.Protocol, DefaultProtocol, StringComparison.Ordinal) ? null : transport.Protocol;

        // A broker the host left out is not discovered at all (#72): no cluster, topics, groups or tenants, and no note.
        if (broker is not null && settings.ExcludedBrokers.Contains(broker))
        {
            return;
        }

        string? key = KeyFor(broker);
        string label = broker is null ? "the default Kafka transport" : "the Kafka transport '" + broker + "'";

        if (key is null)
        {
            notes.Add(new KafkaSourceNote("a cluster", "its broker name makes no cluster key", "The Kafka transport '" + broker + "' was not listed: its name makes no cluster key."));
            return;
        }

        // Two named brokers whose names make one slug: the second is not listed, and neither are its tenants, which would otherwise stand under the first's cluster.
        if (!usedKeys.Add(key))
        {
            notes.Add(new KafkaSourceNote("a cluster", "its key is already used", "The Kafka transport '" + broker + "' was not listed: its name makes the cluster key '" + key + "', which another transport has."));
            return;
        }

        if (!TryConfigs(transport, label, notes, out ConsumerConfig? consumer, out AdminClientConfig? admin))
        {
            return;
        }

        WolverineTopicRead read = WolverineTopicReader.Read(transport, wolverine.ServiceName, settings.CloudEventsSerializers);
        notes.AddRange(read.Notes);

        if (read.ConsumerGroups.Count > MaxConsumerGroups)
        {
            notes.Add(new KafkaSourceNote(
                "consumer groups",
                "there are more than " + MaxConsumerGroups + " of them",
                "Only the first " + MaxConsumerGroups + " consumer groups of " + label + ", by name, are shown with lag."));
        }

        clusters.Add(Build(key, tenantId: null, broker, consumer, admin, read, notes));

        if (!listTenants)
        {
            return;
        }

        WolverineTenantProbeResult tenants = WolverineTenantProbe.Probe(transport);
        notes.AddRange(tenants.Notes);

        foreach (WolverineProbedTenant tenant in tenants.Tenants)
        {
            if (!TryConfigs(tenant.Transport, "the tenant '" + tenant.TenantId + "' of " + label, notes, out ConsumerConfig? tenantConsumer, out AdminClientConfig? tenantAdmin))
            {
                continue;
            }

            // A tenant shares its parent's topology: the topics and groups found on the parent are the tenant's too (KafkaTenant.Compile).
            clusters.Add(Build(key, tenant.TenantId, broker, tenantConsumer, tenantAdmin, read, notes));
        }
    }

    private KafkaContributedCluster Build(
        string key,
        string? tenantId,
        string? broker,
        ConsumerConfig consumer,
        AdminClientConfig admin,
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
                notes.Add(new KafkaSourceNote(
                    "a cluster callback",
                    "it threw (" + e.GetType().Name + ")",
                    "A Cluster callback threw (" + e.GetType().Name + "), so the rest of what it set for this cluster was not applied."));
            }
        }

        return new KafkaContributedCluster(key, tenantId, consumer, admin, builder, read.Topics, CanBeLeftOut: broker is not null);
    }

    /// <summary>
    /// The Confluent configuration the engine takes, built from the transport's own options as copies - nothing handed over can write to Wolverine's objects - from the
    /// plain getters of Wolverine 7's <c>KafkaConsumerOptions</c> and <c>KafkaAdminClientOptions</c> (never <c>GetEffectiveConsumerConfig</c>, which writes). A transport that set bootstrap
    /// servers on only one of the two is read with the other's whole connection (its servers, TLS and SASL), because the other was never configured.
    /// A SASL mechanism the options cannot carry (GSSAPI, OAuth bearer, AWS MSK IAM: Wolverine configures those in builder callbacks, which are never run) leaves the cluster unlisted, with a note.
    /// </summary>
    private static bool TryConfigs(KafkaTransport transport, string label, List<KafkaSourceNote> notes, out ConsumerConfig consumer, out AdminClientConfig admin)
    {
        consumer = new ConsumerConfig();
        admin = new AdminClientConfig();

        KafkaClientOptions consumerOptions = transport.ConsumerConfig;
        KafkaClientOptions adminOptions = transport.AdminClientConfig;

        bool hasConsumer = !string.IsNullOrWhiteSpace(consumerOptions.BootstrapServers);
        bool hasAdmin = !string.IsNullOrWhiteSpace(adminOptions.BootstrapServers);

        if (!hasConsumer && !hasAdmin)
        {
            notes.Add(new KafkaSourceNote("a cluster", "it has no bootstrap servers", "Wolverine's " + label + " has no bootstrap servers, so it was not listed."));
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

        return TryConnection(consumerOptions, consumer, label, notes) && TryConnection(adminOptions, admin, label, notes);
    }

    /// <summary>
    /// One client's connection: <c>bootstrap.servers</c> and <c>client.id</c>, and <c>security.protocol</c> from TLS and SASL - <c>SASL_SSL</c> for both, <c>SSL</c> for TLS alone,
    /// <c>SASL_PLAINTEXT</c> for SASL alone, <c>PLAINTEXT</c> for neither - with <c>sasl.mechanism</c>, <c>sasl.username</c> and <c>sasl.password</c> for PLAIN, SCRAM-SHA-256 and SCRAM-SHA-512.
    /// </summary>
    private static bool TryConnection(KafkaClientOptions options, ClientConfig target, string label, List<KafkaSourceNote> notes)
    {
        Confluent.Kafka.SaslMechanism? mechanism = null;

        // None is no SASL, exactly as Wolverine's own applySecurity reads it (is null or None).
        if (options.SaslMechanism is { } sasl && sasl != Dekaf.Security.Sasl.SaslMechanism.None)
        {
            mechanism = sasl switch
            {
                Dekaf.Security.Sasl.SaslMechanism.Plain => Confluent.Kafka.SaslMechanism.Plain,
                Dekaf.Security.Sasl.SaslMechanism.ScramSha256 => Confluent.Kafka.SaslMechanism.ScramSha256,
                Dekaf.Security.Sasl.SaslMechanism.ScramSha512 => Confluent.Kafka.SaslMechanism.ScramSha512,
                _ => null,
            };

            if (mechanism is null)
            {
                string name = sasl.ToString();
                notes.Add(new KafkaSourceNote(
                    "a cluster",
                    "it authenticates with " + name + ", which Wolverine configures in builder callbacks",
                    "Wolverine's " + label + " authenticates with " + name + ", which Wolverine configures in its builder callbacks that Data Studio cannot read, so it was not listed."));
                return false;
            }
        }

        bool tls = options.UseTls == true;

        target.BootstrapServers = options.BootstrapServers;

        if (!string.IsNullOrWhiteSpace(options.ClientId))
        {
            target.ClientId = options.ClientId;
        }

        target.SecurityProtocol = (tls, mechanism is not null) switch
        {
            (true, true) => SecurityProtocol.SaslSsl,
            (true, false) => SecurityProtocol.Ssl,
            (false, true) => SecurityProtocol.SaslPlaintext,
            _ => SecurityProtocol.Plaintext,
        };

        if (mechanism is { } chosen)
        {
            target.SaslMechanism = chosen;
            target.SaslUsername = options.SaslUsername;
            target.SaslPassword = options.SaslPassword;
        }

        return true;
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
