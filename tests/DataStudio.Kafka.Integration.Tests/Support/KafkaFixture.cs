using System.Diagnostics;
using System.Reflection;

using Confluent.Kafka;
using Confluent.Kafka.Admin;

using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

using Testcontainers.Kafka;

namespace DataStudio.Kafka.Integration.Tests.Support;

/// <summary>
/// One <c>apache/kafka</c> broker, started once per image for the whole run (decision 12.2): KRaft, SASL/PLAIN and ACLs, so that "no topic
/// created" is proved against a principal that could have created one, and a restricted principal's refusals are real.
/// </summary>
/// <remarks>
/// <para>
/// <b>Reuse</b> is on locally and off on CI and when <c>MARTENSTUDIO_PG_REUSE</c> is <c>false</c> or <c>0</c> (the one variable every container
/// here reads; <c>TESTCONTAINERS_REUSE_ENABLE</c> is not read by Testcontainers 4.x). The label
/// <c>marten-studio.tests=DataStudio.Kafka.Integration.Tests.{image tag}</c> gives each image its own reuse identity, and <c>KSTUDIO_PACKET</c>, when
/// set, adds <c>kstudio.packet={value}</c>, part of the hash, so two agent packets never attach to each other's broker.
/// </para>
/// <para>
/// <b>Volumes.</b> The image declares six anonymous volumes; Docker leaves them behind with the container unless they are removed with it.
/// The fixture records them when it starts and removes them when it disposes a container it does not reuse
/// (<c>KafkaFixtureTests</c> proves none is left).
/// </para>
/// </remarks>
public abstract class KafkaFixture : IAsyncLifetime
{
    /// <summary>The variable that turns container reuse off for one run; the same name every container here reads.</summary>
    public const string ReuseEnvironmentVariable = "MARTENSTUDIO_PG_REUSE";

    /// <summary>The variable an agent packet sets so its containers carry <c>kstudio.packet</c>.</summary>
    public const string PacketEnvironmentVariable = "KSTUDIO_PACKET";

    /// <summary>The label that gives each image's container a reuse identity of its own.</summary>
    public const string ReuseLabel = "marten-studio.tests";

    /// <summary>The newest 3.9 release.</summary>
    public const string Image39 = "apache/kafka:3.9.2";

    /// <summary>The newest 4.x release.</summary>
    public const string Image4 = "apache/kafka:4.4.0";

    private static readonly string[] UserNames = ["admin", "reader", "configreader", "nogroup", "describeonly"];

    private KafkaContainer? container;
    private string[] volumes = [];

    /// <summary>Names the image this fixture runs.</summary>
    /// <param name="image">The image, repository and tag.</param>
    protected KafkaFixture(string image)
    {
        Image = image;
        RunId = Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>The image.</summary>
    public string Image { get; }

    /// <summary>The image's tag, <c>3.9.2</c> or <c>4.4.0</c>.</summary>
    public string Tag => Image[(Image.IndexOf(':', StringComparison.Ordinal) + 1)..];

    /// <summary>Eight hex characters unique to this fixture instance: part of every topic name it hands out.</summary>
    public string RunId { get; }

    /// <summary>Whether the broker is running; <see langword="false" /> when there is no Docker (the tests skip).</summary>
    public bool Started { get; private set; }

    /// <summary><c>host:port</c> of the broker, once it is running.</summary>
    public string Bootstrap { get; private set; } = string.Empty;

    /// <summary>
    /// Whether this run shares a container with the ones around it: never on CI, and not when <see cref="ReuseEnvironmentVariable" /> is
    /// <c>false</c> or <c>0</c>.
    /// </summary>
    public static bool ShouldReuse =>
        !DockerAvailability.OnContinuousIntegration && !IsReuseDisabled(Environment.GetEnvironmentVariable(ReuseEnvironmentVariable));

    /// <summary>The label value of an image's reuse identity.</summary>
    /// <param name="image">The image.</param>
    public static string ReuseLabelValue(string image) => "DataStudio.Kafka.Integration.Tests." + image[(image.IndexOf(':', StringComparison.Ordinal) + 1)..];

    /// <summary>
    /// Whether a <see cref="ReuseEnvironmentVariable" /> value turns reuse off: only <c>false</c> and <c>0</c> do, so an unset or misspelt value
    /// leaves the default alone.
    /// </summary>
    /// <param name="value">The variable's value.</param>
    public static bool IsReuseDisabled(string? value) =>
        value?.Trim() is { } trimmed
        && (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "0", StringComparison.Ordinal));

    /// <summary>The password of a principal: <c>{user}-secret</c>.</summary>
    /// <param name="user">The principal.</param>
    public static string Password(string user) => user + "-secret";

