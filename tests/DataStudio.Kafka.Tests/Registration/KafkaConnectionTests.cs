using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// <c>KafkaConnection</c> and <c>KafkaEngineOptions.AddCluster(key, connection)</c> (AGENTS.md D36): the client-neutral cluster every driver reads, copied when the cluster is added, one endpoint
/// for both sides, and a password that is never printed.
/// </summary>
public class KafkaConnectionTests
{
    [Fact]
    public void AddCluster_takes_a_copy_and_one_endpoint_serves_both_sides()
    {
        KafkaEngineOptions options = new();
        KafkaConnection connection = new()
        {
            BootstrapServers = "a:9092,b:9092",
            ClientId = "orders",
            UseTls = true,
            SaslMechanism = KafkaSaslMechanism.ScramSha256,
            SaslUsername = "svc",
            SaslPassword = "pw",
        };

        options.AddCluster("main", connection);

        KafkaNeutralConnection stored = options.Clusters.Single().Connection.Should().BeOfType<KafkaNeutralConnection>().Subject;

        stored.Consumer.Should().BeSameAs(stored.Admin, "one endpoint for both sides");
        stored.Consumer.Should().Be(new KafkaNeutralEndpoint("a:9092,b:9092", "orders", true, KafkaSaslMechanism.ScramSha256, "svc", "pw"));
        stored.NamesBootstrapServers.Should().BeTrue();
        stored.BootstrapServers.Should().Be("a:9092,b:9092");
    }

    [Fact]
    public void A_change_to_the_instance_after_the_cluster_was_added_is_not_seen()
    {
        KafkaEngineOptions options = new();
        KafkaConnection connection = new() { BootstrapServers = "a:9092", SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "u", SaslPassword = "p" };
        options.AddCluster("main", connection);

        KafkaNeutralEndpoint before = ((KafkaNeutralConnection) options.Clusters.Single().Connection).Consumer;

        // The properties are init-only, so only a setter called through reflection can change the instance a host still holds.
        typeof(KafkaConnection).GetProperty(nameof(KafkaConnection.BootstrapServers))!.SetValue(connection, "other:1");
        typeof(KafkaConnection).GetProperty(nameof(KafkaConnection.SaslPassword))!.SetValue(connection, "changed");

        connection.BootstrapServers.Should().Be("other:1", "the instance did change");

        KafkaNeutralEndpoint after = ((KafkaNeutralConnection) options.Clusters.Single().Connection).Consumer;

        after.Should().Be(before);
        after.BootstrapServers.Should().Be("a:9092");
        after.SaslPassword.Should().Be("p", "the cluster kept the copy it took when it was added");
    }

    [Fact]
    public void Credentials_without_a_mechanism_are_dropped()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "a:9092", SaslUsername = "ignored", SaslPassword = "ignored" });

        ((KafkaNeutralConnection) options.Clusters.Single().Connection).Consumer.Should().Be(new KafkaNeutralEndpoint("a:9092"));
    }

    [Fact]
    public void The_options_configure_callback_and_the_key_are_carried()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "a:9092" }, static cluster => cluster.DisplayName("Main"));

        options.Clusters.Single().Key.Should().Be("main");
        options.Clusters.Single().Builder.DisplayNameText.Should().Be("Main");
    }

    [Fact]
    public void The_text_of_a_connection_says_that_a_password_is_set_and_never_shows_it()
    {
        KafkaConnection connection = new() { BootstrapServers = "a:9092", SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "alice", SaslPassword = "s3cr3t-pa55" };

        connection.ToString().Should().NotContain("s3cr3t-pa55").And.Contain("SaslPassword = set").And.Contain("SaslUsername = alice").And.Contain("BootstrapServers = a:9092");
        new KafkaConnection { BootstrapServers = "a:9092" }.ToString().Should().NotContain("SaslPassword");
    }

    [Fact]
    public void A_connection_with_no_servers_is_a_startup_problem()
    {
        KafkaEngineOptions options = new();
        options.UseDriver(new FakeKafkaDriver());
        options.AddCluster("main", new KafkaConnection { BootstrapServers = " " });

        KafkaEngineOptionsValidation.Validate(options).Should().Contain("Cluster 'main': the configuration has no bootstrap.servers.");
    }
}
