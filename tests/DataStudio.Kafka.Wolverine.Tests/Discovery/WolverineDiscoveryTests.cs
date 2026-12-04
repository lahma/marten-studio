using System.Text.Json;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Internal;

using DataStudio.Kafka.Wolverine.Tests.Support;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;
using Wolverine.Runtime.Handlers;
using Wolverine.Runtime.Interop;
using Wolverine.Runtime.Routing;
using Wolverine.Runtime.Serialization;

namespace DataStudio.Kafka.Wolverine.Tests.Discovery;

/// <summary>
/// D43, decision 5: what a Wolverine application's Kafka configuration becomes in the Kafka module, over a <see cref="WolverineOptions" /> built in the test.
/// Wolverine's fluent configuration of an endpoint is deferred until its runtime compiles it, so the topics are shaped through the endpoints' own
/// public members, which is what the adapter reads.
/// </summary>
public class WolverineDiscoveryTests
{
    private static KafkaDiscoveredTopic Topic(KafkaContributedCluster cluster, string name) => cluster.Topics.Single(x => x.Name == name);

    [Fact]
    public void The_default_transport_is_the_wolverine_cluster_with_its_bootstrap_servers_and_display_name()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options, "kafka-1:9092,kafka-2:9092");

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        KafkaContributedCluster cluster = contribution.Clusters.Should().ContainSingle().Which;
        (cluster.Key, cluster.TenantId).Should().Be(("wolverine", null));
        cluster.Connection.Consumer.BootstrapServers.Should().Be("kafka-1:9092,kafka-2:9092");
        cluster.Connection.Admin.BootstrapServers.Should().Be("kafka-1:9092,kafka-2:9092");
        cluster.Builder.DisplayNameText.Should().Be("Wolverine");
    }

    [Fact]
    public void A_named_broker_is_its_own_cluster_keyed_with_the_slug_of_its_name()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);
        WolverineRig.Named(options, "Payments EU!", "pay:9092");

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine-payments-eu");
        contribution.Clusters[1].Builder.DisplayNameText.Should().Be("Wolverine · Payments EU!");
        contribution.Clusters[1].Connection.Consumer.BootstrapServers.Should().Be("pay:9092");
    }

    [Theory]
    [InlineData("payments", "payments")]
    [InlineData("Payments EU", "payments-eu")]
    [InlineData("  --a__b--  ", "a-b")]
    [InlineData("a---b", "a-b")]
    [InlineData("é", "")]
    [InlineData("ÄB", "b")]
    [InlineData("!!!", "")]
    [InlineData("Order.Service_2", "order-service-2")]
    public void The_slug_is_lower_case_with_other_characters_replaced_collapsed_and_trimmed(string name, string expected)
    {
        WolverineClusterSource.Slug(name).Should().Be(expected);
    }

    [Fact]
    public void A_broker_name_that_leaves_no_slug_is_noted_and_not_listed()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Named(options, "!!!", "x:9092");

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Should().BeEmpty();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("makes no cluster key");
    }

    [Fact]
    public void The_cluster_key_is_the_hosts_to_choose_and_a_bad_one_is_refused_when_it_is_set()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);
        WolverineRig.Named(options, "payments");

        WolverineRig.Contribute(options, static o => o.ClusterKey = "orders").Clusters.Select(static x => x.Key).Should().Equal("orders", "orders-payments");

        Action refuse = () => new KafkaEngineOptions().UseWolverineKafka(static o => o.ClusterKey = "Not A Key");

        refuse.Should().Throw<ArgumentException>().WithMessage("*ClusterKey*");
    }

    [Fact]
    public void A_key_that_a_host_cluster_holds_is_skipped_and_noted_and_the_hosts_cluster_stays()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            static host => host.AddRegistration("wolverine", new KafkaNeutralConnection(new KafkaNeutralEndpoint("host:9092")), null));

        registry.Clusters.Should().ContainSingle().Which.Source.Should().BeNull();
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("already registered");
    }

    [Fact]
    public void A_transport_with_no_bootstrap_servers_is_noted_and_not_listed()
    {
        WolverineOptions options = WolverineRig.Options();
        options.UseKafka("temp:9092");
        KafkaTransport transport = options.Transports.OfType<KafkaTransport>().Single();
        transport.ConsumerConfig.BootstrapServers = null;
        transport.AdminClientConfig.BootstrapServers = null;

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Should().BeEmpty();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("no bootstrap servers");
    }

    [Fact]
    public void A_transport_that_set_only_one_side_is_read_with_the_others_bootstrap_servers()
    {
        WolverineOptions options = WolverineRig.Options();
        options.UseKafka("temp:9092");
        KafkaTransport transport = options.Transports.OfType<KafkaTransport>().Single();
        transport.AdminClientConfig.BootstrapServers = null;

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which;

        cluster.Connection.Admin.BootstrapServers.Should().Be("temp:9092");
        transport.AdminClientConfig.BootstrapServers.Should().BeNull("the transport's own configuration is never written");
    }

    /// <summary>
    /// Wolverine 7's options carry the whole of the connection the studio can read: servers, client id, TLS, a SASL mechanism and its credentials. The adapter hands the engine
    /// the neutral connection, on the consumer's side and the admin client's alike; what a driver makes of it (Confluent's <c>security.protocol</c>, say) is the driver's
    /// and is tested with the driver.
    /// </summary>
    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    [InlineData(false, "None", null)]
    [InlineData(true, "None", null)]
    [InlineData(false, "Plain", "Plain")]
    [InlineData(true, "Plain", "Plain")]
    [InlineData(true, "ScramSha256", "ScramSha256")]
    [InlineData(false, "ScramSha512", "ScramSha512")]
    public void The_connection_is_read_from_the_options_into_the_neutral_connection(bool tls, string? mechanism, string? expectedMechanism)
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options, "broker-1:9093");

        foreach (KafkaClientOptions client in new KafkaClientOptions[] { transport.ConsumerConfig, transport.ProducerConfig, transport.AdminClientConfig })
        {
            client.ClientId = "orders";
            client.UseTls = tls;

            if (mechanism is not null)
            {
                client.SaslMechanism = Enum.Parse<global::Dekaf.Security.Sasl.SaslMechanism>(mechanism);
                client.SaslUsername = "svc";
                client.SaslPassword = "pw";
            }
        }

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which;

        foreach (KafkaNeutralEndpoint config in new[] { cluster.Connection.Consumer, cluster.Connection.Admin })
        {
            config.BootstrapServers.Should().Be("broker-1:9093");
            config.ClientId.Should().Be("orders");
            config.UseTls.Should().Be(tls);
            config.SaslMechanism.Should().Be(expectedMechanism is null ? KafkaSaslMechanism.None : Enum.Parse<KafkaSaslMechanism>(expectedMechanism));
            config.SaslUsername.Should().Be(expectedMechanism is null ? null : "svc", "a None mechanism is no SASL, so no credentials are carried");
            config.SaslPassword.Should().Be(expectedMechanism is null ? null : "pw");
        }

        transport.ConsumerConfig.SaslPassword.Should().Be(mechanism is null ? null : "pw", "the options are only read");
    }

    [Theory]
    [InlineData("Gssapi")]
    [InlineData("OAuthBearer")]
    [InlineData("AwsMskIam")]
    public void A_mechanism_wolverine_keeps_in_its_builder_callbacks_is_listed_with_its_name_and_the_callbacks_carried_unrun(string mechanism)
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        int runs = 0;
        transport.ConsumerConfig.SaslMechanism = Enum.Parse<global::Dekaf.Security.Sasl.SaslMechanism>(mechanism);
        transport.AdminClientConfig.SaslMechanism = Enum.Parse<global::Dekaf.Security.Sasl.SaslMechanism>(mechanism);
        options.UseKafka("broker:9092").ConfigureConsumerBuilders(_ => runs++).ConfigureAdminClientBuilders(_ => runs++);

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);
        KafkaNeutralConnection connection = contribution.Clusters.Should().ContainSingle().Which.Connection;

        contribution.Notes.Should().BeEmpty("the cluster is contributed: a driver that runs the callbacks lists it, any other refuses it in Validate");
        connection.Consumer.MechanismInCallbacks.Should().Be(mechanism);
        connection.Admin.MechanismInCallbacks.Should().Be(mechanism);
        connection.Consumer.SaslMechanism.Should().Be(KafkaSaslMechanism.None);
        connection.Consumer.ClientCallback.Should().NotBeNull();
        connection.Admin.ClientCallback.Should().NotBeNull();
        runs.Should().Be(0, "discovery runs no builder callback");
    }

    [Fact]
    public void A_mechanism_kept_in_callbacks_with_no_callback_is_still_carried_by_name_and_the_driver_refuses_it()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        transport.ConsumerConfig.SaslMechanism = global::Dekaf.Security.Sasl.SaslMechanism.OAuthBearer;

        KafkaNeutralConnection connection = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which.Connection;

        connection.Consumer.MechanismInCallbacks.Should().Be("OAuthBearer");
        connection.Consumer.ClientCallback.Should().BeNull("a transport with no callback holds only Wolverine's default no-op, which is not carried");
    }

    [Fact]
    public void The_consumer_and_admin_callbacks_are_carried_each_on_its_own_endpoint_and_the_producers_never()
    {
        WolverineOptions options = WolverineRig.Options();
        Action<global::Dekaf.ConsumerBuilder<string, byte[]>> consumer = _ => { };
        Action<global::Dekaf.Admin.AdminClientBuilder> admin = _ => { };
        Action<global::Dekaf.ProducerBuilder<string, byte[]>> producer = _ => { };
        options.UseKafka("broker:9092").ConfigureConsumerBuilders(consumer).ConfigureAdminClientBuilders(admin).ConfigureProducerBuilders(producer);

        KafkaNeutralConnection connection = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which.Connection;

        connection.Consumer.ClientCallback.Should().BeAssignableTo<Action<global::Dekaf.ConsumerBuilder<string, byte[]>>>().Which.GetInvocationList().Should().Contain(consumer);
        connection.Admin.ClientCallback.Should().BeAssignableTo<Action<global::Dekaf.Admin.AdminClientBuilder>>().Which.GetInvocationList().Should().Contain(admin);
        connection.Consumer.ToString().Should().Contain("ClientCallback = set").And.NotContain("Action");
    }

    [Fact]
    public void A_transport_whose_callbacks_are_Wolverines_own_default_carries_none()
    {
        WolverineOptions options = WolverineRig.Options();
        _ = WolverineRig.Default(options);

        KafkaNeutralConnection connection = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which.Connection;

        connection.Consumer.ClientCallback.Should().BeNull();
        connection.Admin.ClientCallback.Should().BeNull();
    }

    [Fact]
    public void A_named_brokers_callbacks_are_its_own()
    {
        WolverineOptions options = WolverineRig.Options();
        _ = WolverineRig.Default(options);
        options.AddNamedKafkaBroker(new BrokerName("second"), "named:9092").ConfigureConsumerBuilders(static _ => { });

        KafkaContributedCluster[] clusters = [.. WolverineRig.Contribute(options).Clusters];

        clusters.Single(static x => x.TenantId is null && x.Key.EndsWith("second", StringComparison.Ordinal)).Connection.Consumer.ClientCallback.Should().NotBeNull();
        clusters.Single(static x => !x.Key.EndsWith("second", StringComparison.Ordinal)).Connection.Consumer.ClientCallback.Should().BeNull();
    }

    [Fact]
    public void A_tenants_child_transport_carries_the_parents_callbacks_and_its_own_additions_once_Wolverine_has_composed_them()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport parent = WolverineRig.Default(options, "parent:9092");
        WolverineRig.Listen(parent, "a.v1");
        options.UseKafka("parent:9092").ConfigureConsumerBuilders(static _ => { }).AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, parent);

        KafkaContributedCluster tenant = WolverineRig.Contribute(options).Clusters.Single(static x => x.TenantId == "acme");

        tenant.Connection.Consumer.ClientCallback.Should().NotBeNull("the child has the parent's callbacks after KafkaTenant.Compile, which the adapter reads only after the application started");
    }

    [Fact]
    public void A_transport_that_set_only_one_side_is_read_with_the_others_whole_connection()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options, "secure:9094");
        transport.ConsumerConfig.UseTls = true;
        transport.ConsumerConfig.SaslMechanism = global::Dekaf.Security.Sasl.SaslMechanism.ScramSha256;
        transport.ConsumerConfig.SaslUsername = "svc";
        transport.ConsumerConfig.SaslPassword = "pw";
        transport.AdminClientConfig.BootstrapServers = null;

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which;

        cluster.Connection.Admin.BootstrapServers.Should().Be("secure:9094");
        cluster.Connection.Admin.UseTls.Should().BeTrue();
        cluster.Connection.Admin.SaslMechanism.Should().Be(KafkaSaslMechanism.ScramSha256);
        cluster.Connection.Admin.SaslUsername.Should().Be("svc");
    }

    [Fact]
    public void Roles_and_message_types_follow_the_listener_and_the_subscriptions()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic listener = WolverineRig.Listen(transport, "checkout.v1");
        listener.MessageType = typeof(PlaceOrder);
        WolverineRig.Send<OrderPlaced>(transport, "checkout.confirmed.v1");
        KafkaTopic both = WolverineRig.Listen(transport, "echo.v1");
        both.Subscriptions.Add(new Subscription { Scope = RoutingScope.Namespace, Match = "Orders.Events" });
        both.Subscriptions.Add(new Subscription { Scope = RoutingScope.Assembly, Match = "Orders" });
        both.Subscriptions.Add(new Subscription { Scope = RoutingScope.Implements, Match = "Orders.IEvent" });
        both.Subscriptions.Add(new Subscription { Scope = RoutingScope.All });

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Should().ContainSingle().Which;

        Topic(cluster, "checkout.v1").Role.Should().Be(KafkaTopicRole.Listener);
        Topic(cluster, "checkout.v1").MessageTypes.Should().Equal(typeof(PlaceOrder).FullName);
        Topic(cluster, "checkout.confirmed.v1").Role.Should().Be(KafkaTopicRole.Sender);
        Topic(cluster, "checkout.confirmed.v1").MessageTypes.Should().Equal(typeof(OrderPlaced).FullName);
        Topic(cluster, "echo.v1").Role.Should().Be(KafkaTopicRole.ListenerAndSender);
        Topic(cluster, "echo.v1").MessageTypes.Should().Equal("namespace Orders.Events", "assembly Orders", "implements Orders.IEvent", "all messages");
        cluster.Topics.Select(static x => x.Name).Should().Equal("checkout.confirmed.v1", "checkout.v1", "echo.v1");
    }

    [Fact]
    public void At_most_twenty_message_types_are_listed_for_a_topic()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic sender = transport.Topics["many.v1"];

        for (int i = 0; i < 30; i++)
        {
            sender.Subscriptions.Add(new Subscription { Scope = RoutingScope.Type, Match = "Orders.Type" + i });
        }

        WolverineRig.Contribute(options).Clusters.Single().Topics.Single().MessageTypes.Should().HaveCount(20);
    }

    [Fact]
    public void The_wolverine_topics_marker_and_an_endpoint_nothing_uses_are_not_topics()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        transport.Topics[KafkaTopic.WolverineTopicsName].IsListener = true;
        transport.Topics[KafkaTopic.WolverineTopicsName].Subscriptions.Add(new Subscription { Scope = RoutingScope.All });
        _ = transport.Topics["unused.v1"];
        WolverineRig.Listen(transport, "real.v1");

        WolverineRig.Contribute(options).Clusters.Single().Topics.Select(static x => x.Name).Should().Equal("real.v1");
    }

    [Fact]
    public void A_topic_on_another_cluster_is_skipped_and_noted_by_name_on_the_page_only()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options, "main:9092");
        WolverineRig.Listen(transport, "local.v1");
        KafkaTopic elsewhere = WolverineRig.Listen(transport, "elsewhere.v1");
        WolverineRig.OwnConsumerConfig(elsewhere, new KafkaConsumerOptions { BootstrapServers = "other:9092" });
        KafkaTopic sameCluster = WolverineRig.Listen(transport, "same.v1");
        WolverineRig.OwnConsumerConfig(sameCluster, new KafkaConsumerOptions { BootstrapServers = " main:9092 " });

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Single().Topics.Select(static x => x.Name).Should().Equal("local.v1", "same.v1");
        KafkaSourceNote note = contribution.Notes.Should().ContainSingle().Which;
        note.Text.Should().Contain("elsewhere.v1").And.Contain("another cluster");
        note.What.Should().NotContain("elsewhere");
        note.Reason.Should().NotContain("elsewhere");
    }

    /// <summary>Since 7.0.0-rc.5 (GH-6100) a tenant's listeners run in the tenant's own group when it sets one, for every topic that has no group of its own or whose group is the default cluster's (<c>KafkaTopic.GetTenantConsumerConfig</c>).</summary>
    [Fact]
    public void A_tenant_that_sets_a_consumer_group_lists_it_for_the_topics_that_have_the_parents_and_for_no_other()
    {
        WolverineOptions options = WolverineRig.Options("orders-app");
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "a.v1");
        WolverineRig.OwnConsumerConfig(WolverineRig.Listen(transport, "b.v1"), new KafkaConsumerOptions { GroupId = "topic-group" });
        WolverineRig.OwnConsumerConfig(WolverineRig.Listen(transport, "a.v1.retry.5s"), new KafkaConsumerOptions { GroupId = "orders-app-retry" });
        options.UseKafka("broker:9092")
            .AddTenant("acme", "tenant-a:9092")
            .AddTenant("tenant-b", t => t.ConfigureClient(static c => c.BootstrapServers = "tenant-b:9092").ConfigureConsumers(static c => c.GroupId = "tenant-b-group"));
        WolverineRig.ConnectTenants(options, transport);

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        KafkaContributedCluster parent = contribution.Clusters.Single(static x => x.TenantId is null);
        KafkaContributedCluster plain = contribution.Clusters.Single(static x => x.TenantId == "acme");
        KafkaContributedCluster own = contribution.Clusters.Single(static x => x.TenantId == "tenant-b");

        Topic(parent, "a.v1").ConsumerGroup.Should().Be("orders-app");
        Topic(plain, "a.v1").ConsumerGroup.Should().Be("orders-app", "a tenant that sets no group runs in the parent's");
        Topic(own, "a.v1").ConsumerGroup.Should().Be("tenant-b-group", "a topic with no group of its own takes the tenant's");
        Topic(own, "b.v1").ConsumerGroup.Should().Be("topic-group", "a topic's own group stays");
        Topic(own, "a.v1.retry.5s").ConsumerGroup.Should().Be("orders-app-retry", "a retry tier's group stays");
    }

    [Fact]
    public void The_consumer_group_is_the_topics_own_then_the_transports_then_the_service_name()
    {
        WolverineOptions options = WolverineRig.Options("service-name");
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "a.v1");
        WolverineRig.OwnConsumerConfig(WolverineRig.Listen(transport, "b.v1"), new KafkaConsumerOptions { GroupId = "topic-group" });

        KafkaContributedCluster fromService = WolverineRig.Contribute(options).Clusters.Single();

        Topic(fromService, "a.v1").ConsumerGroup.Should().Be("service-name");
        Topic(fromService, "b.v1").ConsumerGroup.Should().Be("topic-group");

        transport.ConsumerConfig.GroupId = "transport-group";
        KafkaContributedCluster fromTransport = WolverineRig.Contribute(options).Clusters.Single();

        Topic(fromTransport, "a.v1").ConsumerGroup.Should().Be("transport-group");
        Topic(fromTransport, "b.v1").ConsumerGroup.Should().Be("topic-group");
        fromTransport.Builder.ConsumerGroups.Should().BeEmpty("a listener's group travels with its topic, not as a group of the whole cluster");
    }

    [Fact]
    public void A_sender_has_no_consumer_group()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        transport.ConsumerConfig.GroupId = "g";
        WolverineRig.Send<OrderPlaced>(transport, "out.v1");

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        Topic(cluster, "out.v1").ConsumerGroup.Should().BeNull();
        cluster.Builder.ConsumerGroups.Should().BeEmpty();
    }

    [Fact]
    public void A_topic_group_lists_each_of_its_topics_as_a_listener()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);
        options.ListenToKafkaTopics("group-a.v1", "group-b.v1");

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        cluster.Topics.Select(static x => (x.Name, x.Role)).Should().Equal(("group-a.v1", KafkaTopicRole.Listener), ("group-b.v1", KafkaTopicRole.Listener));
    }

    [Fact]
    public void The_native_dead_letter_topic_is_listed_when_any_endpoint_enables_it_and_it_is_not_a_listener()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "checkout.v1").NativeDeadLetterQueueEnabled = true;
        _ = transport.Topics[transport.DeadLetterQueueTopicName];

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        KafkaDiscoveredTopic dead = Topic(cluster, "wolverine-dead-letter-queue");
        dead.Role.Should().Be(KafkaTopicRole.DeadLetter);
        dead.Description.Should().Be("Wolverine dead letters");
        dead.ConsumerGroup.Should().BeNull("Wolverine never consumes it by default");
        Topic(cluster, "checkout.v1").ConsumerGroup.Should().Be("orders-app");
    }

    [Fact]
    public void Without_native_dead_letters_no_dead_letter_topic_is_listed()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "checkout.v1");

        WolverineRig.Contribute(options).Clusters.Single().Topics.Select(static x => x.Name).Should().Equal("checkout.v1");
    }

    [Fact]
    public void A_custom_dead_letter_topic_name_is_the_one_listed()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        transport.DeadLetterQueueTopicName = "orders.dlq";
        WolverineRig.Listen(transport, "checkout.v1").NativeDeadLetterQueueEnabled = true;

        WolverineRig.Contribute(options).Clusters.Single().Topics.Select(static x => x.Name).Should().Equal("checkout.v1", "orders.dlq");
    }

    [Fact]
    public void A_retry_tier_of_a_discovered_topic_says_so()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "checkout.v1");
        WolverineRig.Listen(transport, "checkout.v1.retry.30s");
        WolverineRig.Listen(transport, "orphan.retry.5m");

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        Topic(cluster, "checkout.v1.retry.30s").Description.Should().Be("Wolverine retry tier of checkout.v1");
        Topic(cluster, "checkout.v1").Description.Should().Be("Wolverine listener");
        Topic(cluster, "orphan.retry.5m").Description.Should().Be("Wolverine listener", "its source is not a topic found here");
    }

    /// <summary>
    /// A Wolverine 7 producer whose options choose no partitioner and whose host did not call <c>RestoreV6Defaults()</c> partitions with Dekaf's default, which is Kafka's murmur2
    /// (the Java client's hash; read at Dekaf <c>v1.25.0</c> and <c>v1.30.0</c>), so every topic that is sent to claims murmur2 (the variant for which an empty key decides no partition: Dekaf's default parks one on a sticky partition). The choices that change the claim are in
    /// <c>WolverinePartitionerTests</c>.
    /// </summary>
    [Fact]
    public void The_partitioner_claim_is_Dekafs_default_murmur2_for_every_topic_when_nothing_chooses_one()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Send<OrderPlaced>(transport, "out.v1");
        KafkaTopic own = WolverineRig.Send<OrderPlaced>(transport, "own.v1");
        WolverineRig.OwnProducerConfig(own, new KafkaProducerOptions { BootstrapServers = "broker:9092" });

        WolverineRig.Contribute(options).Clusters.Single().Topics.Select(static x => x.Partitioner).Should().AllSatisfy(static x => x.Should().BeSameAs(WolverineTopicReader.StickyMurmur2));
        WolverineRig.Contribute(options).Clusters.Single().Topics.Should().HaveCount(2);
    }

    [Fact]
    public void A_topic_serialized_as_CloudEvents_is_declared_so_and_names_its_serializer()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic cloud = WolverineRig.Listen(transport, "cloud.v1");
        cloud.DefaultSerializer = new CloudEventsMapper(new HandlerGraph(), new JsonSerializerOptions());
        WolverineRig.Listen(transport, "plain.v1");

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        Topic(cluster, "cloud.v1").CloudEvents.Should().BeTrue();
        Topic(cluster, "cloud.v1").Serializer.Should().Be(nameof(CloudEventsMapper));
        Topic(cluster, "plain.v1").CloudEvents.Should().BeFalse();
        Topic(cluster, "plain.v1").Serializer.Should().BeNull();
    }

    [Fact]
    public void A_CloudEvents_topic_is_decoded_as_CloudEvents_unless_the_host_declared_a_decoder()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "cloud.v1").DefaultSerializer = new CloudEventsMapper(new HandlerGraph(), new JsonSerializerOptions());
        WolverineRig.Listen(transport, "declared.v1").DefaultSerializer = new CloudEventsMapper(new HandlerGraph(), new JsonSerializerOptions());

        KafkaClusterRegistry registry = WolverineRig.Registry(options, static host => host.Topic("declared.v1", static t => t.Value(KafkaDecoders.Json)));

        KafkaClusterDefinition definition = registry.Get("wolverine");
        KafkaDecoders.BuiltInKind(definition.Descriptor("cloud.v1").Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.CloudEvents);
        KafkaDecoders.BuiltInKind(definition.Descriptor("declared.v1").Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.Json);
    }

    [Fact]
    public void A_host_declaration_keeps_its_redaction_rules_and_discovery_adds_none()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "customers.v1");
        WolverineRig.Listen(transport, "other.v1");

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            static host => host.Topic("customers.v1", static t => t.Redact(static r => r.Header("customer-email"))));

        KafkaClusterDefinition definition = registry.Get("wolverine");
        definition.Descriptor("customers.v1").Settings.Rules!.Declared.Should().ContainSingle(static x => x.Field == "customer-email");
        definition.Descriptor("customers.v1").Discovered.Should().NotBeNull();
        definition.Descriptor("other.v1").Settings.Rules.Should().BeNull("discovery adds no rule: the host declares them");
        definition.Descriptor("other.v1").Declared.Should().BeTrue();
        definition.Descriptor("other.v1").KeyFormatDeclared.Should().BeTrue("Wolverine writes UTF-8 keys, so the format is declared and not assumed");
    }

    [Fact]
    public void A_custom_envelope_mapper_is_said_in_the_description()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic custom = WolverineRig.Listen(transport, "custom.v1");
        custom.EnvelopeMapper = new CustomMapper();

        WolverineRig.Contribute(options).Clusters.Single().Topics.Single().Description.Should().Be(
            "Wolverine listener" + KafkaWolverineText.CustomEnvelopeMapper);
    }

    [Fact]
    public void More_than_500_topics_list_the_first_500_by_name_and_say_so()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);

        for (int i = 0; i < 520; i++)
        {
            WolverineRig.Listen(transport, "topic-" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        }

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Single().Topics.Should().HaveCount(500);
        contribution.Clusters.Single().Topics[^1].Name.Should().Be("topic-0499");
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("first 500");
    }

    [Fact]
    public void The_hook_is_applied_to_each_clusters_builder_and_is_told_the_broker_name()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);
        WolverineRig.Named(options, "payments");
        List<string?> brokers = [];

        KafkaClusterContribution contribution = WolverineRig.Contribute(
            options,
            o => o.Cluster((broker, builder) =>
            {
                brokers.Add(broker);
                builder.DisplayName("Mine " + (broker ?? "default")).Environment("production");
                // What a driver package's builder call (the Confluent driver's OAuthBearerTokenRefresh) stores, which the adapter carries untouched.
                builder.DriverState = "a driver's state";
            }));

        brokers.Should().Equal(null, "payments");
        contribution.Clusters.Select(static x => x.Builder.DisplayNameText).Should().Equal("Mine default", "Mine payments");
        contribution.Clusters.Should().OnlyContain(static x => x.Builder.EnvironmentText == "production" && x.Builder.DriverState != null);
    }

    [Fact]
    public void A_topic_the_hook_declares_replaces_the_discovered_descriptor_field_by_field()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "checkout.v1").DefaultSerializer = new CloudEventsMapper(new HandlerGraph(), new JsonSerializerOptions());

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            configure: static o => o.Cluster(static (_, b) => b.Topic("checkout.v1", static t => t.Description("Checkout commands").Key(KafkaKeyFormat.Utf8String))));

        KafkaTopicDescriptor descriptor = registry.Get("wolverine").Descriptor("checkout.v1");

        descriptor.Description.Should().Be("Checkout commands");
        KafkaDecoders.BuiltInKind(descriptor.Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.CloudEvents, "the host left the decoder open, and Wolverine said CloudEvents");
        descriptor.Discovered.Should().NotBeNull();
    }

    [Fact]
    public void A_hook_that_throws_is_noted_and_the_cluster_is_still_listed()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static o => o.Cluster(static (_, _) => throw new InvalidOperationException("secret")));

        contribution.Clusters.Should().ContainSingle();
        KafkaSourceNote note = contribution.Notes.Should().ContainSingle().Which;
        note.Text.Should().Contain("InvalidOperationException").And.NotContain("secret");
    }

    [Fact]
    public void Without_Wolverine_registered_the_source_says_so_and_lists_nothing()
    {
        KafkaClusterContribution contribution = WolverineRig.Contribute(null);

        contribution.Clusters.Should().BeEmpty();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("not registered");
    }

    [Fact]
    public void A_Wolverine_with_no_Kafka_transport_says_so()
    {
        KafkaClusterContribution contribution = WolverineRig.Contribute(WolverineRig.Options());

        contribution.Clusters.Should().BeEmpty();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("no Kafka transport");
    }

    [Fact]
    public void At_most_fifty_consumer_groups_are_handed_over_and_the_rest_noted()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);

        for (int i = 0; i < 60; i++)
        {
            string name = "group-topic-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            WolverineRig.OwnConsumerConfig(WolverineRig.Listen(transport, name), new KafkaConsumerOptions { GroupId = "g" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) });
        }

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Single().Topics.Select(static x => x.ConsumerGroup).Distinct().Should().HaveCount(60, "every topic keeps its own group");
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("first 50");
        KafkaClusterRegistry registry = WolverineRig.Registry(options);
        registry.Clusters.Should().ContainSingle("the cluster passes the registry's own rules");
        registry.Get("wolverine").ConsumerGroups.Should().HaveCount(50);
    }

    [Fact]
    public void The_registration_adds_one_source_and_reads_nothing_until_the_registry_is_built()
    {
        KafkaEngineOptions engine = new();

        engine.UseWolverineKafka().Should().BeSameAs(engine);

        engine.ClusterSources.Should().ContainSingle();
    }

    private sealed record PlaceOrder;

    private sealed record OrderPlaced;

    private sealed class CustomMapper : IKafkaEnvelopeMapper
    {
        public void MapIncomingToEnvelope(Envelope envelope, global::Dekaf.Consumer.ConsumeResult<string, byte[]> incoming)
        {
        }

        public void MapEnvelopeToOutgoing(Envelope envelope, OutgoingKafkaRecord outgoing)
        {
        }
    }

    [Fact]
    public void Four_listeners_with_four_groups_pair_each_group_with_its_own_topic_and_declare_none_for_the_cluster()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);

        for (int i = 1; i <= 4; i++)
        {
            WolverineRig.OwnConsumerConfig(WolverineRig.Listen(transport, "t" + i), new KafkaConsumerOptions { GroupId = "g" + i });
        }

        WolverineRig.Send<OrderPlaced>(transport, "out.v1");

        KafkaContributedCluster cluster = WolverineRig.Contribute(options).Clusters.Single();

        cluster.Topics.Select(static x => (x.Name, x.ConsumerGroup)).Should().Equal(
            ("out.v1", null), ("t1", "g1"), ("t2", "g2"), ("t3", "g3"), ("t4", "g4"));
        cluster.Builder.ConsumerGroups.Should().BeEmpty();

        KafkaClusterDefinition definition = WolverineRig.Registry(options).Get("wolverine");
        definition.DiscoveredConsumerGroups.Should().Equal("g1", "g2", "g3", "g4");
        definition.GroupsOf("t2").Should().Equal(("g2", false));
        definition.GroupsOf("out.v1").Should().BeEmpty("a topic it only publishes to shows no group");
        definition.GroupsOf("unknown").Should().BeEmpty();
    }

    [Fact]
    public void A_group_the_host_declares_in_a_callback_is_cluster_wide_and_the_one_a_listener_names_is_not()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "orders");

        KafkaClusterDefinition definition = WolverineRig.Registry(
            options,
            configure: static w => w.Cluster(static (_, builder) => builder.ConsumerGroup("audit").ConsumerGroup("orders-app"))).Get("wolverine");

        definition.GroupsOf("orders").Should().Equal(("audit", true), ("orders-app", false));
        definition.ConsumerGroups.Should().Equal("audit", "orders-app");
    }

    [Fact]
    public void A_custom_serializer_the_host_declared_makes_its_topics_CloudEvents_and_so_does_a_subclass_or_an_interface_it_implements()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Listen(transport, "own.v1").DefaultSerializer = new StructuredSerializer();
        WolverineRig.Listen(transport, "sub.v1").DefaultSerializer = new StructuredSubclass();
        WolverineRig.Listen(transport, "iface.v1").DefaultSerializer = new OtherSerializer();
        WolverineRig.Listen(transport, "undeclared.v1").DefaultSerializer = new UndeclaredSerializer();
        WolverineRig.Listen(transport, "none.v1");

        KafkaContributedCluster declared = WolverineRig.Contribute(
            options,
            static w => w.CloudEventsSerializer<StructuredSerializer>().CloudEventsSerializer(MarkedType)).Clusters.Single();

        Topic(declared, "own.v1").CloudEvents.Should().BeTrue();
        Topic(declared, "iface.v1").CloudEvents.Should().BeTrue("an implementation of a declared interface is assignable to it");
        Topic(declared, "undeclared.v1").CloudEvents.Should().BeFalse();
        Topic(declared, "none.v1").CloudEvents.Should().BeFalse();

        KafkaContributedCluster byBase = WolverineRig.Contribute(options, static w => w.CloudEventsSerializer<StructuredBase>()).Clusters.Single();

        Topic(byBase, "sub.v1").CloudEvents.Should().BeTrue("a subclass is assignable to the declared type");
        Topic(byBase, "own.v1").CloudEvents.Should().BeFalse("StructuredSerializer does not derive from the declared base");
        Topic(byBase, "undeclared.v1").CloudEvents.Should().BeTrue();

        KafkaContributedCluster nothing = WolverineRig.Contribute(options).Clusters.Single();

        Topic(nothing, "own.v1").CloudEvents.Should().BeFalse("nothing is sniffed: without the declaration the custom serializer is not CloudEvents");
        Topic(nothing, "own.v1").Serializer.Should().Be(nameof(StructuredSerializer));
    }

    [Fact]
    public void A_declared_serializer_makes_the_registry_decode_the_topic_as_CloudEvents()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "own.v1").DefaultSerializer = new StructuredSerializer();

        KafkaClusterRegistry registry = WolverineRig.Registry(options, configure: static w => w.CloudEventsSerializer<StructuredSerializer>());

        KafkaDecoders.BuiltInKind(registry.Get("wolverine").Descriptor("own.v1").Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.CloudEvents);
    }

    [Fact]
    public void The_CloudEvents_serializer_option_checks_its_argument_and_chains()
    {
        KafkaWolverineOptions options = new();

        options.CloudEventsSerializer<StructuredSerializer>().Should().BeSameAs(options);
        options.CloudEventsSerializer(MarkedType).Should().BeSameAs(options);
        FluentActions.Invoking(() => options.CloudEventsSerializer(null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => options.CloudEventsSerializer(typeof(List<>))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => options.CloudEventsSerializer(ObjectType)).Should().Throw<ArgumentException>("object would mark every endpoint with a serializer");
        FluentActions.Invoking(() => options.CloudEventsSerializer<object>()).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => options.CloudEventsSerializer<string>()).Should().Throw<ArgumentException>("it is not a serializer");
        options.CloudEventsSerializer<IMessageSerializer>().Should().BeSameAs(options);
    }

    [Fact]
    public void An_excluded_broker_is_not_discovered_at_all_and_the_others_are()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "orders");
        WolverineRig.Listen(WolverineRig.Named(options, "besteffort", "broker:9092"), "orders");
        WolverineRig.Listen(WolverineRig.Named(options, "other", "other:9092"), "other");

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static w => w.ExcludeBroker("besteffort"));

        contribution.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine-other");
        contribution.Notes.Should().BeEmpty("a broker the host left out is not a failure");

        WolverineRig.Contribute(options, static w => w.ExcludeBroker("besteffort").ExcludeBroker("other")).Clusters.Select(static x => x.Key).Should().Equal("wolverine");
        WolverineRig.Contribute(options, static w => w.ExcludeBroker("BestEffort")).Clusters.Should().HaveCount(3, "the name is matched ordinally");
    }

    [Fact]
    public void Only_a_named_brokers_clusters_and_its_tenants_can_be_left_out()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "orders");
        KafkaTransport named = WolverineRig.Named(options, "besteffort", "broker:9092");
        WolverineRig.Listen(named, "orders");
        options.AddNamedKafkaBroker(new BrokerName("besteffort"), "broker:9092").AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, named);

        WolverineRig.Contribute(options).Clusters.Select(static x => (x.Key, x.TenantId, x.CanBeLeftOut)).Should().Equal(
            ("wolverine", null, false), ("wolverine-besteffort", null, true), ("wolverine-besteffort", "acme", true));
    }

    [Fact]
    public void The_exclude_broker_option_checks_its_argument_and_chains()
    {
        KafkaWolverineOptions options = new();

        options.ExcludeBroker("besteffort").Should().BeSameAs(options);
        FluentActions.Invoking(() => options.ExcludeBroker(" ")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => options.ExcludeBroker(null!)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Two_named_brokers_on_the_same_servers_are_two_clusters_with_the_same_servers_key_whatever_the_order()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options, "b:9092, a:9092"), "orders");
        WolverineRig.Listen(WolverineRig.Named(options, "besteffort", " a:9092,b:9092"), "orders");
        WolverineRig.Named(options, "elsewhere", "c:9092");

        KafkaClusterRegistry registry = WolverineRig.Registry(options);

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine-besteffort", "wolverine-elsewhere");
        registry.Get("wolverine").ServersKey.Should().NotBeNull().And.Be(registry.Get("wolverine-besteffort").ServersKey);
        registry.Get("wolverine-elsewhere").ServersKey.Should().NotBe(registry.Get("wolverine").ServersKey);
    }

    private class StructuredBase : IMessageSerializer
    {
        public string ContentType => "application/json";

        public byte[] Write(Envelope envelope) => [];

        public object ReadFromData(Type messageType, Envelope envelope) => new();

        public object ReadFromData(byte[] data) => new();

        public byte[] WriteMessage(object message) => [];
    }

    private sealed class StructuredSerializer : IMessageSerializer
    {
        public string ContentType => "application/json";

        public byte[] Write(Envelope envelope) => [];

        public object ReadFromData(Type messageType, Envelope envelope) => new();

        public object ReadFromData(byte[] data) => new();

        public byte[] WriteMessage(object message) => [];
    }

    private sealed class StructuredSubclass : StructuredBase;

    private static readonly Type MarkedType = typeof(IMarkedCloudEvents);

    private static readonly Type ObjectType = typeof(object);

    private interface IMarkedCloudEvents : IMessageSerializer;

    private sealed class OtherSerializer : StructuredBase, IMarkedCloudEvents;

    private sealed class UndeclaredSerializer : StructuredBase;
}