    /// <summary>The container this fixture starts, built but not started, with decision 12.2's environment.</summary>
    /// <param name="image">The image.</param>
    /// <param name="reuse">Whether to ask for reuse; the reuse hash does not depend on it.</param>
    /// <param name="packet">The agent packet, for the <c>kstudio.packet</c> label; <see langword="null" /> adds none.</param>
    /// <param name="hostPort">A host port to bind the broker's to, for a test that restarts the container (Docker gives a random one a new number
    /// at every start, and the advertised listener names the old one); <see langword="null" /> lets Docker choose.</param>
    /// <param name="customize">Changes the builder last, for a fixture that needs a listener or a file of its own (the TLS fixture); <see langword="null" /> for the plain broker.</param>
    public static KafkaContainer CreateContainer(string image, bool reuse, string? packet, int? hostPort = null, Func<KafkaBuilder, KafkaBuilder>? customize = null)
    {
        string users = string.Concat(UserNames.Select(static x => $" user_{x}=\"{Password(x)}\""));
        string jaas = "org.apache.kafka.common.security.plain.PlainLoginModule required username=\"admin\" password=\"admin-secret\"" + users + ";";

        KafkaBuilder builder = new KafkaBuilder(image)
            // The vendor is named, not left for the builder to read from the image name. Testcontainers.Kafka 4.15.0 finds an unnamed
            // vendor with `enumValue.Equals(nullableEnum)`, which .NET 11.0.0 answers with a NullReferenceException once the code is
            // optimised (dotnet/runtime#137270): the first containers of a process build, and a later one throws. Naming the vendor
            // keeps the nullable out of that call. Remove this line when the Testcontainers.Kafka in use has testcontainers-dotnet#1830.
            .WithVendor(KafkaVendor.ApacheSoftwareFoundation)
            .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "BROKER:PLAINTEXT,CONTROLLER:PLAINTEXT,PLAINTEXT:SASL_PLAINTEXT")
            .WithEnvironment("KAFKA_SASL_ENABLED_MECHANISMS", "PLAIN")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_SASL_ENABLED_MECHANISMS", "PLAIN")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_PLAIN_SASL_JAAS_CONFIG", jaas)
            .WithEnvironment("KAFKA_AUTHORIZER_CLASS_NAME", "org.apache.kafka.metadata.authorizer.StandardAuthorizer")
            .WithEnvironment("KAFKA_SUPER_USERS", "User:admin;User:ANONYMOUS")
            .WithEnvironment("KAFKA_ALLOW_EVERYONE_IF_NO_ACL_FOUND", "false")
            .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "true")
            .WithEnvironment("KAFKA_HEAP_OPTS", "-Xmx512m -Xms256m")

            // The live tests stamp their records from a fixed instant (LiveScanEngine.T0, 2026-11-08), because they assert times as text.
            // Kafka's default retention is seven days by a record's own timestamp, so from 2026-11-15 on every such record was already
            // expired when produced, and the broker's retention check (first 30 s after start, then every 5 minutes) deleted whatever
            // topics existed at that moment: a scan then found its range gone and said so ("offsets were deleted", log start at the end).
            // A hundred years keeps the fixed instant inside retention; the tests that need records gone delete them (DeleteRecords).
            .WithEnvironment("KAFKA_LOG_RETENTION_HOURS", "876000")

            // Testcontainers 4.15.0's startup script ends KAFKA_ADVERTISED_LISTENERS with a comma when the container has no additional
            // advertised listener, and Kafka 4.4 refuses an empty entry ("advertised.listeners values must not be empty"; 3.9 tolerates it).
            // One more listener fixes it. It is bound to the container's own loopback, so nothing outside the container can reach it.
            .WithListener("localhost:9095")
            .WithLabel(ReuseLabel, ReuseLabelValue(image))
            .WithReuse(reuse);

        if (!string.IsNullOrWhiteSpace(packet))
        {
            builder = builder.WithLabel("kstudio.packet", packet);
        }

        if (hostPort is { } port)
        {
            builder = builder.WithPortBinding(port, KafkaBuilder.KafkaPort);
        }

        if (customize is not null)
        {
            builder = customize(builder);
        }

        return builder.Build();
    }

    /// <summary>A client configuration for a principal, pointing at this broker.</summary>
    /// <param name="user">The principal: <c>admin</c>, <c>reader</c>, <c>configreader</c>, <c>nogroup</c> or <c>describeonly</c>.</param>
    public virtual ClientConfig Client(string user) => ClientFor(Bootstrap, user, Password(user));

    /// <summary>The same principal as <see cref="Client" />, client-neutral: what the Dekaf driver is given (SASL PLAIN, no TLS).</summary>
    /// <param name="user">The principal.</param>
    public virtual KafkaConnection Connection(string user) => ConnectionFor(Bootstrap, user, Password(user));

    /// <summary>
    /// The certificates the Dekaf driver trusts for this broker in addition to the system's, through its internal seam (<c>KafkaDekafOptions.TrustedRoots</c>): <see langword="null" /> for a broker that speaks no TLS, which is every
    /// fixture but the TLS one.
    /// </summary>
    public virtual System.Security.Cryptography.X509Certificates.X509Certificate2Collection? DekafTrust => null;

    /// <summary>
    /// The Dekaf driver's own authentication for <paramref name="user" />, given to its <c>AddCluster(key, connection, authentication)</c> (#187): <see langword="null" /> for a broker the neutral connection reaches, which is every fixture but
    /// the OAuth and client-certificate ones.
    /// </summary>
    /// <param name="user">The principal.</param>
    public virtual KafkaDekafAuthentication? DekafAuthentication(string user) => null;

    /// <summary>What a fixture does once its broker answers SASL/PLAIN and the ACLs exist (a user of another mechanism, created with the broker's own tools).</summary>
    /// <param name="running">The running container.</param>
    protected virtual Task OnStartedAsync(KafkaContainer running) => Task.CompletedTask;

    /// <summary>Changes the broker's container last: a fixture with a listener or a file of its own overrides it.</summary>
    /// <param name="builder">The builder, with the plain broker's configuration.</param>
    protected virtual KafkaBuilder Customize(KafkaBuilder builder) => builder;

    /// <summary>A client-neutral connection with a given user and password, for a wrong-password test.</summary>
    /// <param name="bootstrap">The broker.</param>
    /// <param name="user">The principal.</param>
    /// <param name="password">The password.</param>
    public static KafkaConnection ConnectionFor(string bootstrap, string user, string password) => new()
    {
        BootstrapServers = bootstrap,
        SaslMechanism = KafkaSaslMechanism.Plain,
        SaslUsername = user,
        SaslPassword = password,
    };

    /// <summary>A client configuration with a given user and password, for a wrong-password test.</summary>
    /// <param name="bootstrap">The broker.</param>
    /// <param name="user">The principal.</param>
    /// <param name="password">The password.</param>
    public static ClientConfig ClientFor(string bootstrap, string user, string password) => new()
    {
        BootstrapServers = bootstrap,
        SecurityProtocol = SecurityProtocol.SaslPlaintext,
        SaslMechanism = SaslMechanism.Plain,
        SaslUsername = user,
        SaslPassword = password,
    };

    /// <summary>Starts the broker, waits until SASL answers and creates the ACLs. Does nothing when there is no Docker.</summary>
    public async ValueTask InitializeAsync()
    {
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        container = CreateContainer(Image, Reuse, Environment.GetEnvironmentVariable(PacketEnvironmentVariable), HostPort, Customize);
        await container.StartAsync();
        Bootstrap = $"{container.Hostname}:{container.GetMappedPublicPort(KafkaBuilder.KafkaPort)}";
        volumes = await DockerCli.VolumesOfAsync(container.Id);

        await WaitUntilReadyAsync();
        await CreateAclsAsync();
        await OnStartedAsync(container);

        if (WarmUpCoordinator)
        {
            await WarmUpGroupCoordinatorAsync();
        }

        Started = true;
    }

    /// <summary>Stops the broker and removes its volumes, or leaves both when reuse is on.</summary>
    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);

        if (container is null)
        {
            return;
        }

        await container.DisposeAsync();

        if (!Reuse)
        {
            await DockerCli.RemoveVolumesAsync(volumes);
        }
    }

    /// <summary>The host port the broker is bound to; <see langword="null" /> (a port Docker chooses) unless a derived fixture restarts the broker.</summary>
    protected virtual int? HostPort => null;

    /// <summary>The container's id, once it is running.</summary>
    public string ContainerId => container?.Id ?? throw new InvalidOperationException("The broker is not running.");

    /// <summary>Whether this instance asks for a reusable container; <see cref="ShouldReuse" /> unless a derived fixture needs a broker of its own.</summary>
    protected virtual bool Reuse => ShouldReuse;

    /// <summary>
    /// Whether the fixture waits for the group coordinator before it is ready. A broker answers a group request with <c>NOT_COORDINATOR</c>
    /// until it has created and elected <c>__consumer_offsets</c>, which the first group request on a pristine broker starts; the fixture
    /// does it with a consumer so that no test is the first. Only the fresh-broker test turns this off, because it is that first request.
    /// </summary>
    protected virtual bool WarmUpCoordinator => true;

    /// <summary>The anonymous volumes the container declared, recorded when it started.</summary>
    public IReadOnlyList<string> Volumes => volumes;

    /// <summary>
    /// Waits until the broker's group coordinator answers an OffsetFetch. The first group lookup on a pristine broker auto-creates
    /// <c>__consumer_offsets</c>, and an admin client that asks for a group's offsets before the coordinator is elected gets
    /// <c>NOT_COORDINATOR</c> or <c>COORDINATOR_NOT_AVAILABLE</c>, which librdkafka up to 2.16.0 turns into a NULL dereference (issue #5040, PR
    /// #5611). A consumer's own OffsetFetch takes the path that has a consumer group, so it is the safe way to wait. The engine itself reads on
    /// a consumer-backed handle (D36) and needs none of this; the fixture does it for the tests' other clients.
    /// </summary>
    private async Task WarmUpGroupCoordinatorAsync()
    {
        ConsumerConfig config = new(Client("admin")) { GroupId = "data-studio-warmup-" + RunId, EnableAutoCommit = false };
        using IConsumer<byte[], byte[]> consumer = new ConsumerBuilder<byte[], byte[]>(config).Build();
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);

        while (true)
        {
            try
            {
                consumer.Committed([new TopicPartition("ks.warmup", 0)], TimeSpan.FromSeconds(5));
                return;
            }
            catch (KafkaException) when (DateTime.UtcNow < deadline)
            {
                // A poll of a condition, not a delay: the call itself waits up to five seconds.
                await Task.Yield();
            }
        }
    }

    private async Task WaitUntilReadyAsync()
    {
        using IAdminClient admin = new AdminClientBuilder(Client("admin")).Build();
        DateTime deadline = DateTime.UtcNow.AddSeconds(90);

        while (true)
        {
            try
            {
                admin.GetMetadata(TimeSpan.FromSeconds(5));
                return;
            }
            catch (KafkaException) when (DateTime.UtcNow < deadline)
            {
                // The broker has logged that it runs; the SASL listener can lag it by a moment (a poll of a condition, not a delay).
                await Task.Yield();
            }
        }
    }

    /// <summary>ACLs, all ALLOW and PREFIXED: <c>reader</c> READ; <c>configreader</c> READ plus DESCRIBE_CONFIGS; <c>nogroup</c> READ with no group ACL (SPIKE S1); <c>describeonly</c> DESCRIBE on the topics and READ on the groups, but no READ on a topic.</summary>
    private async Task CreateAclsAsync()
    {
        using IAdminClient admin = new AdminClientBuilder(Client("admin")).Build();

        List<AclBinding> bindings = [];
        Allow(bindings, "reader", ResourceType.Topic, "ks.", AclOperation.Read);
        Allow(bindings, "reader", ResourceType.Group, "data-studio-", AclOperation.Read);
        Allow(bindings, "configreader", ResourceType.Topic, "ks.", AclOperation.Read);
        Allow(bindings, "configreader", ResourceType.Topic, "ks.", AclOperation.DescribeConfigs);
        Allow(bindings, "configreader", ResourceType.Group, "data-studio-", AclOperation.Read);
        Allow(bindings, "nogroup", ResourceType.Topic, "ks.", AclOperation.Read);
        Allow(bindings, "describeonly", ResourceType.Topic, "ks.", AclOperation.Describe);
        Allow(bindings, "describeonly", ResourceType.Group, "data-studio-", AclOperation.Read);

        // Creating an ACL that exists is not an error, so a reused container is fine.
        await admin.CreateAclsAsync(bindings);
    }

    private static void Allow(List<AclBinding> bindings, string user, ResourceType type, string prefix, AclOperation operation) =>
        bindings.Add(new AclBinding
        {
            Pattern = new ResourcePattern { Type = type, Name = prefix, ResourcePatternType = ResourcePatternType.Prefixed },
            Entry = new AccessControlEntry { Principal = "User:" + user, Host = "*", Operation = operation, PermissionType = AclPermissionType.Allow },
        });
}

