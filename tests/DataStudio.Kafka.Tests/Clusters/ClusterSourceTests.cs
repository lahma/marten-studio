using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Redaction;
using DataStudio.Kafka.Services;

using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Tests.Clusters;

/// <summary>
/// D43, decisions 5.2 and 6: a source's clusters join the registry when it is built, as entries (<c>{base}/{tenant}</c>) the policies see as a
/// cluster and a tenant; a host's declaration of a topic stays the descriptor and a source only fills what the host left open; and one bad
/// discovery never takes down the host's own clusters.
/// </summary>
public class ClusterSourceTests
{
    private static KafkaNeutralConnection Connection(string? servers = "broker:9092") => new(new KafkaNeutralEndpoint(servers));

    private static KafkaContributedCluster Cluster(
        string key = "wolverine",
        string? tenant = null,
        Action<KafkaClusterBuilder>? configure = null,
        params KafkaDiscoveredTopic[] topics)
    {
        KafkaClusterBuilder builder = new();
        builder.DisplayName("Wolverine");
        configure?.Invoke(builder);
        return new KafkaContributedCluster(key, tenant, Connection(), builder, topics);
    }

    private static KafkaDiscoveredTopic Topic(
        string name,
        bool cloudEvents = false,
        KafkaPartitioner? partitioner = null,
        string? description = "Wolverine listener",
        KafkaTopicRole role = KafkaTopicRole.Listener) =>
        new(name, role, ["Orders.PlaceOrder"], "SystemTextJsonSerializer", "orders-app", cloudEvents, partitioner, "Wolverine", description);

    private static KafkaClusterRegistry Registry(
        KafkaEngineOptions options,
        KafkaClusterContribution contribution,
        IServiceProvider? services = null)
    {
        options.AddSourceForTest(_ => new FakeSource(contribution));
        return new KafkaClusterRegistry(options, services ?? new ServiceCollection().BuildServiceProvider());
    }

    private static KafkaClusterContribution Contribution(params KafkaContributedCluster[] clusters) => new(clusters, []);

