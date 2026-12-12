using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// What a cluster source told the Kafka module, shown (decision 5 of D-CORR, UI-E): a topic page's facts from Wolverine, and the Settings page's section with the
/// notes of what could not be listed. A host's own registration draws neither.
/// </summary>
public class KafkaDiscoveredFactsTests
{
    private static KafkaCatalogRig Rig(params KafkaSourceNote[] notes) => Rig(null, notes);

    private static KafkaCatalogRig Rig(Action<KafkaOptions>? studio, params KafkaSourceNote[] notes) =>
        new(
            engine: o => o.AddSourceForTest(_ => new FakeClusterSource(new KafkaClusterContribution(
                [FakeClusterSource.Cluster("wolverine", null, FakeClusterSource.Topic("orders", KafkaTopicRole.ListenerAndSender), FakeClusterSource.Topic("wolverine-dlq", KafkaTopicRole.DeadLetter))],
                notes))),
            studio: studio,
            cluster: "wolverine");

    private static async Task<IRenderedComponent<KafkaTopicPage>> OpenTopicAsync(KafkaCatalogRig rig, string topic, string cluster)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate($"kafka/topic?cluster={cluster}&topic={Uri.EscapeDataString(topic)}", intercepted: false);
        return rig.Studio.Context.Render<KafkaTopicPage>();
    }

    private static async Task<IRenderedComponent<KafkaSettingsPage>> OpenSettingsAsync(KafkaCatalogRig rig, string cluster)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate($"kafka/settings?cluster={cluster}", intercepted: false);
        return rig.Studio.Context.Render<KafkaSettingsPage>();
    }

    [Fact]
    public async Task A_discovered_topic_shows_its_role_message_types_group_serializer_and_source()
    {
        await using KafkaCatalogRig rig = Rig();
        rig.Topic("orders", 1, 3);

        IRenderedComponent<KafkaTopicPage> page = await OpenTopicAsync(rig, "orders", "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovered").Should().ContainSingle());
        page.Find(".ms-k-discovered h2").TextContent.Should().Be("Discovered from Wolverine");

        string[] facts = [.. page.FindAll(".ms-k-discovered-facts dt").Select(static x => x.TextContent)];
        facts.Should().Equal("Role", "Message types", "Consumer group", "Serializer", "Source");

        string text = page.Find(".ms-k-discovered-facts").TextContent;
        text.Should().Contain("Listener and sender").And.Contain("Orders.PlaceOrder").And.Contain("namespace Orders.Events")
            .And.Contain("orders-app").And.Contain("SystemTextJsonSerializer");
        page.Find(".ms-k-topic-description").TextContent.Should().Be("Wolverine listener");
    }

    [Fact]
    public async Task The_dead_letter_topic_reads_as_one()
    {
        await using KafkaCatalogRig rig = Rig();
        rig.Topic("wolverine-dlq", 1, 1);

        IRenderedComponent<KafkaTopicPage> page = await OpenTopicAsync(rig, "wolverine-dlq", "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovered").Should().ContainSingle());
        page.Find(".ms-k-discovered-facts").TextContent.Should().Contain("Dead letters");
    }

    [Fact]
    public async Task The_lead_of_the_discovered_section_is_the_pages_About_and_the_section_follows_the_partitions_table()
    {
        await using KafkaCatalogRig rig = Rig();
        rig.Topic("orders", 1, 3);

        IRenderedComponent<KafkaTopicPage> page = await OpenTopicAsync(rig, "orders", "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovered").Should().ContainSingle());
        page.Find(".ms-page-head-actions button.ms-about-toggle").GetAttribute("aria-expanded").Should().Be("false");
        AngleSharp.Dom.IElement about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("closed until asked for");
        about.TextContent.Trim().Should().Be(KafkaText.DiscoveredLead);
        page.Find(".ms-k-discovered").TextContent.Should().NotContain(KafkaText.DiscoveredLead, "the words moved, they are not drawn twice");
        page.Markup.IndexOf("ms-k-partitions", StringComparison.Ordinal).Should().BeLessThan(page.Markup.IndexOf("ms-k-discovered\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_topic_the_host_declared_and_no_source_found_draws_no_discovered_section()
    {
        await using KafkaCatalogRig rig = new(engine: static o => o.Topic("orders", static t => t.Description("Orders")));
        rig.Topic("orders", 1, 3);

        IRenderedComponent<KafkaTopicPage> page = await OpenTopicAsync(rig, "orders", "test");

        page.WaitForAssertion(() => page.Markup.Should().Contain("Partitions"));
        page.FindAll(".ms-k-discovered").Should().BeEmpty();
    }

    [Fact]
    public async Task The_settings_page_says_who_listed_the_cluster_and_what_could_not_be_listed()
    {
        await using KafkaCatalogRig rig = Rig(
            new KafkaSourceNote("a topic", "it is on another cluster", "The topic 'billing' is on another cluster, so it is not listed here."),
            new KafkaSourceNote("a tenant cluster", "Wolverine had not connected it", "Tenant acme's cluster is not listed: Wolverine had not connected it."));

        IRenderedComponent<KafkaSettingsPage> page = await OpenSettingsAsync(rig, "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovery").Should().ContainSingle());
        page.Find(".ms-k-discovery h2").TextContent.Should().Be("Discovered from Wolverine");
        page.Find(".ms-k-discovery-listed").TextContent.Should().Be("This cluster was listed from the application's Wolverine configuration.");
        page.FindAll(".ms-k-discovery-notes li").Select(static x => x.TextContent).Should().Equal(
            "Not listed: a topic, because it is on another cluster.",
            "Not listed: a tenant cluster, because Wolverine had not connected it.");
    }

    [Fact]
    public async Task A_note_that_names_a_tenant_or_a_topic_renders_without_the_name_for_any_visitor()
    {
        await using KafkaCatalogRig rig = Rig(
            new KafkaSourceNote("a tenant cluster", "Wolverine had not connected it", "Tenant acme's cluster is not listed: Wolverine had not connected it."),
            new KafkaSourceNote("a topic", "its name is one Data Studio cannot address", "The topic 'billing-secret' was not listed: its name is one Data Studio cannot address."));

        IRenderedComponent<KafkaSettingsPage> page = await OpenSettingsAsync(rig, "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovery-notes li").Should().HaveCount(2));
        page.Markup.Should().NotContain("acme").And.NotContain("billing-secret");
    }

    [Fact]
    public async Task The_sentence_that_waits_for_the_application_to_start_reads_in_general_words()
    {
        await using KafkaCatalogRig rig = new(
            engine: o => o.AddSourceForTest(_ => new FakeClusterSource(
                new KafkaClusterContribution([FakeClusterSource.Cluster("wolverine")], [], Incomplete: true, IncompleteNote: "Tenant clusters are listed once the application has started.", CompleteWhen: new CancellationTokenSource().Token))),
            cluster: "wolverine");

        IRenderedComponent<KafkaSettingsPage> page = await OpenSettingsAsync(rig, "wolverine");

        page.WaitForAssertion(() => page.FindAll(".ms-k-discovery-notes li").Select(static x => x.TextContent).Should().Equal("Not listed: some clusters, because the application had not started."));
    }

    [Fact]
    public async Task A_hosts_own_cluster_with_nothing_discovered_draws_no_section()
    {
        await using KafkaCatalogRig rig = new();

        IRenderedComponent<KafkaSettingsPage> page = await OpenSettingsAsync(rig, "test");

        page.WaitForAssertion(() => page.FindAll("[aria-label='Your settings'] tbody tr").Should().NotBeEmpty());
        page.FindAll(".ms-k-discovery").Should().BeEmpty();
    }

    [Fact]
    public async Task The_settings_notes_are_asked_for_under_the_cluster_gate()
    {
        await using KafkaCatalogRig rig = Rig(static o => o.ClusterAuthorizationPolicy = "kafka-topics", new KafkaSourceNote("a topic", "x", "The topic 'billing' was not listed."));
        rig.Studio.Authorization.AllowKafka(static resource => resource.Cluster != "wolverine");
        KafkaCatalogService catalog = rig.Studio.Context.Services.GetRequiredService<KafkaCatalogService>();

        KafkaDiscoveryView? view = await catalog.GetDiscoveryAsync(new KafkaClusterEntry("wolverine", null, "Wolverine", null), Xunit.TestContext.Current.CancellationToken);

        view.Should().BeNull("a visitor the cluster policy refuses is told nothing about what its source listed");
    }
}