/// <summary>The broker for Kafka 3.9.</summary>
public sealed class Kafka39Fixture() : KafkaFixture(Image39);

/// <summary>The broker for Kafka 4.x.</summary>
public sealed class Kafka4Fixture() : KafkaFixture(Image4);

/// <summary>
/// Kafka 4.4 with a SASL_SSL listener (310-E, #109 10): the broker's certificate is signed by a CA the fixture generates in this process, the broker reads it as a PEM keystore, and the clients trust that CA and nothing else
/// (<c>ssl.ca.location</c> for the Confluent driver, the Dekaf driver's internal seam for Dekaf). The principals and ACLs are the plain broker's; only the transport differs. Never reused: its listener is not the plain
/// 4.4 broker's, which shares its reuse label.
/// </summary>
public sealed class TlsKafka4Fixture : KafkaFixture
{
    private const string KeystorePath = "/tmp/data-studio-tls/broker.pem";

    private readonly TlsTestCertificates certificates;

    /// <summary>Makes the CA and the broker's certificate, which names the hosts a Docker host can be reached by.</summary>
    public TlsKafka4Fixture()
        : base(Image4)
    {
        certificates = TlsTestCertificates.Create(["localhost", "127.0.0.1", "::1", "host.docker.internal", System.Net.Dns.GetHostName()]);
    }

    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    public override ClientConfig Client(string user) => new()
    {
        BootstrapServers = Bootstrap,
        SecurityProtocol = SecurityProtocol.SaslSsl,
        SslCaLocation = certificates.CaFile,
        SaslMechanism = SaslMechanism.Plain,
        SaslUsername = user,
        SaslPassword = Password(user),
    };