    [Fact]
    public void A_source_alone_is_enough_and_a_tenant_is_an_entry_keyed_with_a_slash()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(Cluster("wolverine"), Cluster("wolverine", "acme"), Cluster("wolverine", "globex")));

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine/acme", "wolverine/globex");

        KafkaClusterDefinition acme = registry.Get("wolverine/acme");
        (acme.BaseKey, acme.TenantId, acme.Source).Should().Be(("wolverine", "acme", "Fake"));

        KafkaClusterDefinition plain = registry.Get("wolverine");
        (plain.BaseKey, plain.TenantId).Should().Be(("wolverine", null));
    }

    [Fact]
    public void The_host_clusters_come_first_and_a_source_never_replaces_one()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("wolverine", new ClientConfig { BootstrapServers = "host:9092" });
        options.AddCluster("other", new ClientConfig { BootstrapServers = "host:9092" });

        KafkaClusterRegistry registry = Registry(options, Contribution(Cluster("wolverine"), Cluster("wolverine", "acme")));

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "other");
        registry.Get("wolverine").Source.Should().BeNull("the host's cluster of that key stays the host's");
        registry.Notes.Select(static x => x.Text).Should().Equal(
            "A cluster keyed 'wolverine' is already registered, so the one found was not listed.",
            "Tenant clusters of 'wolverine' were not listed because that cluster was not.");
    }

    [Fact]
    public void A_cluster_that_breaks_a_rule_is_skipped_and_noted_and_the_rest_are_listed()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(
                Cluster("Not A Key"),
                Cluster("good"),
                Cluster("tenanted", new string('x', 129)),
                new KafkaContributedCluster("nobootstrap", null, Connection(null), new KafkaClusterBuilder(), [])));

        registry.Clusters.Select(static x => x.Key).Should().Equal("good");
        registry.Notes.Should().HaveCount(3).And.OnlyContain(static x => x.Source == "Fake");
    }

    [Fact]
    public void A_tenant_is_never_listed_without_the_cluster_it_belongs_to()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(
                new KafkaContributedCluster("broken", null, Connection(null), new KafkaClusterBuilder(), []),
                Cluster("broken", "acme"),
                Cluster("good"),
                Cluster("good", "acme"),
                Cluster("orphan", "acme")));

        registry.Clusters.Select(static x => x.Key).Should().Equal("good", "good/acme");
        registry.Notes.Select(static x => x.Text).Should().Contain(
        [
            "Tenant clusters of 'broken' were not listed because that cluster was not.",
            "Tenant clusters of 'orphan' were not listed because that cluster was not.",
        ]);
    }

    [Fact]
    public void A_source_that_is_cancelled_costs_a_note_and_the_hosts_clusters_stay()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("host", new ClientConfig { BootstrapServers = "host:9092" });
        options.AddSourceForTest(static _ => new ThrowingSource(new TaskCanceledException("cancelled")));

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        registry.Clusters.Select(static x => x.Key).Should().Equal("host");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("TaskCanceledException");
    }

    [Fact]
    public void An_incomplete_source_is_asked_again_after_its_token_fires_and_what_it_adds_is_listed()
    {
        using CancellationTokenSource started = new();
        int calls = 0;
        KafkaEngineOptions options = new();
        options.AddCluster("host", new ClientConfig { BootstrapServers = "host:9092" });
        options.AddSourceForTest(_ => new TwoPhaseSource(() => ++calls, started.Token));

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        calls.Should().Be(1);
        registry.Clusters.Select(static x => x.Key).Should().Equal("host", "wolverine");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Be("Tenant clusters are listed once the application has started.");
        KafkaClusterDefinition before = registry.Get("wolverine");
        IReadOnlyList<KafkaClusterDefinition> listedBefore = registry.Clusters;

        _ = registry.Clusters;
        calls.Should().Be(1, "the token has not fired, so the source is not asked");

        started.Cancel();

        registry.Clusters.Select(static x => x.Key).Should().Equal("host", "wolverine", "wolverine/acme");
        registry.Get("wolverine").Should().BeSameAs(before, "an entry already listed is never replaced");
        registry.Notes.Should().BeEmpty("the sentence goes when the tenants arrive, and the second answer's other clusters add nothing");
        listedBefore.Should().HaveCount(2, "a snapshot already taken is not changed under its reader");
        calls.Should().Be(2);

        _ = registry.Clusters;
        _ = registry.Get("wolverine/acme");
        calls.Should().Be(2, "a source is never asked a third time");
    }

    [Fact]
    public void The_second_answer_adds_a_cluster_the_first_did_not_list_and_neither_doubles_nor_notes_one_the_first_listed()
    {
        using CancellationTokenSource started = new();
        KafkaEngineOptions options = new();
        options.AddSourceForTest(static _ => new FakeSource(Contribution(Cluster("other"))));
        options.AddSourceForTest(_ => new LaterSource(started.Token));

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        registry.Clusters.Select(static x => x.Key).Should().Equal("other", "listed-first");
        KafkaClusterDefinition listedFirst = registry.Get("listed-first");

        started.Cancel();

        registry.Clusters.Select(static x => x.Key).Should().Equal("other", "listed-first", "added-later");
        registry.Get("listed-first").Should().BeSameAs(listedFirst, "a cluster the first read listed is never replaced");
        registry.Get("added-later").Source.Should().Be("Later");
        registry.Notes.Select(static x => x.Text).Should().Equal(
            ["A cluster keyed 'other' is already registered, so the one found was not listed."],
            "the repeat of 'listed-first' is not said, and the key another source owns is refused as on a first read");
    }

    [Fact]
    public void A_source_built_after_its_token_fired_is_asked_once()
    {
        int calls = 0;
        KafkaEngineOptions options = new();
        options.AddSourceForTest(_ => new CompleteSource(() => ++calls));

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine", "wolverine/acme");
        _ = registry.Clusters;
        calls.Should().Be(1);
    }

    [Fact]
    public void A_second_answer_that_throws_costs_a_note_and_nothing_listed_changes()
    {
        using CancellationTokenSource started = new();
        KafkaEngineOptions options = new();
        options.AddSourceForTest(_ => new TwoPhaseSource(static () => 0, started.Token, throwOnSecond: true));
        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        started.Cancel();

        registry.Clusters.Select(static x => x.Key).Should().Equal("wolverine");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("asked again");
    }

    [Fact]
    public void A_source_that_throws_costs_a_note_and_nothing_else()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("host", new ClientConfig { BootstrapServers = "host:9092" });
        options.AddSourceForTest(static _ => new ThrowingSource());

        KafkaClusterRegistry registry = new(options, new ServiceCollection().BuildServiceProvider());

        registry.Clusters.Select(static x => x.Key).Should().Equal("host");
        registry.Notes.Should().ContainSingle().Which.Text.Should().Contain("InvalidOperationException");
    }

    [Fact]
    public void The_one_argument_constructor_refuses_options_that_name_a_source()
    {
        KafkaEngineOptions options = new();
        options.AddSourceForTest(static _ => new FakeSource(Contribution()));

        Action build = () => _ = new KafkaClusterRegistry(options);

        build.Should().Throw<InvalidOperationException>().WithMessage("*cluster source*");
    }

    [Fact]
    public void Options_with_neither_a_cluster_nor_a_source_are_still_refused()
    {
        Action build = () => _ = new KafkaClusterRegistry(new KafkaEngineOptions());

        build.Should().Throw<InvalidOperationException>().WithMessage("*At least one Kafka cluster*");
    }

    [Fact]
    public void A_discovered_topic_is_declared_with_a_utf8_key_and_the_facts_the_source_found()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(Cluster(topics: [Topic("checkout.v1", cloudEvents: true, partitioner: KafkaPartitioner.Murmur2)])));

        KafkaTopicDescriptor descriptor = registry.Get("wolverine").Descriptor("checkout.v1");

        descriptor.Declared.Should().BeTrue();
        descriptor.Discovered.Should().NotBeNull();
        descriptor.Description.Should().Be("Wolverine listener");
        descriptor.KeyFormatDeclared.Should().BeTrue();
        descriptor.KeyFormat.Should().Be(KafkaKeyFormat.Utf8String);
        descriptor.Partitioner.Should().BeSameAs(KafkaPartitioner.Murmur2);
        KafkaDecoders.BuiltInKind(descriptor.Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.CloudEvents);
    }

    [Fact]
    public void A_discovered_topic_that_is_not_cloud_events_declares_no_decoder()
    {
        KafkaClusterRegistry registry = Registry(new KafkaEngineOptions(), Contribution(Cluster(topics: [Topic("plain.v1")])));

        KafkaTopicDescriptor descriptor = registry.Get("wolverine").Descriptor("plain.v1");

        descriptor.Settings.DecoderSource.Should().BeNull("detection decides, as for any topic");
        descriptor.Partitioner.Should().BeNull();
    }

    [Fact]
    public void A_host_declaration_stays_the_descriptor_and_the_source_fills_only_what_it_left_open()
    {
        KafkaEngineOptions options = new();
        options.Topic("checkout.v1", t => t
            .Description("The host's words")
            .Key(KafkaKeyFormat.Utf8String)
            .Value(KafkaDecoders.Json)
            .Partitioner(KafkaPartitioner.Fnv1a));

        KafkaClusterRegistry registry = Registry(
            options,
            Contribution(Cluster(topics: [Topic("checkout.v1", cloudEvents: true, partitioner: KafkaPartitioner.Murmur2)])));

        KafkaTopicDescriptor descriptor = registry.Get("wolverine").Descriptor("checkout.v1");

        descriptor.Description.Should().Be("The host's words");
        descriptor.Partitioner.Should().BeSameAs(KafkaPartitioner.Fnv1a);
        KafkaDecoders.BuiltInKind(descriptor.Settings.DecoderInstance).Should().Be(KafkaBuiltInDecoder.Json, "a host decoder wins over CloudEvents");
        descriptor.Discovered.Should().NotBeNull("the facts are attached beside the host's declaration");
    }

    [Fact]
    public void A_cluster_level_declaration_wins_over_a_global_one_and_keeps_its_redaction()
    {
        KafkaEngineOptions options = new();
        options.Topic("checkout.v1", t => t.Description("global"));

        KafkaClusterRegistry registry = Registry(
            options,
            Contribution(Cluster(
                configure: b => b.Topic("checkout.v1", t => t.Description("cluster").Redact(r => r.Header("customer-email"))),
                topics: Topic("checkout.v1"))));

        KafkaTopicDescriptor descriptor = registry.Get("wolverine").Descriptor("checkout.v1");

        descriptor.Description.Should().Be("cluster");
        descriptor.Settings.Rules.Should().NotBeNull("discovery adds no rule and removes none");
        descriptor.Settings.Rules!.Declared.Should().ContainSingle(static x => x.Target == RedactionTarget.Header && x.Field == "customer-email");
    }

    [Fact]
    public void Discovery_adds_no_redaction_rule()
    {
        KafkaClusterRegistry registry = Registry(new KafkaEngineOptions(), Contribution(Cluster(topics: [Topic("checkout.v1")])));

        registry.Get("wolverine").Descriptor("checkout.v1").Settings.Rules.Should().BeNull();
    }

    [Fact]
    public void A_topic_with_an_invalid_name_or_a_repeated_one_is_dropped_and_a_long_description_is_cut()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(Cluster(topics:
            [
                Topic("good.v1", description: new string('d', 600)),
                Topic("bad name"),
                Topic("good.v1"),
            ])));

        KafkaClusterDefinition definition = registry.Get("wolverine");

        definition.Topics.Keys.Should().Equal("good.v1");
        definition.Descriptor("good.v1").Description!.Length.Should().Be(500);
    }

    [Fact]
    public void The_source_receives_the_container_and_runs_once_when_the_registry_is_built()
    {
        int runs = 0;
        IServiceProvider? received = null;
        KafkaEngineOptions options = new();
        options.AddSourceForTest(provider =>
        {
            received = provider;
            return new CountingSource(() => runs++);
        });
        ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        KafkaClusterRegistry registry = new(options, services);
        _ = registry.Clusters;
        _ = registry.Clusters;

        runs.Should().Be(1);
        received.Should().BeSameAs(services);
    }

    [Fact]
    public void The_registration_builds_the_registry_with_the_container_and_runs_the_source_after_the_options_delegate()
    {
        KafkaEngineOptions options = new();
        int runs = 0;
        options.AddSourceForTest(_ => new CountingSource(() => runs++));
        ServiceCollection services = new();
        services.AddLogging();
        KafkaEngineRegistration.Add(services, _ => options, _ => new StubSettings());
        using ServiceProvider provider = services.BuildServiceProvider();

        runs.Should().Be(0, "nothing is read until the registry is first needed");

        KafkaClusterRegistry registry = provider.GetRequiredService<KafkaClusterRegistry>();

        runs.Should().Be(1);
        registry.Clusters.Should().ContainSingle().Which.Key.Should().Be("counted");
        provider.GetRequiredService<KafkaClusterRegistry>().Should().BeSameAs(registry);
        runs.Should().Be(1);
    }

    [Fact]
    public void A_note_is_logged_as_event_9677_with_no_name_in_it_and_at_Debug_the_second_time()
    {
        CapturingLoggerProvider logs = new();
        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(logs.CreateFactory());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<KafkaEngineLoggers>();
        services.AddSingleton(static provider => new KafkaLogOnce(provider.GetRequiredService<TimeProvider>()));
        using ServiceProvider provider = services.BuildServiceProvider();

        KafkaSourceNote note = new("a tenant cluster", "Wolverine had not connected it yet", "Tenant SECRET-TENANT's cluster is not listed yet.");
        _ = Registry(new KafkaEngineOptions(), new KafkaClusterContribution([Cluster()], [note, note]), provider);

        CapturedLogEntry[] entries = [.. logs.Entries.Where(static x => x.EventId.Id == 9677)];

        entries.Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
        entries.Should().OnlyContain(static x => x.Message == "Data Studio did not list a tenant cluster from Fake: Wolverine had not connected it yet");
        logs.Entries.Should().NotContain(static x => x.Message.Contains("SECRET-TENANT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("wolverine", "wolverine")]
    [InlineData("wolverine/acme", "wolverine")]
    [InlineData("wolverine/a/b", "wolverine")]
    [InlineData("a", "a")]
    public void The_base_of_an_entry_key_is_the_part_before_the_first_slash(string entryKey, string expected)
    {
        KafkaClusterKey.BaseOf(entryKey).Should().Be(expected);
        KafkaClusterKey.Compose("wolverine", null).Should().Be("wolverine");
        KafkaClusterKey.Compose("wolverine", "acme").Should().Be("wolverine/acme");
    }

    [Theory]
    [InlineData("acme", true)]
    [InlineData("a/b", true)]
    [InlineData("Acme Corp", true)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("a\nb", false)]
    [InlineData("a\0b", false)]
    [InlineData("a|b", false)]
    [InlineData("|", false)]
    public void A_tenant_id_is_one_to_128_characters_with_no_control_character(string tenant, bool valid)
    {
        KafkaClusterKey.IsValidTenantId(tenant).Should().Be(valid);
        KafkaClusterKey.IsValidTenantId(new string('x', 128)).Should().BeTrue();
        KafkaClusterKey.IsValidTenantId(new string('x', 129)).Should().BeFalse();
        KafkaClusterKey.IsValidTenantId(null).Should().BeFalse();
    }

    [Fact]
    public void A_host_cluster_key_still_cannot_hold_a_slash()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("a/b", new ClientConfig { BootstrapServers = "host:9092" });

        KafkaEngineOptionsValidation.Validate(options).Should().ContainSingle().Which.Should().Contain("the key must be");
    }

    [Fact]
    public void The_entry_source_gives_every_entry_its_tenant_and_the_clusters_own_key()
    {
        KafkaClusterRegistry registry = Registry(
            new KafkaEngineOptions(),
            Contribution(Cluster("wolverine"), Cluster("wolverine", "acme")));

        KafkaClusterEntry[] entries = [.. registry.Clusters.Select(static x => new KafkaClusterEntry(x.Key, x.TenantId, x.DisplayName, x.Environment) { Cluster = x.BaseKey })];

        entries.Select(static x => (x.Key, x.Cluster, x.TenantId, x.Label)).Should().Equal(
            ("wolverine", "wolverine", null, "Wolverine"),
            ("wolverine/acme", "wolverine", "acme", "Wolverine · acme"));
    }

    private sealed class FakeSource(KafkaClusterContribution contribution) : IKafkaClusterSource
    {
        public string Name => "Fake";

        public KafkaClusterContribution Contribute() => contribution;
    }

    private sealed class ThrowingSource(Exception? exception = null) : IKafkaClusterSource
    {
        public string Name => "Throwing";

        public KafkaClusterContribution Contribute() => throw (exception ?? new InvalidOperationException("boom"));
    }

    /// <summary>Answers with a parent first and, until its token fires, no tenant; the second answer holds the parent again and a tenant.</summary>
    private sealed class TwoPhaseSource(Func<int> count, CancellationToken started, bool throwOnSecond = false) : IKafkaClusterSource
    {
        private int asked;

        public string Name => "TwoPhase";

        public KafkaClusterContribution Contribute()
        {
            asked++;
            _ = count();

            if (asked == 1)
            {
                return new KafkaClusterContribution([Cluster()], [], Incomplete: true, IncompleteNote: "Tenant clusters are listed once the application has started.", CompleteWhen: started);
            }

            return throwOnSecond
                ? throw new InvalidOperationException("boom")
                : new KafkaClusterContribution([Cluster(), Cluster("wolverine", "acme")], []);
        }
    }

    /// <summary>Lists one cluster, says it is incomplete, and once its token fires answers with that cluster again, a new one, and a key another source owns.</summary>
    private sealed class LaterSource(CancellationToken started) : IKafkaClusterSource
    {
        private bool asked;

        public string Name => "Later";

        public KafkaClusterContribution Contribute()
        {
            if (!asked)
            {
                asked = true;
                return new KafkaClusterContribution([Cluster("listed-first")], [], Incomplete: true, IncompleteNote: "Some clusters are listed later.", CompleteWhen: started);
            }

            return new KafkaClusterContribution([Cluster("listed-first"), Cluster("added-later"), Cluster("other")], []);
        }
    }

    private sealed class CompleteSource(Func<int> count) : IKafkaClusterSource
    {
        public string Name => "Complete";

        public KafkaClusterContribution Contribute()
        {
            _ = count();
            return new KafkaClusterContribution([Cluster(), Cluster("wolverine", "acme")], []);
        }
    }

    private sealed class CountingSource(Action count) : IKafkaClusterSource
    {
        public string Name => "Counting";

        public KafkaClusterContribution Contribute()
        {
            count();
            return new KafkaClusterContribution([new KafkaContributedCluster("counted", null, Connection("b:9092"), new KafkaClusterBuilder(), [])], []);
        }
    }

    private sealed class StubSettings : IKafkaEngineSettings
    {
        public TimeSpan CatalogTimeToLive => TimeSpan.FromSeconds(5);
    }
}
