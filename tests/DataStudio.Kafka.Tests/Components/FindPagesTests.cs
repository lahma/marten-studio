using Bunit;

using DataStudio.Components;
using DataStudio.Components.Layout;
using DataStudio.Kafka.Tests.Support;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// #204: the shell's Find box on a Kafka page finds pages alone, and only the pages the rail draws for this visitor: an entry whose capability is off
/// is not offered, and the Kafka module references nothing new for it (the box and the rail's one definition are the shell's).
/// </summary>
public class FindPagesTests
{
    private static string[] Offered(KafkaHarness harness) =>
        [.. harness.Context.Services.GetRequiredService<StudioRailEntries>().Entries().Select(static x => x.Label)];

    [Fact]
    public async Task Search_and_Live_tail_are_offered_only_while_the_rail_draws_them()
    {
        using KafkaHarness off = new();
        using KafkaHarness searchOnly = new(static o => o.Capabilities.SearchRecords = true);
        using KafkaHarness on = new(static o => o.Capabilities = KafkaCapabilities.All());
        using KafkaHarness readOnly = new(static o => o.Capabilities = KafkaCapabilities.All());
        readOnly.Context.ShellOptions.ReadOnly = true;
        await off.Context.ReadyAsync();
        await searchOnly.Context.ReadyAsync();
        await on.Context.ReadyAsync();
        await readOnly.Context.ReadyAsync();

        Offered(off).Should().Contain("Topics").And.NotContain(["Search", "Live tail"]);
        Offered(searchOnly).Should().Contain("Search").And.NotContain("Live tail");
        Offered(on).Should().Contain(["Search", "Live tail"]);
        Offered(readOnly).Should().NotContain(["Search", "Live tail"], "the shell's ReadOnly turns every capability off");
    }

    [Fact]
    public async Task The_links_are_the_rails()
    {
        using KafkaHarness harness = new(static o => o.Capabilities = KafkaCapabilities.All());
        await harness.Context.ReadyAsync();

        IRenderedComponent<NavMenu> rail = harness.Context.Render<NavMenu>();

        harness.Context.Services.GetRequiredService<StudioRailEntries>().Entries().Select(static x => x.Href)
            .Should().Equal(rail.FindAll("a.ms-nav-link").Select(static x => x.GetAttribute("href")));
    }

    [Fact]
    public async Task A_Search_the_rail_hides_is_not_found_by_typing_it_and_a_page_it_draws_is()
    {
        using KafkaHarness harness = new();
        await harness.Context.ReadyAsync();
        harness.Context.Navigate("studio/activity");
        IRenderedComponent<HeaderFind> box = harness.Context.Render<HeaderFind>();

        await box.InvokeAsync(() => box.Instance.FindAsync("search"));
        harness.Context.CurrentUri.Should().NotContain("kafka/search", "the capability is off, so the rail has no Search and Find cannot open it");
        box.FindAll(".ms-find-hit-title").Select(static x => x.TextContent).Should().NotContain("Search");
        harness.Context.Navigate("studio/activity");

        // Topics is the one page the words match, so it opens by itself.
        await box.InvokeAsync(() => box.Instance.FindAsync("topic"));
        harness.Context.CurrentUri.Should().EndWith(
            harness.Context.Services.GetRequiredService<StudioRailEntries>().Entries().First(static x => x.Label == "Topics").Href);
    }

    [Theory]
    [InlineData("/studio")]
    [InlineData("/studio/activity")]
    [InlineData("/studio/kafka")]
    [InlineData("/studio/no-such-page")]
    public async Task Every_page_has_one_find_field_and_a_kafka_only_or_shared_front_page_has_the_shells(string path)
    {
        using KafkaHarness harness = new(null, null, [KafkaHarness.Primary], withHostModule: true);
        await harness.Context.ReadyAsync();
        harness.Context.Navigate(path);

        IRenderedComponent<StudioRoutes> routes = harness.Context.Render<StudioRoutes>();
        routes.WaitForState(() => routes.FindComponent<StudioLayout>().Instance.PreferencesLoaded);

        routes.FindAll("#ms-find-input").Should().ContainSingle();
        routes.Find("#ms-find-input").GetAttribute("aria-label").Should().Be("Find a page");
    }
}