    /// <inheritdoc />
    public override KafkaConnection Connection(string user) => new()
    {
        BootstrapServers = Bootstrap,
        UseTls = true,
        SaslMechanism = KafkaSaslMechanism.Plain,
        SaslUsername = user,
        SaslPassword = Password(user),
    };

    /// <inheritdoc />
    public override System.Security.Cryptography.X509Certificates.X509Certificate2Collection? DekafTrust => certificates.Roots;

    /// <inheritdoc />
    protected override KafkaBuilder Customize(KafkaBuilder builder) =>
        builder
            // TC-0 is the loopback listener Testcontainers adds for the one WithListener call of the plain broker (see CreateContainer), which the map must still name.
            .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "BROKER:PLAINTEXT,CONTROLLER:PLAINTEXT,PLAINTEXT:SASL_SSL,TC-0:PLAINTEXT")
            .WithEnvironment("KAFKA_SSL_KEYSTORE_TYPE", "PEM")
            .WithEnvironment("KAFKA_SSL_KEYSTORE_LOCATION", KeystorePath)
            .WithResourceMapping(
                certificates.BrokerKeystore,
                KeystorePath,
                0b110_100_100); // rw-r--r--: the broker's user reads it

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        certificates.Dispose();
    }
}

/// <summary>
/// Kafka 4.4 whose one SASL listener speaks PLAIN and SCRAM-SHA-256 (360-C, decision 11): <c>scramuser</c>, created with <c>kafka-configs.sh</c> once the broker is up, is a <b>super user</b>, a principal that could
/// create a topic or a group, so "nothing was created" is proved against one that could have. The environment spelling is the image's: a <c>-</c> in a listener's mechanism name is written <c>___</c> (<c>__</c> crashes the broker with
/// "Could not find a 'KafkaServer'"). Never reused: its listener is not the plain 4.4 broker's, which shares its reuse label.
/// </summary>
public sealed class ScramKafka4Fixture : KafkaFixture
{
    /// <summary>The SCRAM user, a super user.</summary>
    public const string ScramUser = "scramuser";

