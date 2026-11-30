using Confluent.Kafka;

using Dekaf.Compression;
using Dekaf.Compression.Zstd;

using DataStudio.Kafka.Confluent;
using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using DekafCompressionType = Dekaf.Protocol.Records.CompressionType;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// AGENTS.md D36: the Dekaf driver is chosen by <c>UseDekaf()</c>, one driver to an application beside the Confluent one, and it reads the neutral connection only. The twin of
/// <c>KafkaDriverTests</c> for the second driver.
/// </summary>
public class KafkaDekafDriverTests
{
    private static KafkaNeutralConnection Neutral() => new(new KafkaNeutralEndpoint("broker:9092"));

    [Fact]
    public void UseDekaf_chooses_the_Dekaf_driver_and_twice_changes_nothing()
    {
        KafkaEngineOptions options = new();

        options.UseDekaf();
        IKafkaDriver first = options.Driver!;
        options.UseDekaf(static _ => { });

        options.Driver.Should().BeSameAs(first).And.BeOfType<DekafDriver>().Which.Name.Should().Be("Dekaf");
    }

    [Fact]
    public void A_cluster_added_with_a_neutral_connection_chooses_no_driver_and_UseDekaf_beside_it_validates()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "broker:9092" });

        options.Driver.Should().BeNull("AddCluster(KafkaConnection) selects no driver");
        KafkaEngineOptionsValidation.Validate(options).Should().ContainSingle().Which.Should().Be(KafkaEngineText.NoDriver);

        options.UseDekaf();

        KafkaEngineOptionsValidation.Validate(options).Should().BeEmpty();
        options.Clusters.Single().Connection.Should().BeOfType<KafkaNeutralConnection>();
    }

    [Fact]
    public void The_second_driver_is_refused_whichever_comes_first_and_names_both()
    {
        KafkaEngineOptions dekafFirst = new();
        dekafFirst.UseDekaf();

        FluentActions.Invoking(() => dekafFirst.UseConfluent()).Should().Throw<InvalidOperationException>().WithMessage(KafkaEngineText.TwoDrivers("Dekaf", "Confluent.Kafka"));
        FluentActions.Invoking(() => dekafFirst.AddCluster("main", new ClientConfig { BootstrapServers = "a:1" })).Should().Throw<InvalidOperationException>()
            .WithMessage(KafkaEngineText.TwoDrivers("Dekaf", "Confluent.Kafka"));
        dekafFirst.Clusters.Should().BeEmpty("a refused call adds no cluster");

        KafkaEngineOptions confluentFirst = new();
        confluentFirst.UseConfluent();

        FluentActions.Invoking(() => confluentFirst.UseDekaf()).Should().Throw<InvalidOperationException>().WithMessage(KafkaEngineText.TwoDrivers("Confluent.Kafka", "Dekaf"));
        confluentFirst.Driver.Should().BeOfType<ConfluentDriver>();
    }

    [Fact]
    public void The_Dekaf_driver_refuses_a_connection_made_for_another_driver_and_takes_the_neutral_one()
    {
        DekafDriver driver = new();
        List<string> problems = [];

        driver.Validate("Cluster 'main'", new ConfluentConnection(new ClientConfig { BootstrapServers = "a:1" }, new ClientConfig { BootstrapServers = "a:1" }), problems);
        driver.Validate("Cluster 'ok'", Neutral(), problems);

        problems.Should().ContainSingle().Which.Should().StartWith("Cluster 'main': the connection was made for another Kafka driver");
    }

    [Fact]
    public void The_Confluent_driver_takes_the_neutral_connection_a_cluster_added_with_AddCluster_has()
    {
        KafkaEngineOptions options = new();
        options.UseConfluent();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "broker:9092", UseTls = true, SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "u", SaslPassword = "p" });

        KafkaEngineOptionsValidation.Validate(options).Should().BeEmpty();
        ConfluentCluster.Settings(new KafkaClusterRegistry(options).Get("main")).ConsumerSettings["security.protocol"].Should().Be("sasl_ssl");
    }

    [Fact]
    public void The_settings_reader_shows_the_connection_and_never_the_password()
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "broker:9092", SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "alice", SaslPassword = "s3cr3t-pa55" });
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("main");

        KafkaClusterSettingsView view = new DekafSettingsReader(KafkaEngineSnapshot.Take(options)).Read(definition);

        view.Host.Should().Contain(static x => x.Key == "sasl.password" && x.Shown == "set" && x.Exposure == KafkaSettingExposure.Secret);
        view.Host.Should().Contain(static x => x.Key == "sasl.username" && x.Shown == "alice");
        view.Host.Select(static x => x.Shown).Should().NotContain("s3cr3t-pa55");
        view.Overrides.Select(static x => x.Key).Should().Contain(["allow.auto.create.topics", "group.id", "auto.offset.reset", "enable.metrics.push"]);
        view.TokenRefreshDeclared.Should().BeFalse();
    }

    [Fact]
    public async Task The_wire_factory_comes_from_the_driver_and_nothing_connects_to_make_it()
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "127.0.0.1:1" });

        ServiceCollection services = new();
        services.AddLogging();
        KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));
        await using ServiceProvider provider = services.BuildServiceProvider();

        IKafkaWireFactory factory = provider.GetRequiredService<IKafkaWireFactory>();

        factory.Should().BeOfType<DataStudio.Kafka.Dekaf.Wire.DekafWireFactory>().Which.AdminPool.ClientCount.Should().Be(0, "a client is created by the first call that needs it");
        provider.GetRequiredService<IKafkaClusterSettingsReader>().Should().BeOfType<DekafSettingsReader>();
    }

    [Fact]
    public void The_driver_registers_a_codec_only_where_the_registry_has_none()
    {
        // The registry is process-wide and the host's too (a Wolverine 7 host registers its own Zstd level): Register replaces, so the driver must not.
        CompressionCodecRegistry registry = new();
        CountingCodec host = new(new ZstdCompressionCodec(19));
        registry.Register(host);

        DekafDriver.RegisterCodecs(registry);

        registry.GetCodec(DekafCompressionType.Zstd).Should().BeSameAs(host, "the host's codec stays in force");
        registry.IsSupported(DekafCompressionType.Lz4).Should().BeTrue();
        registry.IsSupported(DekafCompressionType.Snappy).Should().BeTrue();

        // Idempotent: a second call replaces nothing either.
        ICompressionCodec lz4 = registry.GetCodec(DekafCompressionType.Lz4);
        DekafDriver.RegisterCodecs(registry);
        registry.GetCodec(DekafCompressionType.Lz4).Should().BeSameAs(lz4);
    }

    [Fact]
    public async Task A_codec_the_host_registered_first_is_still_the_one_in_force_after_UseDekaf_makes_its_wire_factory()
    {
        CompressionCodecRegistry registry = CompressionCodecRegistry.Default;
        registry.AddZstd();
        ICompressionCodec real = registry.GetCodec(DekafCompressionType.Zstd);
        CountingCodec host = new(real);
        registry.Register(host);

        try
        {
            KafkaEngineOptions options = new();
            options.UseDekaf();
            options.AddCluster("main", new KafkaConnection { BootstrapServers = "127.0.0.1:1" });

            ServiceCollection services = new();
            services.AddLogging();
            KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));
            await using ServiceProvider provider = services.BuildServiceProvider();

            provider.GetRequiredService<IKafkaWireFactory>().Should().BeOfType<DataStudio.Kafka.Dekaf.Wire.DekafWireFactory>();

            registry.GetCodec(DekafCompressionType.Zstd).Should().BeSameAs(host);
        }
        finally
        {
            registry.Register(real);
        }
    }
}
