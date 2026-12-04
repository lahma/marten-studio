using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Clusters;

using DataStudio.Kafka.Wolverine.Tests.Support;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;

namespace DataStudio.Kafka.Wolverine.Tests.Discovery;

/// <summary>
/// D43: tenants are read only once the host has started. A broker-per-tenant registration has no configuration until Wolverine's runtime has
/// connected it, and that is part of starting, so a registry first read before then lists the transports' own clusters and says the tenants come
/// later; the first read after it adds them, once, and changes nothing already listed.
/// </summary>
public class WolverineStartupTests
{
    private static (WolverineOptions Options, KafkaTransport Parent) Application()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport parent = WolverineRig.Default(options, "parent:9092");
        WolverineRig.Listen(parent, "a.v1");
        options.UseKafka("parent:9092").AddTenant("acme", "tenant-a:9092");
        return (options, parent);
    }

    [Fact]
    public void UseWolverineKafka_alone_chooses_no_driver_and_the_options_say_which_call_is_missing()
    {
        KafkaEngineOptions options = new();

        options.UseWolverineKafka();

        options.Driver.Should().BeNull("the adapter chooses no driver (D43): a Wolverine host calls UseConfluent() as well");
        options.ClusterSources.Should().ContainSingle();
        KafkaEngineOptionsValidation.Validate(options).Should().Contain(KafkaEngineText.NoDriver);
    }

    [Fact]
    public void Built_before_the_host_started_it_lists_no_tenant_and_says_they_come_later()
    {
        (WolverineOptions options, KafkaTransport parent) = Application();
        WolverineRig.ConnectTenants(options, parent);
        using FakeLifetime lifetime = new();

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, lifetime: lifetime);

        contribution.Clusters.Select(static x => (x.Key, x.TenantId)).Should().Equal([("wolverine", (string?) null)]);
        contribution.Incomplete.Should().BeTrue();
        contribution.IncompleteNote.Should().Be("Tenant clusters are listed once the application has started.");
        contribution.CompleteWhen.Should().Be(lifetime.ApplicationStarted);
        contribution.Notes.Should().BeEmpty("the probe was not asked: nothing about the tenants is said until they are read");
    }

    [Fact]
    public void After_the_host_started_the_tenants_appear_the_hosts_clusters_stay_and_the_source_is_asked_twice()
    {
        (WolverineOptions options, KafkaTransport parent) = Application();
        using FakeLifetime lifetime = new();
        int asked = 0;

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            static host => host.AddRegistration("host", new KafkaNeutralConnection(new KafkaNeutralEndpoint("host:9092")), null),
            lifetime: lifetime,
            asked: () => asked++);

        registry.Clusters.Select(static x => x.Key).Should().Equal("host", "wolverine");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Be("Tenant clusters are listed once the application has started.");
        KafkaClusterDefinition hostCluster = registry.Get("host");
        KafkaClusterDefinition wolverine = registry.Get("wolverine");

        // What Wolverine's runtime does while the application starts.
        WolverineRig.ConnectTenants(options, parent);
        lifetime.Start();

        registry.Clusters.Select(static x => x.Key).Should().Equal("host", "wolverine", "wolverine/acme");
        registry.Get("host").Should().BeSameAs(hostCluster);
        registry.Get("wolverine").Should().BeSameAs(wolverine);
        registry.Get("wolverine/acme").TenantId.Should().Be("acme");
        registry.Notes.Should().BeEmpty();

        _ = registry.Clusters;
        asked.Should().Be(2);
    }

    [Fact]
    public void A_tenant_Wolverine_had_not_connected_by_then_is_noted_and_not_listed()
    {
        (WolverineOptions options, _) = Application();
        using FakeLifetime lifetime = new();

        KafkaClusterRegistry registry = WolverineRig.Registry(options, lifetime: lifetime);
        lifetime.Start();

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("Tenant acme's cluster is not listed");
    }

    [Fact]
    public void Built_after_the_host_started_it_lists_the_tenants_at_once_and_is_asked_once()
    {
        (WolverineOptions options, KafkaTransport parent) = Application();
        WolverineRig.ConnectTenants(options, parent);
        using FakeLifetime lifetime = new();
        lifetime.Start();
        int asked = 0;

        KafkaClusterRegistry registry = WolverineRig.Registry(options, lifetime: lifetime, asked: () => asked++);

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine/acme");
        _ = registry.Clusters;
        asked.Should().Be(1);
    }

    [Fact]
    public void With_no_host_lifetime_registered_it_behaves_as_if_the_host_had_started()
    {
        (WolverineOptions options, KafkaTransport parent) = Application();
        WolverineRig.ConnectTenants(options, parent);
        int asked = 0;

        KafkaClusterRegistry registry = WolverineRig.Registry(options, asked: () => asked++);

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine/acme");
        registry.Notes.Should().BeEmpty();
        asked.Should().Be(1);
        WolverineRig.Contribute(options).Incomplete.Should().BeFalse();
    }

    [Fact]
    public void IncludeTenants_false_is_complete_before_start_when_every_transports_servers_are_set()
    {
        (WolverineOptions options, _) = Application();
        using FakeLifetime lifetime = new();

        WolverineRig.Contribute(options, static o => o.IncludeTenants = false, lifetime).Incomplete.Should().BeFalse();
    }

    /// <summary>A default transport whose servers Wolverine sets when it starts (<c>UseKafkaUsingNamedConnection</c>): it has none before.</summary>
    private static KafkaTransport ServersComeAtStart(WolverineOptions options)
    {
        KafkaTransport transport = WolverineRig.Default(options);
        transport.ConsumerConfig.BootstrapServers = null;
        transport.AdminClientConfig.BootstrapServers = null;
        return transport;
    }

    /// <summary>What Wolverine's runtime does at start: applies the named connection to the transport's options.</summary>
    private static void ApplyNamedConnection(KafkaTransport transport)
    {
        transport.ConsumerConfig.BootstrapServers = "named:9092";
        transport.AdminClientConfig.BootstrapServers = "named:9092";
    }

    [Fact]
    public void A_transport_with_no_servers_yet_is_incomplete_before_start_whatever_IncludeTenants_says_and_is_not_noted()
    {
        WolverineOptions options = WolverineRig.Options();
        ServersComeAtStart(options);
        using FakeLifetime lifetime = new();

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static o => o.IncludeTenants = false, lifetime);

        contribution.Clusters.Should().BeEmpty();
        contribution.Incomplete.Should().BeTrue();
        contribution.IncompleteNote.Should().Be("Wolverine's clusters are listed once the application has started.");
        contribution.CompleteWhen.Should().Be(lifetime.ApplicationStarted);
        contribution.Notes.Should().BeEmpty("its servers may still come at start");
    }

    [Fact]
    public void With_tenants_pending_too_a_transport_with_no_servers_yet_says_the_clusters_sentence()
    {
        WolverineOptions options = WolverineRig.Options();
        ServersComeAtStart(options);
        using FakeLifetime lifetime = new();

        WolverineRig.Contribute(options, lifetime: lifetime).IncompleteNote.Should().Be("Wolverine's clusters are listed once the application has started.");
    }

    [Fact]
    public void A_broker_left_out_with_no_servers_does_not_make_the_source_incomplete()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport named = WolverineRig.Named(options, "Left Out");
        named.ConsumerConfig.BootstrapServers = null;
        named.AdminClientConfig.BootstrapServers = null;
        using FakeLifetime lifetime = new();

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static o => { o.IncludeTenants = false; o.ExcludeBroker("Left Out"); }, lifetime);

        contribution.Incomplete.Should().BeFalse();
        contribution.Notes.Select(static x => x.Text).Should().NotContain(static x => x.Contains("bootstrap servers"));
    }

    [Fact]
    public void A_registry_built_before_start_lists_a_transport_whose_servers_arrive_at_start_whatever_IncludeTenants_says()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = ServersComeAtStart(options);
        using FakeLifetime lifetime = new();
        int asked = 0;

        KafkaClusterRegistry registry = WolverineRig.Registry(options, configure: static o => o.IncludeTenants = false, lifetime: lifetime, asked: () => asked++);

        registry.Clusters.Should().BeEmpty();

        // What Wolverine's runtime does while the application starts: the named connection reaches the transport's options.
        ApplyNamedConnection(transport);
        lifetime.Start();

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine");
        asked.Should().Be(2);
        registry.Notes.Should().BeEmpty();

        _ = registry.Clusters;
        asked.Should().Be(2, "a source is never asked a third time");
    }

    [Fact]
    public void After_start_a_transport_that_still_has_no_servers_is_noted_and_the_source_is_complete()
    {
        WolverineOptions options = WolverineRig.Options();
        ServersComeAtStart(options);
        using FakeLifetime lifetime = new();
        lifetime.Start();

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static o => o.IncludeTenants = false, lifetime);

        contribution.Incomplete.Should().BeFalse();
        contribution.Clusters.Should().BeEmpty();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("has no bootstrap servers");
    }

    [Fact]
    public void After_start_a_transport_that_still_has_no_servers_is_noted_once_and_the_pending_sentence_goes()
    {
        WolverineOptions options = WolverineRig.Options();
        ServersComeAtStart(options);
        using FakeLifetime lifetime = new();

        KafkaClusterRegistry registry = WolverineRig.Registry(options, configure: static o => o.IncludeTenants = false, lifetime: lifetime);

        registry.Notes.Should().ContainSingle().Which.Text.Should().Be("Wolverine's clusters are listed once the application has started.", "the registry says what it waits for");

        // Wolverine's runtime started, and no named connection reached the transport.
        lifetime.Start();

        registry.Clusters.Should().BeEmpty();
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("has no bootstrap servers");
    }

    [Fact]
    public void A_refusal_the_first_read_noted_is_not_noted_again_by_the_second_and_a_tenant_of_it_is_noted_once()
    {
        (WolverineOptions options, KafkaTransport parent) = Application();
        WolverineRig.ConnectTenants(options, parent);
        using FakeLifetime lifetime = new();

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            static host => host.AddRegistration("wolverine", new KafkaNeutralConnection(new KafkaNeutralEndpoint("host:9092")), null),
            lifetime: lifetime);

        lifetime.Start();

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine");
        registry.Get("wolverine").Source.Should().BeNull("the host's own cluster keeps the key");
        registry.Notes.Select(static x => x.Text).Should().Equal(
            "A cluster keyed 'wolverine' is already registered, so the one found was not listed.",
            "Tenant clusters of 'wolverine' were not listed because that cluster was not.");
    }

    [Fact]
    public void Two_named_brokers_with_one_slug_list_the_first_whether_the_registry_is_built_before_start_or_after_and_note_the_second_once()
    {
        static (WolverineOptions Options, KafkaTransport First) Brokers()
        {
            WolverineOptions options = WolverineRig.Options();
            KafkaTransport first = WolverineRig.Named(options, "Payments EU", "first:9092");
            WolverineRig.Named(options, "payments-eu", "second:9092");
            first.ConsumerConfig.BootstrapServers = null;
            first.AdminClientConfig.BootstrapServers = null;
            return (options, first);
        }

        static void ApplyFirst(KafkaTransport first)
        {
            first.ConsumerConfig.BootstrapServers = "first:9092";
            first.AdminClientConfig.BootstrapServers = "first:9092";
        }

        // Built before start: the first broker has no servers yet, and the second must not take its key in the meantime.
        (WolverineOptions beforeOptions, KafkaTransport beforeFirst) = Brokers();
        using FakeLifetime beforeLifetime = new();
        KafkaClusterRegistry before = WolverineRig.Registry(beforeOptions, configure: static o => o.IncludeTenants = false, lifetime: beforeLifetime);
        before.Clusters.Should().BeEmpty();
        ApplyFirst(beforeFirst);
        beforeLifetime.Start();

        // Built after start.
        (WolverineOptions afterOptions, KafkaTransport afterFirst) = Brokers();
        ApplyFirst(afterFirst);
        using FakeLifetime afterLifetime = new();
        afterLifetime.Start();
        KafkaClusterRegistry after = WolverineRig.Registry(afterOptions, configure: static o => o.IncludeTenants = false, lifetime: afterLifetime);

        foreach (KafkaClusterRegistry registry in new[] { before, after })
        {
            registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine-payments-eu");
            ((KafkaNeutralConnection)registry.Get("wolverine-payments-eu").Connection).Consumer.BootstrapServers.Should().Be("first:9092");
            registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("payments-eu").And.Contain("another transport");
        }
    }

    [Fact]
    public void A_broker_whose_name_makes_no_key_is_noted_before_start_and_does_not_make_the_source_incomplete()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport named = WolverineRig.Named(options, "!!!");
        named.ConsumerConfig.BootstrapServers = null;
        named.AdminClientConfig.BootstrapServers = null;
        using FakeLifetime lifetime = new();

        KafkaClusterContribution contribution = WolverineRig.Contribute(options, static o => o.IncludeTenants = false, lifetime);

        contribution.Incomplete.Should().BeFalse();
        contribution.Notes.Should().ContainSingle().Which.Text.Should().Contain("makes no cluster key");
    }

    [Fact]
    public void Two_named_brokers_whose_names_make_one_slug_list_only_the_first_and_its_tenants()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport first = WolverineRig.Named(options, "Payments EU", "first:9092");
        KafkaTransport second = WolverineRig.Named(options, "payments-eu", "second:9092");
        options.AddNamedKafkaBroker(new BrokerName("Payments EU"), "first:9092").AddTenant("acme", "first-acme:9092");
        options.AddNamedKafkaBroker(new BrokerName("payments-eu"), "second:9092").AddTenant("globex", "second-globex:9092");
        WolverineRig.ConnectTenants(options, first);
        WolverineRig.ConnectTenants(options, second);

        KafkaClusterRegistry registry = WolverineRig.Registry(options);

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine-payments-eu", "wolverine-payments-eu/acme");
        ((KafkaNeutralConnection)registry.Get("wolverine-payments-eu").Connection).Consumer.BootstrapServers.Should().Be("first:9092");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("wolverine-payments-eu").And.Contain("another transport");
    }

    [Fact]
    public void A_Cluster_callback_that_is_cancelled_leaves_the_hosts_clusters_listed_with_a_note()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options);

        KafkaClusterRegistry registry = WolverineRig.Registry(
            options,
            static host => host.AddRegistration("host", new KafkaNeutralConnection(new KafkaNeutralEndpoint("host:9092")), null),
            static o => o.Cluster(static (_, _) => throw new TaskCanceledException("cancelled")));

        registry.Clusters.Select(static x => x.Key).Should().Equal("host", "wolverine");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("TaskCanceledException");
    }
}