    /// <summary>The SCRAM user's password.</summary>
    public const string ScramPassword = "scramuser-secret";

    /// <summary>Names the 4.4 image.</summary>
    public ScramKafka4Fixture()
        : base(Image4)
    {
    }

    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    protected override KafkaBuilder Customize(KafkaBuilder builder) =>
        builder
            .WithEnvironment("KAFKA_SASL_ENABLED_MECHANISMS", "PLAIN,SCRAM-SHA-256")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_SASL_ENABLED_MECHANISMS", "PLAIN,SCRAM-SHA-256")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_SCRAM___SHA___256_SASL_JAAS_CONFIG", "org.apache.kafka.common.security.scram.ScramLoginModule required;")
            .WithEnvironment("KAFKA_SUPER_USERS", "User:admin;User:ANONYMOUS;User:" + ScramUser);

    /// <inheritdoc />
    protected override async Task OnStartedAsync(KafkaContainer running)
    {
        string command = $"/opt/kafka/bin/kafka-configs.sh --bootstrap-server localhost:9093 --alter --add-config 'SCRAM-SHA-256=[password={ScramPassword}]' --entity-type users --entity-name {ScramUser}";
        ExecResult result = await running.ExecAsync(["sh", "-c", command]);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("kafka-configs.sh could not create the SCRAM user: " + (result.Stdout + result.Stderr).Trim());
        }
    }
}

/// <summary>
/// Kafka 4.4 whose one SASL listener speaks PLAIN and OAUTHBEARER (#187), the latter with Kafka's own unsecured JWS validator and no token endpoint: a client presents a token (<see cref="UnsecuredToken" />), and the token's <c>sub</c> is the
/// principal, so the plain broker's ACLs (<c>reader</c> READ on <c>ks.</c>) apply to a client that authenticated with a token. Measured on 4.4.0: <c>sub=nobody</c> authenticates and lists no topic. The fixture's own clients stay PLAIN. Never reused:
/// its listener is not the plain 4.4 broker's, which shares its reuse label.
/// </summary>
public sealed class OAuthKafka4Fixture : KafkaFixture
{
    private int providerCalls;

    /// <summary>Names the 4.4 image.</summary>
    public OAuthKafka4Fixture()
        : base(Image4)
    {
    }

