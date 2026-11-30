using Confluent.Kafka;

using DataStudio.Kafka.Confluent;
using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Support;
using DataStudio.Kafka.Tests.Support.FakeKafka;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// AGENTS.md D36, decisions 4 to 7 of the engine split: one driver per application, a driver for every cluster the engine reads, a connection a driver can use, and
/// the Confluent driver's calls that choose it.
/// </summary>
public class KafkaDriverTests
{
    private static KafkaNeutralConnection Neutral(string servers = "broker:9092") => new(new KafkaNeutralEndpoint(servers));

    [Fact]
    public void A_cluster_with_no_driver_is_a_startup_problem_that_names_the_call_and_the_package()
    {
        KafkaEngineOptions options = new();
        options.AddRegistration("main", Neutral(), null);

        IReadOnlyList<string> problems = KafkaEngineOptionsValidation.Validate(options);

        problems.Should().ContainSingle().Which.Should().Be("No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf).");
        FluentActions.Invoking(() => new KafkaClusterRegistry(options)).Should().Throw<InvalidOperationException>()
            .WithMessage("*No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf).*");
    }

    [Fact]
    public void A_cluster_source_with_no_driver_is_the_same_problem()
    {
        KafkaEngineOptions options = new();
        options.ClusterSources.Add(static _ => new FakeClusterSource(new KafkaClusterContribution([], [])));

        KafkaEngineOptionsValidation.Validate(options).Should().Contain(KafkaEngineText.NoDriver);
    }

    [Fact]
    public void A_host_with_no_cluster_and_no_source_needs_no_driver()
    {
        KafkaEngineOptions options = new();

        KafkaEngineOptionsValidation.Validate(options).Should().ContainSingle().Which.Should().Contain("At least one Kafka cluster is required");
        KafkaEngineOptionsValidation.Validate(options).Should().NotContain(KafkaEngineText.NoDriver);
    }

    [Fact]
    public void A_second_different_driver_is_refused_at_once_and_names_both()
    {
        KafkaEngineOptions options = new();
        options.UseDriver(new FakeKafkaDriver("Alpha"));

        FluentActions.Invoking(() => options.UseDriver(new FakeKafkaDriver("Beta"))).Should().Throw<InvalidOperationException>()
            .WithMessage("*Alpha*Beta*one Kafka driver*");
        options.Driver!.Name.Should().Be("Alpha");
    }

    [Fact]
    public void The_Confluent_calls_are_refused_after_another_driver_and_say_so()
    {
        KafkaEngineOptions options = new();
        options.UseDriver(new FakeKafkaDriver("Alpha"));

        FluentActions.Invoking(() => options.UseConfluent()).Should().Throw<InvalidOperationException>().WithMessage("*Alpha*Confluent.Kafka*");
        FluentActions.Invoking(() => options.AddCluster("main", new ClientConfig { BootstrapServers = "a:1" })).Should().Throw<InvalidOperationException>().WithMessage("*Alpha*Confluent.Kafka*");
        options.Clusters.Should().BeEmpty("a refused call adds no cluster");
    }

    [Fact]
    public void The_same_driver_twice_changes_nothing()
    {
        KafkaEngineOptions options = new();
        FakeKafkaDriver driver = new("Alpha");

        options.UseDriver(driver).Should().BeSameAs(driver);
        options.UseDriver(driver).Should().BeSameAs(driver);
        options.UseDriver(new FakeKafkaDriver("Alpha")).Should().BeSameAs(driver, "a driver of the same type and name is the driver already chosen");
    }

