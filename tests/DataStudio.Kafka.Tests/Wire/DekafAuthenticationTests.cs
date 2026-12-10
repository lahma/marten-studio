using System.Net;
using System.Net.Sockets;
using System.Reflection;

using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Security;
using Dekaf.Security.Sasl;

using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// #187: a cluster added with the Dekaf driver's <c>AddCluster(key, connection, KafkaDekafAuthentication)</c> authenticates the studio's own clients with Dekaf's own settings. The clusters are built as a host builds them, the
/// clients the driver's way (its builders, its check, its overrides last) and read through Dekaf's own options of the built client; nothing connects.
/// </summary>
public class DekafAuthenticationTests
{
    private const string Label = "Cluster 'main'";

    private static KafkaConnection Connection(bool tls = false, KafkaSaslMechanism sasl = KafkaSaslMechanism.None) => new()
    {
        BootstrapServers = "127.0.0.1:1",
        ClientId = "host",
        UseTls = tls,
        SaslMechanism = sasl,
        SaslUsername = sasl == KafkaSaslMechanism.None ? null : "alice",
        SaslPassword = sasl == KafkaSaslMechanism.None ? null : "s3cr3t-pa55",
    };

    private static KafkaClusterDefinition Cluster(KafkaConnection connection, KafkaDekafAuthentication authentication)
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", connection, authentication);
        return new KafkaClusterRegistry(options).Get("main");
    }

    private static AdminClientOptions BuiltAdmin(KafkaClusterDefinition definition, out IAdminClientConfigurationInfo info)
    {
        using DekafAdminReads reads = new(DekafClientSettings.Admin(definition, TimeSpan.FromSeconds(10)), NullLoggerFactory.Instance);

        info = (IAdminClientConfigurationInfo) reads.Current;
        return DekafBuilt.AdminOptions(reads.Current);
    }

    private static ConsumerOptions BuiltConsumer(KafkaClusterDefinition definition, out IConsumerConfigurationInfo info)
    {
        DekafConsumerSettings settings = DekafClientSettings.Consumer(definition, new WireReaderOptions(Guid.Empty, WireIsolation.ReadCommitted, new KafkaScanLimits()), TimeSpan.FromSeconds(10));
        IKafkaConsumer<string, byte[]> consumer = DekafCallbackCheck.BuildConsumer(settings, NullLoggerFactory.Instance);

        try
        {
            info = (IConsumerConfigurationInfo) consumer;
            return DekafBuilt.ConsumerOptions(consumer);
        }
        finally
        {
            consumer.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static List<string> Validate(KafkaClusterDefinition definition)
    {
        List<string> problems = [];

        new DekafDriver().Validate(Label, definition.Connection, problems);
        return problems;
    }

    private static Func<CancellationToken, ValueTask<OAuthBearerToken>> Provider(Action? onCall = null) => _ =>
    {
        onCall?.Invoke();
        return ValueTask.FromResult(new OAuthBearerToken { TokenValue = "token", PrincipalName = "reader", Expiration = DateTimeOffset.UtcNow.AddHours(1) });
    };

    // ---- 1: each mechanism reaches both clients

    [Fact]
    public void An_OAuth_bearer_configuration_reaches_both_clients()
    {
        OAuthBearerConfig config = new() { TokenEndpointUrl = "http://127.0.0.1:1/token", ClientId = "id" };
        KafkaClusterDefinition definition = Cluster(Connection(), new KafkaDekafAuthentication { OAuthBearer = config });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer);
        admin.OAuthBearerConfig.Should().BeSameAs(config);
        consumer.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer);
        consumer.OAuthBearerConfig.Should().BeSameAs(config);
    }

    [Fact]
    public void An_OAuth_token_provider_reaches_both_clients()
    {
        Func<CancellationToken, ValueTask<OAuthBearerToken>> provider = Provider();
        KafkaClusterDefinition definition = Cluster(Connection(), new KafkaDekafAuthentication { OAuthBearerTokenProvider = provider });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer);
        admin.OAuthBearerTokenProvider.Should().NotBeNull();
        admin.OAuthBearerConfig.Should().BeNull();
        consumer.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer);
        consumer.OAuthBearerTokenProvider.Should().NotBeNull();
        consumer.OAuthBearerConfig.Should().BeNull();
    }

    [Fact]
    public void An_AWS_MSK_IAM_configuration_reaches_both_clients()
    {
        AwsMskIamConfig config = new() { Region = "eu-west-1" };
        KafkaClusterDefinition definition = Cluster(Connection(tls: true), new KafkaDekafAuthentication { AwsMskIam = config });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.SaslMechanism.Should().Be(SaslMechanism.AwsMskIam);
        admin.AwsMskIamConfig.Should().BeSameAs(config);
        consumer.SaslMechanism.Should().Be(SaslMechanism.AwsMskIam);
        consumer.AwsMskIamConfig.Should().BeSameAs(config);
    }

    [Fact]
    public void A_GSSAPI_configuration_reaches_both_clients()
    {
        GssapiConfig config = new() { ServiceName = "kafka", Principal = "studio@EXAMPLE.COM", Realm = "EXAMPLE.COM" };
        KafkaClusterDefinition definition = Cluster(Connection(), new KafkaDekafAuthentication { Gssapi = config });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.SaslMechanism.Should().Be(SaslMechanism.Gssapi);
        admin.GssapiConfig.Should().BeSameAs(config);
        consumer.SaslMechanism.Should().Be(SaslMechanism.Gssapi);
        consumer.GssapiConfig.Should().BeSameAs(config);
    }

    [Fact]
    public void A_TLS_configuration_reaches_both_clients_and_turns_TLS_on_whatever_the_connection_says()
    {
        TlsConfig config = new();
        KafkaClusterDefinition definition = Cluster(Connection(tls: false), new KafkaDekafAuthentication { Tls = config });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.UseTls.Should().BeTrue();
        admin.TlsConfig.Should().BeSameAs(config);
        consumer.UseTls.Should().BeTrue();
        consumer.TlsConfig.Should().BeSameAs(config);
    }

    // ---- 2: the driver's settings are still the last word

    [Fact]
    public void The_drivers_settings_are_still_the_last_word_on_a_cluster_with_authentication()
    {
        KafkaClusterDefinition definition = Cluster(Connection(), new KafkaDekafAuthentication { OAuthBearerTokenProvider = Provider() });

        AdminClientOptions admin = BuiltAdmin(definition, out IAdminClientConfigurationInfo adminInfo);
        ConsumerOptions consumer = BuiltConsumer(definition, out IConsumerConfigurationInfo consumerInfo);

        admin.ClientId.Should().EndWith(".data-studio");
        consumer.ClientId.Should().EndWith(".data-studio");
        admin.EnableMetricsPush.Should().BeFalse();
        consumer.EnableMetricsPush.Should().BeFalse();
        adminInfo.AllowAutoTopicCreation.Should().BeFalse();
        consumer.GroupId.Should().BeNull();
        consumerInfo.GroupId.Should().BeNull();
        admin.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer, "the driver applies no SASL after the authentication");
        consumer.SaslMechanism.Should().Be(SaslMechanism.OAuthBearer);
    }

    // ---- 3: TLS beside PLAIN

    [Fact]
    public void A_TLS_configuration_keeps_the_connections_PLAIN()
    {
        TlsConfig config = new();
        KafkaClusterDefinition definition = Cluster(Connection(sasl: KafkaSaslMechanism.Plain), new KafkaDekafAuthentication { Tls = config });

        AdminClientOptions admin = BuiltAdmin(definition, out _);
        ConsumerOptions consumer = BuiltConsumer(definition, out _);

        admin.SaslMechanism.Should().Be(SaslMechanism.Plain);
        admin.SaslUsername.Should().Be("alice");
        admin.TlsConfig.Should().BeSameAs(config);
        consumer.SaslMechanism.Should().Be(SaslMechanism.Plain);
        consumer.SaslUsername.Should().Be("alice");
        consumer.TlsConfig.Should().BeSameAs(config);
    }

    // ---- 4: Validate lists the cluster and fetches nothing

    [Fact]
    public void Validate_lists_a_cluster_with_authentication_and_asks_for_no_token_and_no_credentials()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            int calls = 0;
            int credentialCalls = 0;
            int port = ((IPEndPoint) listener.LocalEndpoint).Port;
            OAuthBearerConfig oauth = new() { TokenEndpointUrl = $"http://127.0.0.1:{port}/token", ClientId = "id", ClientSecret = "s3cr3t-client" };

            KafkaClusterDefinition fromConfig = Cluster(Connection(), new KafkaDekafAuthentication { OAuthBearer = oauth });
            KafkaClusterDefinition fromProvider = Cluster(Connection(), new KafkaDekafAuthentication { OAuthBearerTokenProvider = Provider(() => calls++) });
            KafkaClusterDefinition fromAws = Cluster(Connection(tls: true), new KafkaDekafAuthentication
            {
                AwsMskIam = new AwsMskIamConfig
                {
                    CredentialsProviderFunc = _ =>
                    {
                        credentialCalls++;
                        return ValueTask.FromResult(new AwsCredentials("id", "secret"));
                    },
                },
            });

            Validate(fromConfig).Should().BeEmpty();
            Validate(fromProvider).Should().BeEmpty();
            Validate(fromAws).Should().BeEmpty();

            _ = BuiltAdmin(fromConfig, out _);
            _ = BuiltConsumer(fromConfig, out _);
            _ = BuiltAdmin(fromProvider, out _);
            _ = BuiltConsumer(fromProvider, out _);
            _ = BuiltAdmin(fromAws, out _);
            _ = BuiltConsumer(fromAws, out _);

            listener.Pending().Should().BeFalse("building a client with an OAuth configuration asks the token endpoint for nothing");
            calls.Should().Be(0);
            credentialCalls.Should().Be(0);
        }
        finally
        {
            listener.Stop();
        }
    }

    // ---- 5: a refused build is said in the hook's words

    [Fact]
    public void A_refused_build_is_said_in_the_authentications_words_for_each_client()
    {
        // The registry validates when it is built and would throw the sentences; the driver's Validate is asked directly, as the registry asks it.
        KafkaNeutralConnection connection = DekafAuthentication.Take(new KafkaDekafAuthentication { Gssapi = new GssapiConfig { ServiceName = " " } }, Connection()).Connection(Connection());
        List<string> problems = [];

        new DekafDriver().Validate(Label, connection, problems);

        problems.Should().Equal(
            "Cluster 'main': Dekaf refused the authentication given to AddCluster for its consumer (ArgumentException), so it was not listed.",
            "Cluster 'main': Dekaf refused the authentication given to AddCluster for its admin client (ArgumentException), so it was not listed.");
    }

    // ---- 6: AddCluster refusals

    private static ArgumentException Refused(KafkaConnection connection, KafkaDekafAuthentication authentication) =>
        FluentActions.Invoking(() => new KafkaEngineOptions().AddCluster("main", connection, authentication)).Should().Throw<ArgumentException>().Which;

    [Fact]
    public void An_authentication_that_sets_nothing_is_refused()
    {
        ArgumentException exception = Refused(Connection(), new KafkaDekafAuthentication());

        exception.Message.Should().StartWith(KafkaDekafText.AuthenticationEmpty);
        exception.ParamName.Should().Be("authentication");
    }

    [Fact]
    public void Two_mechanisms_are_refused_naming_the_first_two()
    {
        ArgumentException both = Refused(Connection(), new KafkaDekafAuthentication { OAuthBearer = new OAuthBearerConfig { TokenEndpointUrl = "http://x/", ClientId = "i" }, AwsMskIam = new AwsMskIamConfig() });

        both.Message.Should().StartWith("The KafkaDekafAuthentication given to AddCluster sets both OAuthBearer and AwsMskIam: set one, because a client authenticates one way.");
        both.ParamName.Should().Be("authentication");

        ArgumentException oauth = Refused(Connection(), new KafkaDekafAuthentication { OAuthBearer = new OAuthBearerConfig { TokenEndpointUrl = "http://x/", ClientId = "i" }, OAuthBearerTokenProvider = Provider() });

        oauth.Message.Should().StartWith(KafkaDekafText.AuthenticationTwoWays("OAuthBearer", "OAuthBearerTokenProvider"));
    }

    [Fact]
    public void A_mechanism_beside_a_connection_with_SASL_is_refused()
    {
        ArgumentException exception = Refused(Connection(sasl: KafkaSaslMechanism.ScramSha512), new KafkaDekafAuthentication { AwsMskIam = new AwsMskIamConfig() });

        exception.Message.Should().StartWith("The connection given to AddCluster authenticates with ScramSha512 and its KafkaDekafAuthentication with AwsMskIam: a client authenticates one way, so set the connection's SaslMechanism to None.");
        exception.ParamName.Should().Be("connection");
    }

    [Fact]
    public void A_GSSAPI_configuration_with_a_keytab_path_is_refused()
    {
        ArgumentException exception = Refused(Connection(), new KafkaDekafAuthentication { Gssapi = new GssapiConfig { ServiceName = "kafka", KeytabPath = "/etc/studio.keytab" } });

        exception.Message.Should().StartWith(KafkaDekafText.GssapiKeytabRefused);
        exception.ParamName.Should().Be("authentication");
    }

    [Fact]
    public void TLS_alone_beside_PLAIN_is_accepted_and_a_null_argument_is_refused()
    {
        FluentActions.Invoking(() => new KafkaEngineOptions().AddCluster("main", Connection(sasl: KafkaSaslMechanism.Plain), new KafkaDekafAuthentication { Tls = new TlsConfig() })).Should().NotThrow();

        KafkaConnection connection = Connection();
        KafkaDekafAuthentication authentication = new() { Tls = new TlsConfig() };

        FluentActions.Invoking(() => KafkaDekafExtensions.AddCluster(null!, "main", connection, authentication)).Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("options");
        FluentActions.Invoking(() => new KafkaEngineOptions().AddCluster(null!, connection, authentication)).Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("key");
        FluentActions.Invoking(() => new KafkaEngineOptions().AddCluster("main", null!, authentication)).Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("connection");
        FluentActions.Invoking(() => new KafkaEngineOptions().AddCluster("main", connection, (KafkaDekafAuthentication) null!)).Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("authentication");
    }

    // ---- 7: the driver

    [Fact]
    public void AddCluster_chooses_the_Dekaf_driver_and_a_second_driver_is_refused()
    {
        KafkaDekafAuthentication authentication = new() { Tls = new TlsConfig() };
        KafkaEngineOptions options = new();

        options.AddCluster("main", Connection(), authentication);

        options.Driver.Should().BeOfType<DekafDriver>();
        IKafkaDriver chosen = options.Driver!;
        options.UseDekaf();
        options.Driver.Should().BeSameAs(chosen);

        FluentActions.Invoking(() => options.UseConfluent()).Should().Throw<InvalidOperationException>().WithMessage(KafkaEngineText.TwoDrivers("Dekaf", "Confluent.Kafka"));

        KafkaEngineOptions confluentFirst = new();
        confluentFirst.UseConfluent();

        FluentActions.Invoking(() => confluentFirst.AddCluster("main", Connection(), authentication)).Should().Throw<InvalidOperationException>().WithMessage(KafkaEngineText.TwoDrivers("Confluent.Kafka", "Dekaf"));
        confluentFirst.Clusters.Should().BeEmpty();
    }

    // ---- 8: the surface

    [Fact]
    public void The_authentication_is_five_init_only_properties_and_nothing_more()
    {
        PropertyInfo[] properties = typeof(KafkaDekafAuthentication).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        properties.Select(static x => x.Name).Should().Equal(nameof(KafkaDekafAuthentication.Tls), nameof(KafkaDekafAuthentication.OAuthBearer), nameof(KafkaDekafAuthentication.OAuthBearerTokenProvider),
            nameof(KafkaDekafAuthentication.AwsMskIam), nameof(KafkaDekafAuthentication.Gssapi));
        properties.Select(static x => x.PropertyType).Should().Equal(
            typeof(TlsConfig), typeof(OAuthBearerConfig), typeof(Func<CancellationToken, ValueTask<OAuthBearerToken>>), typeof(AwsMskIamConfig), typeof(GssapiConfig));

        foreach (PropertyInfo property in properties)
        {
            property.GetMethod.Should().NotBeNull(property.Name);
            property.GetMethod!.IsPublic.Should().BeTrue(property.Name);
            property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Should().Contain(typeof(System.Runtime.CompilerServices.IsExternalInit), property.Name + " is init-only");
        }

        typeof(KafkaDekafAuthentication).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(static x => !x.IsSpecialName).Select(static x => x.Name).Should().Equal(nameof(ToString));
        typeof(KafkaDekafAuthentication).GetConstructors().Should().ContainSingle().Which.GetParameters().Should().BeEmpty();
    }

    // ---- 9: no secret is shown

    [Fact]
    public void ToString_names_what_is_set_and_never_a_value()
    {
        KafkaDekafAuthentication authentication = new()
        {
            Tls = new TlsConfig { ClientKeyPassword = "k3y-pa55" },
            OAuthBearer = new OAuthBearerConfig { TokenEndpointUrl = "http://127.0.0.1:1/token", ClientId = "id", ClientSecret = "s3cr3t-client" },
        };

        authentication.ToString().Should().Be("KafkaDekafAuthentication { Tls = set, OAuthBearer = set }");
        new KafkaDekafAuthentication().ToString().Should().Be("KafkaDekafAuthentication { }");

        KafkaClusterDefinition definition = Cluster(Connection(), authentication);
        string endpoint = ((KafkaNeutralConnection) definition.Connection).Consumer.ToString();

        endpoint.Should().Contain("ClientCallback = set").And.Contain("MechanismInCallbacks = OAuthBearer").And.NotContain("s3cr3t-client").And.NotContain("k3y-pa55");
    }

    // ---- 10: the settings reader

    private static KafkaClusterSettingsView Read(KafkaClusterDefinition definition, KafkaEngineOptions options) =>
        new DekafSettingsReader(KafkaEngineSnapshot.Take(options)).Read(definition);

    [Fact]
    public void The_settings_page_names_the_mechanism_and_that_the_authentication_is_given_and_never_a_value()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", Connection(), new KafkaDekafAuthentication { OAuthBearerTokenProvider = Provider() });
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("main");

        KafkaClusterSettingsView view = Read(definition, options);

        view.Host.Should().Contain(static x => x.Key == "sasl.mechanism" && x.Shown == "OAuthBearer");
        view.Host.Should().Contain(static x => x.Key == "builder callback" && x.Shown == KafkaDekafText.AuthenticationSet);
        view.Overrides.Should().Contain(static x => x.Key == "interceptors, host handlers and a builder callback" && x.EngineValue == KafkaDekafText.AuthenticationRunsChecked);
        view.TokenRefreshDeclared.Should().BeTrue();
        view.Host.Select(static x => x.Shown).Concat(view.Overrides.Select(static x => x.EngineValue)).Should().NotContain(static x => x.Contains("s3cr3t", StringComparison.Ordinal));
    }

    [Fact]
    public void The_settings_page_of_a_TLS_only_authentication_shows_TLS_on_and_no_mechanism()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", Connection(tls: false), new KafkaDekafAuthentication { Tls = new TlsConfig() });
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("main");

        KafkaClusterSettingsView view = Read(definition, options);

        view.Host.Should().Contain(static x => x.Key == "use.tls" && x.Shown == "true");
        view.Host.Should().Contain(static x => x.Key == "sasl.mechanism" && x.Shown == "None");
        view.TokenRefreshDeclared.Should().BeFalse();
    }

    [Fact]
    public void A_sources_callback_that_names_a_mechanism_shows_it_and_keeps_todays_callback_rows()
    {
        KafkaNeutralEndpoint side = new("127.0.0.1:1", "host") { ClientCallback = new Action<global::Dekaf.ConsumerBuilder<string, byte[]>>(static _ => { }), MechanismInCallbacks = "AwsMskIam" };
        KafkaNeutralEndpoint admin = side with { ClientCallback = new Action<AdminClientBuilder>(static _ => { }) };
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddRegistration("main", new KafkaNeutralConnection(side, admin), configure: null);
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("main");

        KafkaClusterSettingsView view = Read(definition, options);

        view.Host.Should().Contain(static x => x.Key == "sasl.mechanism" && x.Shown == "AwsMskIam");
        view.Host.Should().Contain(static x => x.Key == "builder callback" && x.Shown == KafkaDekafText.CallbackSet);
        view.Overrides.Should().Contain(static x => x.Key == "interceptors, host handlers and a builder callback" && x.EngineValue == KafkaDekafText.CallbackRunsChecked);
        view.TokenRefreshDeclared.Should().BeFalse("AwsMskIam is not an OAuth token refresh");
    }
}