    /// <summary>How many times a provider this fixture handed out was asked for a token.</summary>
    public int ProviderCalls => Volatile.Read(ref providerCalls);

    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    protected override KafkaBuilder Customize(KafkaBuilder builder) =>
        builder
            .WithEnvironment("KAFKA_SASL_ENABLED_MECHANISMS", "PLAIN,OAUTHBEARER")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_SASL_ENABLED_MECHANISMS", "PLAIN,OAUTHBEARER")
            .WithEnvironment("KAFKA_LISTENER_NAME_PLAINTEXT_OAUTHBEARER_SASL_JAAS_CONFIG", "org.apache.kafka.common.security.oauthbearer.OAuthBearerLoginModule required unsecuredLoginStringClaim_sub=\"admin\";")
            .WithEnvironment(
                "KAFKA_LISTENER_NAME_PLAINTEXT_OAUTHBEARER_SASL_SERVER_CALLBACK_HANDLER_CLASS",
                "org.apache.kafka.common.security.oauthbearer.internals.unsecured.OAuthBearerUnsecuredValidatorCallbackHandler");

    /// <summary>An unsecured JWS (<c>alg: none</c>, an empty signature) for <paramref name="subject" />, valid for an hour: what the broker's unsecured validator accepts, with <c>sub</c> as the principal.</summary>
    /// <param name="subject">The principal.</param>
    public static global::Dekaf.Security.Sasl.OAuthBearerToken UnsecuredToken(string subject)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset expiration = now.AddHours(1);
        string header = Base64Url("{\"alg\":\"none\"}");
        string payload = Base64Url($"{{\"sub\":\"{subject}\",\"iat\":{now.ToUnixTimeSeconds()},\"exp\":{expiration.ToUnixTimeSeconds()}}}");

        return new global::Dekaf.Security.Sasl.OAuthBearerToken { TokenValue = header + "." + payload + ".", Expiration = expiration, PrincipalName = subject };
    }

    /// <summary>The connection names the servers and no SASL mechanism: the authentication is the token provider's (a client authenticates one way).</summary>
    /// <param name="user">The principal; the token carries it.</param>
    public override KafkaConnection Connection(string user) => new() { BootstrapServers = Bootstrap };

    /// <inheritdoc />
    public override KafkaDekafAuthentication? DekafAuthentication(string user) => new()
    {
        OAuthBearerTokenProvider = _ =>
        {
            Interlocked.Increment(ref providerCalls);
            return ValueTask.FromResult(UnsecuredToken(user));
        },
    };

    private static string Base64Url(string text) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Kafka 4.4 with an SSL listener that requires a client certificate (#187): the broker's certificate and the clients' are signed by a CA the fixture generates in this process (<c>TlsTestCertificates</c>), the broker reads its keystore and its
/// truststore as PEM, and a certificate's common name is the principal (<c>ssl.principal.mapping.rules</c>), so the plain broker's principals and ACLs apply: <c>admin</c> is a super user, <c>reader</c> reads <c>ks.</c>. The base fixture's
/// own readiness and ACL calls run as <c>admin</c> with its certificate. Measured on 4.4.0: <c>CN=nobody</c> authenticates and lists no topic; with the CA and no client certificate nothing answers. Never reused.
/// </summary>
public sealed class MutualTlsKafka4Fixture : KafkaFixture
{
    private const string KeystorePath = "/tmp/data-studio-mtls/broker.pem";
    private const string TruststorePath = "/tmp/data-studio-mtls/ca.pem";

    private static readonly string[] Principals = ["admin", "reader"];

    private readonly TlsTestCertificates certificates;
    private readonly Dictionary<string, ClientCertificate> clients = [];

    /// <summary>Makes the CA, the broker's certificate and a client certificate for each principal the live tests use.</summary>
    public MutualTlsKafka4Fixture()
        : base(Image4)
    {
        certificates = TlsTestCertificates.Create(["localhost", "127.0.0.1", "::1", "host.docker.internal", System.Net.Dns.GetHostName()]);

        foreach (string principal in Principals)
        {
            clients[principal] = certificates.CreateClient(principal);
        }
    }

    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    public override ClientConfig Client(string user) => new()
    {
        BootstrapServers = Bootstrap,
        SecurityProtocol = SecurityProtocol.Ssl,
        SslCaLocation = certificates.CaFile,
        SslCertificatePem = clients[user].CertificatePem,
        SslKeyPem = clients[user].KeyPem,
    };

    /// <inheritdoc />
    public override KafkaConnection Connection(string user) => new() { BootstrapServers = Bootstrap, UseTls = true };

    /// <inheritdoc />
    public override System.Security.Cryptography.X509Certificates.X509Certificate2Collection? DekafTrust => certificates.Roots;

    /// <inheritdoc />
    public override KafkaDekafAuthentication? DekafAuthentication(string user) => new()
    {
        Tls = new global::Dekaf.Security.TlsConfig { CaCertificateCollection = certificates.Roots, ClientCertificate = clients[user].Certificate },
    };

    /// <inheritdoc />
    protected override KafkaBuilder Customize(KafkaBuilder builder) =>
        builder
            .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "BROKER:PLAINTEXT,CONTROLLER:PLAINTEXT,PLAINTEXT:SSL,TC-0:PLAINTEXT")
            .WithEnvironment("KAFKA_SSL_KEYSTORE_TYPE", "PEM")
            .WithEnvironment("KAFKA_SSL_KEYSTORE_LOCATION", KeystorePath)
            .WithEnvironment("KAFKA_SSL_TRUSTSTORE_TYPE", "PEM")
            .WithEnvironment("KAFKA_SSL_TRUSTSTORE_LOCATION", TruststorePath)
            .WithEnvironment("KAFKA_SSL_CLIENT_AUTH", "required")
            .WithEnvironment("KAFKA_SSL_PRINCIPAL_MAPPING_RULES", "RULE:^CN=([a-zA-Z0-9.-]+)$/$1/,DEFAULT")
            .WithResourceMapping(certificates.BrokerKeystore, KeystorePath, 0b110_100_100)
            .WithResourceMapping(certificates.CaPem, TruststorePath, 0b110_100_100);

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        foreach (ClientCertificate client in clients.Values)
        {
            client.Certificate.Dispose();
        }

        certificates.Dispose();
    }
}

