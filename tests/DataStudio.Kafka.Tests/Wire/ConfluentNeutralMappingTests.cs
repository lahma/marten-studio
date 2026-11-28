using Confluent.Kafka;

using DataStudio.Kafka.Confluent;
using DataStudio.Kafka.Core.Clusters;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// Decision 6 of the engine split: the neutral connection a cluster source contributes becomes Confluent's configuration in the driver, and nowhere else.
/// <c>security.protocol</c> follows from TLS and SASL (TLS and SASL: SASL_SSL; TLS: SSL; SASL: SASL_PLAINTEXT; neither: PLAINTEXT), the mechanism is mapped, and the consumer's
/// side and the admin client's side are mapped each from its own.
/// </summary>
public class ConfluentNeutralMappingTests
{
    [Theory]
    [InlineData(false, "None", "Plaintext", null)]
    [InlineData(true, "None", "Ssl", null)]
    [InlineData(false, "Plain", "SaslPlaintext", "Plain")]
    [InlineData(true, "Plain", "SaslSsl", "Plain")]
    [InlineData(true, "ScramSha256", "SaslSsl", "ScramSha256")]
    [InlineData(false, "ScramSha512", "SaslPlaintext", "ScramSha512")]
    public void The_protocol_follows_from_TLS_and_SASL_and_the_mechanism_is_mapped_on_both_sides(bool tls, string mechanismName, string protocol, string? expectedMechanism)
    {
        KafkaSaslMechanism mechanism = Enum.Parse<KafkaSaslMechanism>(mechanismName);
        KafkaNeutralEndpoint endpoint = new("broker-1:9093", "orders", tls, mechanism, mechanism == KafkaSaslMechanism.None ? null : "svc", mechanism == KafkaSaslMechanism.None ? null : "pw");

        ConfluentSettings settings = ConfluentNeutralMapping.Map(new KafkaNeutralConnection(endpoint));

        foreach (IReadOnlyDictionary<string, string> side in new[] { settings.ConsumerSettings, settings.AdminSettings })
        {
            side["bootstrap.servers"].Should().Be("broker-1:9093");
            side["client.id"].Should().Be("orders");
            side["security.protocol"].Should().Be(Enum.Parse<SecurityProtocol>(protocol).ToString().ToLowerInvariant() switch
            {
                "plaintext" => "plaintext",
                "ssl" => "ssl",
                "saslplaintext" => "sasl_plaintext",
                _ => "sasl_ssl",
            });

            if (expectedMechanism is null)
            {
                side.Should().NotContainKey("sasl.mechanism").And.NotContainKey("sasl.username").And.NotContainKey("sasl.password");
            }
            else
            {
                side["sasl.mechanism"].Should().Be(Enum.Parse<SaslMechanism>(expectedMechanism) switch
                {
                    SaslMechanism.Plain => "PLAIN",
                    SaslMechanism.ScramSha256 => "SCRAM-SHA-256",
                    _ => "SCRAM-SHA-512",
                });
                side["sasl.username"].Should().Be("svc");
                side["sasl.password"].Should().Be("pw");
            }
        }
    }

    [Fact]
    public void Each_side_is_mapped_from_its_own_endpoint_and_a_blank_client_id_is_left_out()
    {
        KafkaNeutralConnection connection = new(
            new KafkaNeutralEndpoint("consumer:9092", ClientId: " "),
            new KafkaNeutralEndpoint("admin:9092", UseTls: true));

        ConfluentSettings settings = ConfluentNeutralMapping.Map(connection);

        settings.ConsumerSettings["bootstrap.servers"].Should().Be("consumer:9092");
        settings.ConsumerSettings.Should().NotContainKey("client.id");
        settings.ConsumerSettings["security.protocol"].Should().Be("plaintext");
        settings.AdminSettings["bootstrap.servers"].Should().Be("admin:9092");
        settings.AdminSettings["security.protocol"].Should().Be("ssl");
    }

    [Fact]
    public void A_cluster_a_source_contributed_is_read_through_the_same_mapping_and_the_hosts_hook_rides_on_the_builder()
    {
        KafkaEngineOptions options = new();
        options.UseConfluent();
        bool called = false;
        KafkaClusterBuilder builder = new();
        builder.OAuthBearerTokenRefresh((_, _) => called = true);
        options.ClusterSources.Add(_ => new Support.FakeClusterSource(new KafkaClusterContribution(
            [new KafkaContributedCluster("wolverine", null, new KafkaNeutralConnection(new KafkaNeutralEndpoint("broker:9092", UseTls: true)), builder, [])],
            [])));

        KafkaClusterDefinition definition = new KafkaClusterRegistry(options, new ServiceCollection().BuildServiceProvider()).Get("wolverine");

        ConfluentCluster.ConsumerSettings(definition)["security.protocol"].Should().Be("ssl");
        ConfluentCluster.AdminSettings(definition)["bootstrap.servers"].Should().Be("broker:9092");
        ConfluentCluster.TokenRefresh(definition).Should().NotBeNull("the engine carried the builder's slot to the definition untouched");
        called.Should().BeFalse("the hook is only stored: it runs when librdkafka asks for a token");
    }

    [Fact]
    public void A_native_form_of_another_driver_cannot_be_read_by_the_wire()
    {
        KafkaEngineOptions options = new();
        options.UseConfluent();
        options.AddRegistration("main", new Foreign(), null);
        KafkaClusterDefinition definition = new(options.Clusters.Single(), []);

        FluentActions.Invoking(() => ConfluentCluster.Settings(definition)).Should().Throw<InvalidOperationException>().WithMessage("*another Kafka driver's*");
    }

    private sealed class Foreign : KafkaClusterConnection
    {
        public override string? BootstrapServers => "x:1";

        public override bool NamesBootstrapServers => true;
    }
}