    [Fact]
    public void A_driver_of_another_type_with_the_same_name_is_refused_with_the_two_drivers_sentence_never_cast()
    {
        KafkaEngineOptions options = new();
        options.UseDriver(new FakeKafkaDriver("Confluent.Kafka"));

        FluentActions.Invoking(() => options.UseConfluent()).Should().Throw<InvalidOperationException>()
            .WithMessage(KafkaEngineText.TwoDrivers("Confluent.Kafka", "Confluent.Kafka"));
        FluentActions.Invoking(() => options.AddCluster("main", new ClientConfig { BootstrapServers = "a:1" })).Should().Throw<InvalidOperationException>()
            .WithMessage(KafkaEngineText.TwoDrivers("Confluent.Kafka", "Confluent.Kafka"));
        options.Clusters.Should().BeEmpty("a refused call adds no cluster");

        KafkaEngineOptions reverse = new();
        reverse.UseConfluent();

        FluentActions.Invoking(() => reverse.UseDriver(new FakeKafkaDriver("Confluent.Kafka"))).Should().Throw<InvalidOperationException>()
            .WithMessage(KafkaEngineText.TwoDrivers("Confluent.Kafka", "Confluent.Kafka"));
        reverse.Driver.Should().BeOfType<ConfluentDriver>();
    }

    [Fact]
    public void A_neutral_endpoint_prints_that_a_password_is_set_and_never_the_password()
    {
        KafkaNeutralEndpoint endpoint = new("broker:9092", "client", true, KafkaSaslMechanism.ScramSha512, "alice", "s3cr3t-pa55");
        KafkaNeutralConnection connection = new(endpoint);

        string text = endpoint.ToString();

        text.Should().NotContain("s3cr3t-pa55");
        text.Should().Contain("SaslPassword = set").And.Contain("BootstrapServers = broker:9092").And.Contain("SaslUsername = alice").And.Contain("SaslMechanism = ScramSha512");
        new KafkaNeutralEndpoint("broker:9092").ToString().Should().NotContain("SaslPassword");
        connection.ToString().Should().NotContain("s3cr3t-pa55");
        $"{connection.Consumer}{connection.Admin}".Should().NotContain("s3cr3t-pa55");
    }

    [Fact]
    public void The_Confluent_driver_keeps_the_password_out_of_what_it_prints()
    {
        KafkaNeutralConnection neutral = new(new KafkaNeutralEndpoint("broker:9092", null, false, KafkaSaslMechanism.Plain, "alice", "s3cr3t-pa55"));
        ConfluentConnection native = new(
            new ClientConfig { BootstrapServers = "a:1", SaslPassword = "s3cr3t-pa55" },
            new ClientConfig { BootstrapServers = "a:1", SaslPassword = "s3cr3t-pa55" });

        neutral.ToString().Should().NotContain("s3cr3t-pa55");
        native.ToString().Should().NotContain("s3cr3t-pa55");
        native.Resolved.ToString().Should().NotContain("s3cr3t-pa55", "the record prints its dictionaries by type, never by content");
        ConfluentNeutralMapping.Map(neutral).ToString().Should().NotContain("s3cr3t-pa55");
    }

    [Fact]
    public void UseConfluent_twice_and_AddCluster_beside_it_are_one_driver_and_the_last_options_apply()
    {
        KafkaEngineOptions options = new();

        options.UseConfluent();
        IKafkaDriver first = options.Driver!;
        options.AddCluster("main", new ClientConfig { BootstrapServers = "a:1" });
        options.UseConfluent(static x => x.GroupIdPrefix = "mine-");

        options.Driver.Should().BeSameAs(first).And.BeOfType<ConfluentDriver>().Which.GroupIdPrefix.Should().Be("mine-");
    }

    [Fact]
    public void Each_AddCluster_call_chooses_the_Confluent_driver_as_UseConfluent_does()
    {
        KafkaEngineOptions single = new();
        single.AddCluster("one", new ClientConfig { BootstrapServers = "a:1" });
        KafkaEngineOptions pair = new();
        pair.AddCluster("two", new ConsumerConfig { BootstrapServers = "a:1" }, new AdminClientConfig { BootstrapServers = "a:1" });

        single.Driver.Should().BeOfType<ConfluentDriver>();
        pair.Driver.Should().BeOfType<ConfluentDriver>();
        single.Clusters.Single().Connection.Should().BeOfType<ConfluentConnection>();
        KafkaEngineOptionsValidation.Validate(single).Should().BeEmpty();
        KafkaEngineOptionsValidation.Validate(pair).Should().BeEmpty();
    }