/// <summary>
/// A broker of its own, never reused and never warmed up: the first group request it sees is the test's, which is how a pristine cluster
/// behaves (<c>FreshBrokerLagReadLiveTests</c>).
/// </summary>
/// <param name="image">The image.</param>
public sealed class FreshKafkaFixture(string image) : KafkaFixture(image)
{
    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    protected override bool WarmUpCoordinator => false;
}

/// <summary>
/// A broker of its own that a test stops and starts again, as <c>docker stop</c> and <c>docker start</c> do (issue #97): never reused, bound to a
/// host port picked when the fixture is built so that its advertised address survives the restart.
/// </summary>
/// <param name="image">The image.</param>
public sealed class RestartableKafkaFixture(string image) : KafkaFixture(image)
{
    private readonly int hostPort = FreePort();

    /// <inheritdoc />
    protected override bool Reuse => false;

    /// <inheritdoc />
    protected override int? HostPort => hostPort;

    private static int FreePort()
    {
        System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            return ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}

/// <summary>The xunit collections that give each image one broker for every live class on it.</summary>
public static class KafkaCollections
{
    /// <summary>The Kafka 3.9 collection.</summary>
    public const string V39 = "kafka-3.9";

    /// <summary>The Kafka 4.x collection.</summary>
    public const string V4 = "kafka-4";

    /// <summary>
    /// A Kafka 4.x collection that runs alone: xunit runs a collection that disables parallelization after every parallel one has finished, and
    /// one at a time, so a test that measures process-wide memory sees nothing else of the run (<c>ScanMemoryCeilingLiveTests4</c>). It has a
    /// broker of its own, which a reusing run attaches to the same container as <see cref="V4" />'s.
    /// </summary>
    public const string V4Alone = "kafka-4-alone";

    /// <summary>Kafka 4.x with a TLS listener, a broker of its own (<c>TlsKafka4Fixture</c>).</summary>
    public const string V4Tls = "kafka-4-tls";

    /// <summary>Kafka 4.x whose listener also speaks SCRAM-SHA-256, a broker of its own (<c>ScramKafka4Fixture</c>).</summary>
    public const string V4Scram = "kafka-4-scram";

    /// <summary>Kafka 4.x whose listener also speaks OAUTHBEARER, a broker of its own (<c>OAuthKafka4Fixture</c>).</summary>
    public const string V4OAuth = "kafka-4-oauth";

    /// <summary>Kafka 4.x with an SSL listener that requires a client certificate, a broker of its own (<c>MutualTlsKafka4Fixture</c>).</summary>
    public const string V4MutualTls = "kafka-4-mtls";

