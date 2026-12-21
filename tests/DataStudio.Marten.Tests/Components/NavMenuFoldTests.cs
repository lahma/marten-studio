using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Layout;
using DataStudio.Components.Pages;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// UX3-CHROME 1 and 2 (D55): each section of the rail is a native <c>&lt;details&gt;</c> that folds and that the browser remembers, the section of the page on screen is
/// marked so the script keeps it open, a folded section's summary still wears its entries' badges, and the front page's tiles wear the same badges in words.
/// </summary>
public class NavMenuFoldTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static async Task<IRenderedComponent<NavMenu>> RenderRailAsync(StudioComponentContext context, string? uri = null)
    {
        context.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        await context.State.EnsureInitializedAsync(Token);
        if (uri is not null)
        {
            context.Navigate(uri);
        }

        return context.Render<NavMenu>();
    }

    [Fact]
    public async Task Every_section_is_a_remembered_details_drawn_open_with_its_heading_inside_the_summary_and_its_entries_in_a_list()
    {
        await using StudioComponentContext context = new();
        IRenderedComponent<NavMenu> nav = await RenderRailAsync(context);

        IReadOnlyList<IElement> folds = nav.FindAll("details.ms-rail-fold");
        folds.Should().NotBeEmpty();
        folds.Select(static x => x.GetAttribute("data-ms-remember")).Should().OnlyHaveUniqueItems("a key for each section, so a fold is remembered alone")
            .And.OnlyContain(static x => x!.StartsWith("rail:", StringComparison.Ordinal));
        folds.Should().OnlyContain(static x => x.HasAttribute("open"), "the server draws every section open: a visitor who never folds sees the rail as it was");

        foreach (IElement fold in folds)
        {
            fold.QuerySelector(":scope > summary.ms-rail-fold-summary > .ms-sidebar-section")!.TextContent.Trim().Should().NotBeEmpty("the heading is in the summary");
            fold.QuerySelectorAll(":scope > ul.ms-rail-fold-items > li.ms-nav-item").Should().NotBeEmpty("the entries are the summary's list");
        }

        nav.FindAll(".ms-sidebar-section").Select(static x => x.TextContent.Trim()).Should().Equal(
            folds.Select(static x => x.QuerySelector("summary")!.GetAttribute("title")!), "the title of a summary is its section's heading, the tooltip on the 56 px rail");
    }

    /// <summary>#255: a host's own title is cut by the rail with an ellipsis and says the whole of itself on hover; the default title, drawn as the wordmark, is neither.</summary>
    [Fact]
    public async Task A_hosts_own_title_ellipsizes_and_says_the_whole_title_on_hover_and_the_wordmark_does_neither()
    {
        const string Title = "Orders and Fulfilment - Data Studio";
        await using StudioComponentContext own = new();
        own.ShellOptions.Title = Title;
        IRenderedComponent<NavMenu> custom = await RenderRailAsync(own);

        IElement span = custom.Find(".ms-sidebar-brand-text");
        span.ClassList.Should().Contain("ms-sidebar-brand-title");
        span.GetAttribute("title").Should().Be(Title);
        span.TextContent.Should().Be(Title);

        await using StudioComponentContext standard = new();
        IRenderedComponent<NavMenu> wordmark = await RenderRailAsync(standard);

        IElement brand = wordmark.Find(".ms-sidebar-brand-text");
        brand.ClassList.Should().NotContain("ms-sidebar-brand-title");
        brand.HasAttribute("title").Should().BeFalse();
    }

    [Fact]
    public async Task The_section_of_the_page_on_screen_is_marked_and_no_other_is_and_its_summary_folds_like_any_other()
    {
        await using StudioComponentContext context = new();
        IRenderedComponent<NavMenu> nav = await RenderRailAsync(context, "studio/marten/documents");

        IElement active = nav.Find("a.ms-nav-link.ms-nav-active");
        IElement holder = active.Closest("details.ms-rail-fold")!;

        nav.FindAll("details.ms-rail-fold[data-ms-current]").Should().ContainSingle().Which.Should().BeSameAs(holder);
        holder.GetAttribute("data-ms-current").Should().Be("true");
        nav.FindAll("summary[aria-disabled]").Should().BeEmpty("the current section's summary is a control like any other: folding it is the visitor's choice");
    }

    [Fact]
    public async Task A_folded_sections_summary_wears_the_badges_of_its_entries_and_its_name_says_them_in_words()
    {
        await using StudioComponentContext context = new();
        context.NavBadges.DeadLetters = 12;
        IRenderedComponent<NavMenu> nav = await RenderRailAsync(context, "studio/marten/documents");

        IElement entry = nav.FindAll("a.ms-nav-link").Single(static x => x.QuerySelector(".ms-nav-link-text")!.TextContent.Trim() == "Dead letters");
        IElement fold = entry.Closest("details.ms-rail-fold")!;
        IElement summary = fold.QuerySelector(":scope > summary")!;

        IElement badge = summary.QuerySelector(".ms-rail-fold-badges .ms-nav-badge")!;
        badge.TextContent.Trim().Should().Be("12");
        badge.ClassList.Should().Contain(["ms-nav-badge", "ms-count", "ms-count-danger"]).And.NotContain("ms-count-dot", "a number is not a dot");
        badge.GetAttribute("title").Should().StartWith("Dead letters: ").And.Contain("could not apply");
        badge.GetAttribute("aria-label").Should().Be(badge.GetAttribute("title"), "a badge is named by its own label, as an entry's badge is, so the summary's name (its content) holds it");
        summary.QuerySelector(".ms-rail-fold-badges")!.HasAttribute("aria-hidden").Should().BeFalse("the strip is not drawn while the section is open, and read with the summary while it is folded");
        summary.HasAttribute("aria-label").Should().BeFalse("the name is the summary's content: the title, then the badges");

        entry.QuerySelector(".ms-nav-badge")!.TextContent.Trim().Should().Be("12", "the entry itself still wears its badge: the fold's CSS shows one of the two");
    }

    [Fact]
    public async Task A_section_with_no_badge_has_an_empty_badge_slot_and_is_named_by_its_title()
    {
        await using StudioComponentContext context = new();
        IRenderedComponent<NavMenu> nav = await RenderRailAsync(context);

        foreach (IElement summary in nav.FindAll("summary.ms-rail-fold-summary"))
        {
            summary.QuerySelectorAll(".ms-rail-fold-badges .ms-nav-badge").Should().BeEmpty();
            summary.HasAttribute("aria-label").Should().BeFalse();
            summary.QuerySelector(".ms-rail-fold-name")!.TextContent.Trim().Should().Be(summary.GetAttribute("title"), "the 56 px rail hides the heading's text and names the summary by this copy of it");
            summary.QuerySelector(".ms-sidebar-section")!.TextContent.Trim().Should().Be(summary.GetAttribute("title"));
        }
    }

    [Fact]
    public async Task The_rail_publishes_what_it_read_so_the_front_page_reads_nothing()
    {
        await using StudioComponentContext context = new();
        context.NavBadges.DeadLetters = 12;
        StudioRailBadges board = context.Services.GetRequiredService<StudioRailBadges>();
        board.Current.Should().BeEmpty("nothing is read before a rail is drawn");

        await RenderRailAsync(context);

        board.Current.Values.Should().Contain(static x => x.Text == "12");
    }

    [Fact]
    public async Task The_front_pages_tile_wears_its_modules_badges_in_words_and_redraws_when_the_rail_reads()
    {
        await using StudioComponentContext context = new(Support.SecondModule.AddTo);
        context.NavBadges.DeadLetters = 12;
        context.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        await context.State.EnsureInitializedAsync(Token);

        IRenderedComponent<Front> page = context.Render<Front>();

        page.FindAll(".ms-front-tile-badges").Should().BeEmpty("a tile reads nothing: before the rail has, it wears nothing");

        context.Render<NavMenu>();

        page.WaitForAssertion(() => page.FindAll(".ms-front-tile-badge").Should().ContainSingle());
        IElement tile = page.FindAll(".ms-front-tile")[0];
        IElement badge = tile.QuerySelector(".ms-front-tile-badge")!;
        badge.QuerySelector(".ms-nav-badge")!.TextContent.Trim().Should().Be("12");
        badge.QuerySelector(".ms-nav-badge")!.GetAttribute("aria-hidden").Should().Be("true", "the sentence beside it is its name");
        badge.QuerySelector(".ms-nav-badge")!.ClassList.Should().Contain(["ms-nav-badge", "ms-count", "ms-count-danger"], "the front page draws the rail's badge in the same tone");
        badge.QuerySelector(".ms-front-tile-badge-text")!.TextContent.Should().Contain("Dead letters: ").And.Contain("could not apply", "the state is said in words, not colour alone");
        badge.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a notice that changes how to read the page stays visible");
        page.FindAll(".ms-front-tile")[^1].QuerySelector(".ms-front-tile-badges").Should().BeNull("another module's tile wears none of this module's badges");
    }

    [Fact]
    public async Task The_front_pages_tile_draws_an_amber_dot_for_a_badge_with_no_number()
    {
        await using StudioComponentContext context = new(Support.SecondModule.AddTo);
        context.NavBadges.ProjectionsNeedAttention = true;
        context.NavBadges.ProjectionsExplanation = "OrderSummary:All is 5,000 events behind";
        context.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        await context.State.EnsureInitializedAsync(Token);

        IRenderedComponent<Front> page = context.Render<Front>();
        context.Render<NavMenu>();

        page.WaitForAssertion(() => page.FindAll(".ms-front-tile-badge").Should().ContainSingle());
        IElement badge = page.Find(".ms-front-tile-badge .ms-nav-badge");

        badge.TextContent.Trim().Should().BeEmpty("a dot carries no number");
        badge.ClassList.Should().Contain(["ms-nav-badge", "ms-count", "ms-count-warning", "ms-count-dot"]).And.NotContain("ms-count-danger");
    }

    [Fact]
    public async Task The_front_page_has_a_header_and_its_tiles_are_the_main_content()
    {
        await using StudioComponentContext context = new(Support.SecondModule.AddTo);

        IRenderedComponent<Front> page = context.Render<Front>();

        page.Find("h1.ms-page-title").TextContent.Trim().Should().NotBeEmpty();
        page.Find(".ms-page-header").ParentElement!.ClassList.Should().Contain("ms-front-lockup", "the title stands beside the studio's mark (D56)");
        page.Find(".ms-front-lockup").ParentElement!.ClassList.Should().Contain("ms-front");
        page.Find(".ms-front-lockup .ms-brand-mark").GetAttribute("aria-hidden").Should().Be("true");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-front-tiles");
        page.FindAll(".ms-about-toggle").Should().BeEmpty("the front page has nothing to explain: no About to open");
    }
}
