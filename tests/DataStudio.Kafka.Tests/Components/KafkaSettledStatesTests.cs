using Bunit;

using Microsoft.AspNetCore.Components;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// D55 rule 1: every settled state of a Kafka workbench page has exactly one <c>data-ms-main</c>: the content, or the capability notice, the error, the empty state or the note that stands in for it.
/// The loading line has none.
/// </summary>
public class KafkaSettledStatesTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static void OneMain<T>(IRenderedComponent<T> page, string state)
        where T : IComponent =>
        page.FindAll("[data-ms-main]").Should().ContainSingle("{0} stands in for the main content (D55 rule 1)", state);

    private static KafkaSearchRig Rig(bool searchOn = true, bool tailOn = true, bool brokenMetadata = false, KafkaProfile? profile = null, int metadataAnswers = 0) =>
        new(
            engine: o =>
            {
                o.Topic("orders.in", _ => { });
            },
            studio: o => o.Capabilities.LiveTail = tailOn,
            searchOn: searchOn,
            profile: profile,
            wrap: brokenMetadata ? wire => new MetadataThrowingWire(wire, metadataAnswers) : null);

    private static async Task<IRenderedComponent<T>> OpenAsync<T>(KafkaSearchRig rig, string path, string query, string settled)
        where T : IComponent
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate(path + "?cluster=test" + query, intercepted: false);
        IRenderedComponent<T> page = rig.Studio.Context.Render<T>();
        page.WaitForAssertion(() => page.FindAll(settled).Should().NotBeEmpty(), Wait);
        return page;
    }

    private const string Anchor = "&topic=orders.in&partition=0&offset=0";

    [Fact]
    public async Task Related_with_the_capability_off_is_one_main()
    {
        await using KafkaSearchRig rig = Rig(searchOn: false);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", Anchor, ".ms-capability-disabled");

        OneMain(page, "the capability notice");
    }

    /// <summary>
    /// A read that fails in the engine reaches Related as the anchor's note, which is a main of its own: the engine turns a wire failure into a value, so the page's own error state
    /// (a failure that escapes the engine) cannot be reached from a render; its markup is held at the source, as the page's other structure is.
    /// </summary>
    [Fact]
    public async Task Related_with_a_failed_read_is_one_main_and_its_error_state_is_one_marked_element()
    {
        await using KafkaSearchRig rig = Rig(brokenMetadata: true);
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 0, "k", "v", ("correlation-id", "c-1"));
        OneMain(await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", Anchor, ".ms-k-note"), "the note a failed read gives");

        string source = File.ReadAllText(DataStudio.Marten.Tests.Conventions.RepositoryRoot.Combine("src", "DataStudio.Kafka", "Components", "Pages", "KafkaRelatedBody.razor"));
        System.Text.RegularExpressions.Regex.IsMatch(source, @"else if \(error is not null\)\s*\{\s*<div data-ms-main>\s*<ErrorAlert Message=""@error"" />\s*</div>\s*\}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))
            .Should().BeTrue("the error state is one element that carries the marker");
    }

    [Fact]
    public async Task Related_around_a_topic_the_visitor_may_not_read_is_one_main()
    {
        await using KafkaSearchRig rig = Rig();
        rig.Studio.Authorization.AllowKafka(static resource => resource.Topic != "secret");
        rig.Topic("secret");
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", "&topic=secret&partition=0&offset=0", ".ms-empty");

        page.Find(".ms-empty-title").TextContent.Should().Be("Not found");
        OneMain(page, "the Not found state");
    }

    [Fact]
    public async Task Related_around_a_topic_the_cluster_does_not_list_is_one_main_and_a_note()
    {
        await using KafkaSearchRig rig = Rig();
        rig.Topic("orders.in");
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", "&topic=nowhere&partition=0&offset=0", ".ms-k-note");

        OneMain(page, "the note");
    }

    [Fact]
    public async Task Related_around_a_record_that_is_not_there_is_one_main()
    {
        await using KafkaSearchRig rig = Rig();
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 0, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", "&topic=orders.in&partition=0&offset=999", ".ms-empty, .ms-k-note");

        OneMain(page, "the note");
    }

    [Fact]
    public async Task Related_around_a_record_with_no_correlation_value_is_one_main_holding_its_keys()
    {
        await using KafkaSearchRig rig = Rig();
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 0, null, "v");
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", Anchor, ".ms-k-keys");

        OneMain(page, "the keys and their note");
        page.Find("[data-ms-main]").QuerySelector(".ms-k-keys").Should().NotBeNull("the keys section is what the page has when the record has nothing to correlate by");
        page.FindAll(".ms-k-search-form").Should().BeEmpty("with no keys there is nothing to search for");
    }

    [Fact]
    public async Task Related_with_no_address_is_one_main()
    {
        await using KafkaSearchRig rig = Rig();
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync<KafkaRelatedPage>(rig, "kafka/related", string.Empty, ".ms-empty");

        OneMain(page, "the empty state");
    }

    [Fact]
    public async Task Search_with_the_capability_off_is_one_main()
    {
        await using KafkaSearchRig rig = Rig(searchOn: false);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync<KafkaSearchPage>(rig, "kafka/search", string.Empty, ".ms-capability-disabled");

        OneMain(page, "the capability notice");
    }

    [Fact]
    public async Task Search_with_a_read_that_failed_is_one_main()
    {
        await using KafkaSearchRig rig = Rig(brokenMetadata: true);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync<KafkaSearchPage>(rig, "kafka/search", string.Empty, ".ms-alert, .ms-error, [role=alert]");

        OneMain(page, "the error");
    }

    [Fact]
    public async Task Tail_with_either_capability_off_is_one_main()
    {
        await using KafkaSearchRig tailOff = Rig(tailOn: false);
        OneMain(await OpenAsync<KafkaTailPage>(tailOff, "kafka/tail", string.Empty, ".ms-capability-disabled"), "the live tail notice");

        await using KafkaSearchRig searchOff = Rig(searchOn: false);
        OneMain(await OpenAsync<KafkaTailPage>(searchOff, "kafka/tail", string.Empty, ".ms-capability-disabled"), "the search notice");
    }

    [Fact]
    public async Task Tail_with_a_read_that_failed_is_one_main()
    {
        await using KafkaSearchRig rig = Rig(brokenMetadata: true);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync<KafkaTailPage>(rig, "kafka/tail", string.Empty, ".ms-alert, .ms-error, [role=alert]");

        OneMain(page, "the error");
    }

    [Fact]
    public async Task Tail_under_a_profile_that_forbids_it_is_one_main()
    {
        await using KafkaSearchRig rig = Rig(profile: KafkaProfile.Production);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync<KafkaTailPage>(rig, "kafka/tail", string.Empty, ".ms-k-tail-forbidden");

        OneMain(page, "the profile's note");
    }
}