    [Fact]
    public void The_Confluent_driver_refuses_a_connection_made_for_another_driver()
    {
        ConfluentDriver driver = new();
        List<string> problems = [];

        driver.Validate("Cluster 'main'", new ForeignConnection(), problems);
        driver.Validate("Cluster 'ok'", Neutral(), problems);
        driver.Validate("Cluster 'native'", new ConfluentConnection(new ClientConfig { BootstrapServers = "a:1" }, new ClientConfig { BootstrapServers = "a:1" }), problems);

        problems.Should().ContainSingle().Which.Should().StartWith("Cluster 'main': the connection was made for another Kafka driver");
    }

    [Fact]
    public void The_options_validation_asks_the_driver_about_every_cluster_and_reports_its_problem()
    {
        KafkaEngineOptions options = new();
        options.UseConfluent();
        options.AddRegistration("main", new ForeignConnection(), null);

        KafkaEngineOptionsValidation.Validate(options).Should().ContainSingle().Which.Should().StartWith("Cluster 'main': the connection was made for another Kafka driver");
    }

    [Fact]
    public void The_driver_validates_a_contributed_cluster_too()
    {
        KafkaEngineOptions options = new();
        FakeKafkaDriver driver = new();
        options.UseDriver(driver);
        options.ClusterSources.Add(static _ => new FakeClusterSource(new KafkaClusterContribution([FakeClusterSource.Cluster("wolverine")], [])));

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        registry.Clusters.Should().ContainSingle();
        driver.Validated.Should().Contain("Cluster 'wolverine'", "the driver sees a contributed cluster too");
    }

    [Fact]
    public async Task The_wire_factory_and_the_settings_reader_come_from_the_driver_and_a_test_factory_registered_first_wins()
    {
        FakeKafkaCluster cluster = new(TimeProvider.System);
        FakeKafkaWireFactory fromDriver = new(cluster);
        KafkaEngineOptions options = new();
        options.UseDriver(new FakeKafkaDriver("Alpha", fromDriver));
        options.AddRegistration("main", Neutral(), null);

        ServiceCollection services = new();
        services.AddLogging();
        KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));
        await using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<IKafkaWireFactory>().Should().BeSameAs(fromDriver);
        provider.GetRequiredService<IKafkaClusterSettingsReader>().Should().NotBeNull();

        ServiceCollection first = new();
        first.AddLogging();
        FakeKafkaWireFactory test = new(cluster);
        first.AddSingleton<IKafkaWireFactory>(test);
        KafkaEngineRegistration.Add(first, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));
        await using ServiceProvider testProvider = first.BuildServiceProvider();

        testProvider.GetRequiredService<IKafkaWireFactory>().Should().BeSameAs(test, "TryAdd leaves the factory a test registered first");
    }

    [Fact]
    public async Task With_no_driver_the_engine_still_resolves_and_the_first_wire_says_why()
    {
        KafkaEngineOptions options = new();
        ServiceCollection services = new();
        services.AddLogging();
        KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));
        await using ServiceProvider provider = services.BuildServiceProvider();

        IKafkaWireFactory factory = provider.GetRequiredService<IKafkaWireFactory>();
        provider.GetRequiredService<IKafkaClusterSettingsReader>().Should().NotBeNull();

        FluentActions.Invoking(() => factory.Create(null!)).Should().Throw<InvalidOperationException>().WithMessage(KafkaEngineText.NoDriver);
    }

    /// <summary>A native connection of a driver that is not Confluent's.</summary>
    private sealed class ForeignConnection : KafkaClusterConnection
    {
        public override string? BootstrapServers => "foreign:9092";

        public override bool NamesBootstrapServers => true;
    }
}