    /// <summary>
    /// A collection that runs alone and has no fixture: a class in it starts, stops and restarts a broker of its own, and measures how long a
    /// read takes to recover, which another class's load would blur (<c>BrokerRestartGroupReadLiveTests</c>).
    /// </summary>
    public const string Restart = "kafka-restart";
}

/// <summary>Classes that restart a broker of their own, one at a time and after every parallel collection has finished.</summary>
[CollectionDefinition(KafkaCollections.Restart, DisableParallelization = true)]
public sealed class KafkaRestartGroup;

/// <summary>Kafka 3.9: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V39)]
public sealed class Kafka39Group : ICollectionFixture<Kafka39Fixture>;

/// <summary>Kafka 4.x: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V4)]
public sealed class Kafka4Group : ICollectionFixture<Kafka4Fixture>;

/// <summary>Kafka 4.x behind TLS and SASL/PLAIN: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V4Tls)]
public sealed class Kafka4TlsGroup : ICollectionFixture<TlsKafka4Fixture>;

/// <summary>Kafka 4.x with SASL/PLAIN and SCRAM-SHA-256 on one listener: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V4Scram)]
public sealed class Kafka4ScramGroup : ICollectionFixture<ScramKafka4Fixture>;

/// <summary>Kafka 4.x with SASL/PLAIN and OAUTHBEARER on one listener: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V4OAuth)]
public sealed class Kafka4OAuthGroup : ICollectionFixture<OAuthKafka4Fixture>;

/// <summary>Kafka 4.x behind TLS that requires a client certificate: one broker for every class in the collection.</summary>
[CollectionDefinition(KafkaCollections.V4MutualTls)]
public sealed class Kafka4MutualTlsGroup : ICollectionFixture<MutualTlsKafka4Fixture>;

/// <summary>Kafka 4.x, with nothing else of the run executing beside it: for the tests that measure the process's own memory.</summary>
[CollectionDefinition(KafkaCollections.V4Alone, DisableParallelization = true)]
public sealed class Kafka4AloneGroup : ICollectionFixture<Kafka4Fixture>;

/// <summary>A built container's reuse identity, as Testcontainers computes it.</summary>
internal static class ContainerReuse
{
    /// <summary>
    /// The configuration Testcontainers hashes to decide which running container a reusing start attaches to. It is held in a private field of
    /// <see cref="DockerContainer" />, so a rename there fails here, by name.
    /// </summary>
    /// <param name="container">The container.</param>
    public static IContainerConfiguration ConfigurationOf(IContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);

        FieldInfo field = typeof(DockerContainer).GetField("_configuration", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Testcontainers' DockerContainer no longer has a private _configuration field.");

        return (IContainerConfiguration) field.GetValue(container)!;
    }

    /// <summary>The reuse hash: Testcontainers' own, from the container's configuration.</summary>
    /// <param name="container">The container.</param>
    public static string HashOf(IContainer container) => ConfigurationOf(container).GetReuseHash();
}

/// <summary>The few <c>docker</c> calls the fixture needs, by CLI: the Docker API client does not expose a container's anonymous volumes simply.</summary>
internal static class DockerCli
{
    /// <summary>The names of a container's volumes.</summary>
    /// <param name="containerId">The container.</param>
    public static async Task<string[]> VolumesOfAsync(string containerId)
    {
        string output = await RunAsync("inspect", "--format", "{{range .Mounts}}{{if .Name}}{{.Name}} {{end}}{{end}}", containerId);
        return output.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>Stops a container, as <c>docker stop</c> does (a graceful stop, then a kill after ten seconds). Throws when docker exits non-zero.</summary>
    /// <param name="containerId">The container.</param>
    public static Task StopAsync(string containerId) => RunCheckedAsync("stop", containerId);

    /// <summary>Starts a stopped container again, as <c>docker start</c> does. Throws when docker exits non-zero.</summary>
    /// <param name="containerId">The container.</param>
    public static Task StartAsync(string containerId) => RunCheckedAsync("start", containerId);

    private static async Task RunCheckedAsync(params string[] arguments)
    {
        (int exitCode, _, string error) = await RunWithResultAsync(arguments);

        if (exitCode != 0)
        {
            throw new InvalidOperationException($"docker {string.Join(' ', arguments)} exited with code {exitCode}: {error.Trim()}");
        }
    }

    /// <summary>Removes volumes; one that is already gone is not an error.</summary>
    /// <param name="volumes">The volumes' names.</param>
    public static async Task RemoveVolumesAsync(IReadOnlyList<string> volumes)
    {
        if (volumes.Count > 0)
        {
            await RunAsync(["volume", "rm", "--force", .. volumes]);
        }
    }

    /// <summary>The names, out of those given, of the volumes that still exist.</summary>
    /// <param name="volumes">The volumes' names.</param>
    public static async Task<string[]> ExistingAsync(IReadOnlyList<string> volumes)
    {
        if (volumes.Count == 0)
        {
            return [];
        }

        string output = await RunAsync("volume", "ls", "--quiet");
        HashSet<string> all = [.. output.Split(['\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries)];
        return [.. volumes.Where(all.Contains)];
    }

    private static async Task<string> RunAsync(params string[] arguments) => (await RunWithResultAsync(arguments)).Output;

    private static async Task<(int ExitCode, string Output, string Error)> RunWithResultAsync(params string[] arguments)
    {
        ProcessStartInfo startInfo = new("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }
}
