using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>Topics, the home (D-UI decision 7), rendered against the real engine over the fake broker.</summary>
public class KafkaHomeTests
{
    private static async Task<IRenderedComponent<KafkaHome>> OpenAsync(KafkaCatalogRig rig, string address = "kafka?cluster=test")
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate(address, intercepted: false);
        return rig.Studio.Context.Render<KafkaHome>();
    }

    private static string[] Names(IRenderedComponent<KafkaHome> page, string group) =>
        [.. page.FindAll(group + " tr.ms-table-row td:first-child").Select(static x => (x.QuerySelector("a")?.TextContent ?? x.FirstChild?.TextContent ?? string.Empty).Trim())];

    [Fact]
    public async Task Declared_topics_come_first_then_the_others()
    {
        await using KafkaCatalogRig rig = new(engine: o => o.Topic("orders.v1", t => t.Description("Orders as CloudEvents.").Key(KafkaKeyFormat.JsonString)));
        rig.Topic("zeta", 1, 1);
        rig.Topic("alpha", 2, 1, 1);
        rig.Topic("orders.v1", 1, 3);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll(".ms-k-topic-group-declared tr.ms-table-row").Should().HaveCount(1));
        Names(page, ".ms-k-topic-group-declared").Should().Equal("orders.v1");
        Names(page, ".ms-k-topic-group-other").Should().Equal("alpha", "zeta");

        IElement declared = page.Find(".ms-k-topic-group-declared tr.ms-table-row");
        declared.TextContent.Should().Contain("Orders as CloudEvents.").And.Contain("JsonString");
        page.Find(".ms-k-topic-group-other tr.ms-table-row").TextContent.Should().Contain("UTF-8 text (assumed)");
        page.Find("th[scope=rowgroup]").TextContent.Trim().Should().Be("Declared");
    }

    [Fact]
    public async Task A_declared_topic_metadata_does_not_list_says_not_listed()
    {
        await using KafkaCatalogRig rig = new(engine: o => o.Topic("ghost.v1", t => t.Description("Never created.")));
        rig.Topic("alpha", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll(".ms-k-topic-group-declared tr.ms-table-row").Should().HaveCount(1));
        IElement ghost = page.Find(".ms-k-topic-group-declared tr.ms-table-row");
        ghost.QuerySelector("a").Should().BeNull("a topic the cluster does not list has nowhere to link to");
        ghost.QuerySelector(".ms-k-not-listed")!.TextContent.Should().Be(
            "Not listed: it does not exist, or this application's credentials cannot describe it");
    }

    [Fact]
    public async Task A_refused_topic_is_absent()
    {
        await using KafkaCatalogRig rig = new(
            engine: o => o.Topic("secret.declared", t => t.Description("Declared, but refused.")),
            studio: o => o.ClusterAuthorizationPolicy = "kafka-topics");
        rig.Studio.Authorization.AllowKafka(static resource => resource.Topic is null || !resource.Topic.StartsWith("secret", StringComparison.Ordinal));
        rig.Topic("secret.declared", 1, 1);
        rig.Topic("secret.other", 1, 1);
        rig.Topic("public", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.Markup.Should().Contain("public"));
        page.Markup.Should().NotContain("secret", "a topic the policy refuses is absent whether it is declared or not (D35)");
    }

    [Fact]
    public async Task Spans_are_read_for_the_current_page_only()
    {
        await using KafkaCatalogRig rig = new();

        for (int i = 0; i < 150; i++)
        {
            rig.Topic("t" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture), 1, 1);
        }

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll(".ms-k-topic-group-other tr.ms-table-row").Should().HaveCount(100));
        page.WaitForAssertion(() => page.Find(".ms-k-span").TextContent.Should().Contain("~1"));
        rig.ListOffsetCalls.Should().Be(2, "one page of 100 topics costs an earliest and a latest read, however many topics the cluster holds");
        page.Markup.Should().NotContain("t100");

        rig.Studio.Navigation.Simulate("kafka?cluster=test&page=2", intercepted: false);

        page.WaitForAssertion(() => Names(page, ".ms-k-topic-group-other").Should().HaveCount(50).And.Contain("t149"));
        page.WaitForAssertion(() => page.Find(".ms-k-topic-group-other .ms-k-span").TextContent.Should().Contain("~1"));
        rig.ListOffsetCalls.Should().Be(4, "the second page is one more pair of reads");
    }

    [Fact]
    public async Task Navigating_to_another_kafka_page_does_not_reload_the_home()
    {
        await using KafkaCatalogRig rig = new(studio: o => o.ClusterAuthorizationPolicy = "kafka-topics");
        rig.Topic("orders", 1, 1);
        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-span").TextContent.Should().Contain("~1"));
        int calls = rig.Studio.Authorization.KafkaCalls.Count();

        // The router is already taking the visitor to another page: the old page's handler must not read for an address that is not its own.
        rig.Studio.Navigation.Simulate("kafka/settings?cluster=test&page=2&filter=x", intercepted: false);
        await page.InvokeAsync(static () => { });

        rig.Studio.Authorization.KafkaCalls.Count().Should().Be(calls, "a reload asks the policy again; this page has nothing to reload for another page's address");
    }

    [Fact]
    public async Task Spans_render_with_a_tilde()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 2, 5, 4);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.Find(".ms-k-span").TextContent.Trim().Should().Be("~9"));
        page.Find("th[title^='An offset span']").TextContent.Should().Be("Offset span");
    }

    [Fact]
    public async Task Internal_topics_are_in_a_closed_details()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("__consumer_offsets", 1, 1);
        rig.Topic("orders", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("details.ms-k-internal").Should().HaveCount(1));
        IElement details = page.Find("details.ms-k-internal");
        details.HasAttribute("open").Should().BeFalse();
        details.TextContent.Should().Contain("__consumer_offsets");
        page.Find(".ms-k-topic-group-other").TextContent.Should().NotContain("__consumer_offsets");
        details.QuerySelector("[role=region]")!.GetAttribute("aria-label").Should().Be("Internal topics");
    }

    [Fact]
    public async Task The_filter_and_page_survive_a_reload_of_the_address()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 1, 1);
        rig.Topic("order-lines", 1, 1);
        rig.Topic("payments", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig, "kafka?cluster=test&filter=ORDER");

        page.WaitForAssertion(() => Names(page, ".ms-k-topic-group-other").Should().Equal("order-lines", "orders"));
        page.Find("input.ms-search-filter").GetAttribute("value").Should().Be("ORDER", "the box shows the text the address carried");

        // Typing a new filter writes it back with replace, keeping the cluster.
        await page.Find("input.ms-search-filter").InputAsync("pay");

        page.WaitForAssertion(() => Names(page, ".ms-k-topic-group-other").Should().Equal("payments"));
        page.WaitForAssertion(() => rig.Studio.Navigation.Requests.Should().NotBeEmpty());
        (string uri, Microsoft.AspNetCore.Components.NavigationOptions options) = rig.Studio.Navigation.Requests.Last();
        uri.Should().EndWith("kafka?cluster=test&filter=pay");
        options.ReplaceHistoryEntry.Should().BeTrue();
    }

    [Fact]
    public async Task A_withheld_list_shows_the_ACL_sentence()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 1, 1);
        rig.Cluster.FailNext(WireCall.Metadata, new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Cluster, "kafka-cluster"));

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.Find(".ms-error-alert").TextContent.Should().Contain("Not available: needs `DESCRIBE` on the cluster"));
        page.FindAll("table.ms-k-topics-table").Should().BeEmpty("the table is replaced, not left empty");
    }

    /// <summary>UX3-LISTS-B (D55): the shared header, the cluster's numbers as one fact line, and the table as the one main content under the filter row.</summary>
    [Fact]
    public async Task The_home_has_the_shared_header_a_fact_line_of_the_cluster_and_the_topics_table_as_its_one_main_content()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().ContainSingle());
        page.Find(".ms-page-head h1.ms-page-title").TextContent.Trim().Should().Be("Kafka topics");
        page.FindAll(".ms-about-toggle").Should().BeEmpty("the page says nothing standing that an About would hold");

        IElement facts = page.Find(".ms-k-cluster-strip ul.ms-fact-line");
        facts.GetAttribute("aria-label").Should().Be(KafkaText.ClusterFactsLabel);
        string[] texts = [.. facts.QuerySelectorAll("li.ms-fact").Select(static x => System.Text.RegularExpressions.Regex.Replace(x.TextContent.Trim(), @"\s+", " "))];
        texts.Should().HaveCountGreaterThanOrEqualTo(3);
        texts[0].Should().StartWith("Cluster id ");
        string id = texts[0]["Cluster id ".Length..];
        facts.QuerySelector("li.ms-fact")!.GetAttribute("title").Should().Be(id, "a long id is cut by the line's edge on a phone, so the whole fact carries it whole in its title");
        texts[1].Should().StartWith("controller ");
        texts[^1].Should().MatchRegex(@"^\d+ brokers?$");
        page.Find(".ms-k-cluster-strip").QuerySelector(".ms-k-cluster-facts").Should().BeNull();

        IElement main = page.Find("[data-ms-main]");
        main.QuerySelector("div.ms-table-scroll[role=region] table.ms-k-topics-table").Should().NotBeNull("the main content is the table's own labelled scroll region (D25)");
        page.Markup.IndexOf("ms-k-toolbar", StringComparison.Ordinal).Should().BeInRange(0, page.Markup.IndexOf("data-ms-main", StringComparison.Ordinal), "the filter row stands above the table");
    }

    /// <summary>The notices that stay (D55): a cluster the admin client could not describe, and an empty list, each a visible line beside the table.</summary>
    [Fact]
    public async Task A_cluster_that_could_not_be_described_and_an_empty_list_stay_visible_lines()
    {
        await using KafkaCatalogRig rig = new();
        rig.Cluster.FailNext(WireCall.DescribeCluster, new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Cluster, "kafka-cluster"));

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);

        page.WaitForAssertion(() => page.Find(".ms-k-cluster-strip .ms-k-note").TextContent.Should().NotBeNullOrWhiteSpace());
        page.Find(".ms-k-cluster-strip .ms-k-note").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a cluster that could not be read is said, not folded");
        page.FindAll(".ms-k-cluster-strip .ms-fact-line").Should().BeEmpty("no fact is drawn for what could not be read");

        IElement empty = page.Find("[data-ms-main] td.ms-muted");
        empty.TextContent.Should().Contain("No topics are visible to this application's credentials.");
        empty.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("an empty state is drawn, not folded");
    }

    /// <summary>The refresh error is the outcome of the page's own poll: one line, drawn above the table, never folded.</summary>
    [Fact]
    public async Task A_failed_refresh_says_so_in_one_visible_line()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 1, 1);

        IRenderedComponent<KafkaHome> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().ContainSingle());

        IRenderedComponent<KafkaTopicsBody> body = page.FindComponent<KafkaTopicsBody>();
        await page.InvokeAsync(async () =>
        {
            System.Reflection.MethodInfo failed = typeof(KafkaTopicsBody).GetMethod("OnLiveFailedAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            await (Task) failed.Invoke(body.Instance, [new InvalidOperationException("the poll failed")])!;
        });

        IElement line = page.Find(".ms-k-refresh-error");
        line.TextContent.Should().Be(KafkaText.CouldNotRefresh);
        line.GetAttribute("role").Should().Be("status");
        line.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the outcome of the page's own refresh is drawn, not folded");
    }

    [Fact]
    public async Task No_broker_call_before_Ready()
    {
        await using KafkaCatalogRig rig = new();
        rig.Topic("orders", 1, 1);
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka?cluster=test", intercepted: false);
        await rig.Studio.State.EnsureInitializedAsync(Xunit.TestContext.Current.CancellationToken);
        TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        IRenderedComponent<KafkaTopicsBody> body = rig.Studio.Context.Render<KafkaTopicsBody>(
            parameters => parameters.AddCascadingValue(KafkaPageFrame.ReadyName, ready.Task));

        rig.BrokerCalls.Should().Be(0, "a body created while the page is prerendered reads nothing: it waits for the frame's Ready");
        body.FindAll("table").Should().BeEmpty();

        ready.SetResult();

        body.WaitForAssertion(() => body.Markup.Should().Contain("orders"));
        rig.BrokerCalls.Should().BeGreaterThan(0);
    }
}
