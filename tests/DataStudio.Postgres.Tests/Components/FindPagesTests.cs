using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Layout;
using DataStudio.Database.Components.Layout;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Find;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// #204: Find also goes to the studio's pages, on every page. What the rail shows is defined once (<see cref="StudioRailEntries" />), the rail draws it and
/// Find's Page group offers exactly it, so a page Find offers is a page the rail draws for this visitor and grants nothing more (D44, D5).
/// </summary>
public class FindPagesTests
{
    private static readonly StudioScope Active = new("default", "default", null);

    private static PostgresComponentContext Context(params FakeFindContributor[] contributors)
    {
        PostgresComponentContext context = new(services =>
        {
            foreach (FakeFindContributor contributor in contributors)
            {
                services.AddSingleton<IFindContributor>(contributor);
            }
        });

        context.JSInterop.Setup<bool>("martenStudio.find.enhance", _ => true).SetResult(true);
        return context;
    }

    private static string[] PageLabels(IRenderedComponent<HeaderFind> box) =>
        [.. box.FindAll(".ms-find-group:has(.ms-find-group-title) a.ms-find-hit").Select(static x => x.QuerySelector(".ms-find-hit-title")!.TextContent)];

    private static async Task<IRenderedComponent<HeaderFind>> TypeAsync(IRenderedComponent<HeaderFind> box, string value)
    {
        await box.InvokeAsync(() => box.Instance.FindAsync(value));
        return box;
    }

    // The rail's entries are one definition

    [Fact]
    public async Task The_entries_are_the_links_the_rail_draws_in_the_order_it_draws_them()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Options.Capabilities.RunSql = true;

        IRenderedComponent<NavMenu> menu = context.Render<NavMenu>();
        StudioRailEntries entries = context.Services.GetRequiredService<StudioRailEntries>();

        entries.Entries().Select(static x => x.Href).Should().Equal(menu.FindAll("a.ms-nav-link").Select(static x => x.GetAttribute("href")));
        entries.Entries().Select(static x => x.Label).Should().Equal(menu.FindAll("a.ms-nav-link .ms-nav-link-text").Select(static x => x.TextContent));
    }

    [Fact]
    public async Task Query_is_not_an_entry_while_RunSql_is_off_and_is_one_with_it_on()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        StudioRailEntries entries = context.Services.GetRequiredService<StudioRailEntries>();

        context.Options.Capabilities.RunSql = false;
        entries.Entries().Select(static x => x.Label).Should().NotContain("Query").And.Contain("Plan");

        context.Options.Capabilities.RunSql = true;
        entries.Entries().Select(static x => x.Label).Should().Contain("Query");
    }

    [Fact]
    public async Task Query_is_not_an_entry_under_ReadOnly_whatever_RunSql_says()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Options.Capabilities.RunSql = true;
        context.ShellOptions.ReadOnly = true;

        context.Services.GetRequiredService<StudioRailEntries>().Entries().Select(static x => x.Label).Should().NotContain("Query");
    }

    // The Page group

    /// <summary>A name or a word of the tooltip that only one entry has: that page opens, with the rail's own link ("locks" is in Sessions' tooltip alone).</summary>
    [Theory]
    [InlineData("sess", "Sessions")]
    [InlineData("SESS", "Sessions")]
    [InlineData("heal", "Health")]
    [InlineData("locks", "Sessions")]
    public async Task A_part_of_a_pages_name_or_tooltip_that_one_page_has_opens_that_page_with_the_rails_link(string typed, string expected)
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        StudioRailEntry entry = context.Services.GetRequiredService<StudioRailEntries>().Entries().First(x => x.Label == expected);
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        await TypeAsync(box, typed);

        context.CurrentUri.Should().EndWith(entry.Href);
    }

    /// <summary>Several pages are listed with their section and the rail's links, and none opens by itself.</summary>
    [Fact]
    public async Task Several_matching_pages_are_listed_with_their_section_and_the_rails_link_and_none_opens()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        string before = context.CurrentUri;
        StudioRailEntry sessions = context.Services.GetRequiredService<StudioRailEntries>().Entries().First(static x => x.Label == "Sessions");
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        await TypeAsync(box, "s");

        IElement hit = box.FindAll("a.ms-find-hit").First(static x => x.QuerySelector(".ms-find-hit-title")!.TextContent == "Sessions");
        hit.GetAttribute("href").Should().Be(sessions.Href);
        hit.QuerySelector(".ms-find-hit-detail")!.TextContent.Should().Be(sessions.SectionTitle);
        box.Find(".ms-find-group-title").TextContent.Should().Be("Page");
        box.Find(".ms-find-status").TextContent.Should().Be(box.FindAll("a.ms-find-hit").Count + " results");
        context.CurrentUri.Should().Be(before, "several pages are for the visitor to choose between");
    }

    [Fact]
    public async Task A_word_that_starts_with_the_text_ranks_before_one_that_only_contains_it_and_ties_keep_the_rails_order()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        IReadOnlyList<StudioRailEntry> rail = context.Services.GetRequiredService<StudioRailEntries>().Entries();
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        // One letter that starts a word of some entries and sits inside others.
        const string typed = "s";
        static bool Starts(StudioRailEntry entry) =>
            new[] { entry.Label, entry.Title }.Any(static x => System.Text.RegularExpressions.Regex.Split(x, "[^\\p{L}\\p{N}]+").Any(word => word.StartsWith("s", StringComparison.OrdinalIgnoreCase)));
        static bool Contains(StudioRailEntry entry) =>
            new[] { entry.Label, entry.Title }.Any(static x => x.Contains('s', StringComparison.OrdinalIgnoreCase));

        string[] expected =
        [
            .. rail.Where(Starts).Select(static x => x.Label),
            .. rail.Where(x => Contains(x) && !Starts(x)).Select(static x => x.Label),
        ];
        expected.Should().NotBeEmpty();
        rail.Where(Starts).Should().NotBeEmpty("the data of this test: some entries have a word that starts with the letter");
        rail.Where(x => Contains(x) && !Starts(x)).Should().NotBeEmpty("the data of this test: and some only contain it");

        await TypeAsync(box, typed);

        PageLabels(box).Should().Equal(expected);
    }

    [Fact]
    public async Task A_value_no_page_matches_offers_nothing_and_says_so()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        string before = context.CurrentUri;
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        await TypeAsync(box, "zzzzqqqq");

        box.FindAll("a.ms-find-hit").Should().BeEmpty();
        box.Find(".ms-find-status").TextContent.Should().Be("Nothing found");
        context.CurrentUri.Should().Be(before);
    }

    [Fact]
    public async Task Exactly_one_page_opens_by_itself_and_the_popover_closes()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Options.Capabilities.RunSql = true;
        IReadOnlyList<StudioRailEntry> rail = context.Services.GetRequiredService<StudioRailEntries>().Entries();
        StudioRailEntry only = rail.First(static x => x.Label == "Relationships");
        rail.Count(x => x.Label.Contains("Relationships", StringComparison.OrdinalIgnoreCase) || x.Title.Contains("Relationships", StringComparison.OrdinalIgnoreCase)).Should().Be(1, "the data of this test");
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        await TypeAsync(box, "relationships");

        context.CurrentUri.Should().EndWith(only.Href, "the one page is opened with the rail's link");
        context.JSInterop.VerifyInvoke("martenStudio.find.dismiss", 1);
    }

    [Fact]
    public async Task The_current_page_is_offered_like_any_other()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Navigate("studio/postgres/health");
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        await TypeAsync(box, "h");

        PageLabels(box).Should().Contain("Health", "the page on screen is a page like any other");
    }

    [Fact]
    public async Task The_box_runs_on_Enter_only_and_the_field_is_never_bound()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();

        box.Find("input#ms-find-input").HasAttribute("value").Should().BeFalse();
        box.FindAll("a.ms-find-hit").Should().BeEmpty("nothing runs until Enter");
        context.JSInterop.VerifyInvoke("martenStudio.find.enhance", 1);
        box.Find("input#ms-find-input").GetAttribute("aria-label").Should().Be("Find a page");
    }

    // Pages in Find grant nothing

    [Theory]
    [InlineData("query")]
    [InlineData("Query")]
    [InlineData("run")]
    public async Task A_page_the_rail_hides_is_never_offered_on_a_page_of_no_module(string typed)
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Options.Capabilities.RunSql.Should().BeFalse();
        context.Navigate("studio/activity");

        IRenderedComponent<StudioLayout> layout = context.Render<StudioLayout>(parameters => parameters.Add(x => x.Body, static builder => builder.AddContent(0, string.Empty)));
        layout.WaitForState(() => layout.Instance.PreferencesLoaded);
        layout.FindAll("#ms-find-input").Should().ContainSingle("the shell's box, on a page of no module");
        IRenderedComponent<HeaderFind> box = layout.FindComponent<HeaderFind>();

        await TypeAsync(box, typed);

        box.FindAll("a.ms-find-hit").Select(static x => x.GetAttribute("href")!.Split('?')[0]).Should().NotContain("postgres/query");
        box.FindAll(".ms-find-hit-title").Select(static x => x.TextContent).Should().NotContain("Query");
    }

    [Fact]
    public async Task A_page_the_rail_hides_is_never_offered_in_a_database_box_either()
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents");
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        context.Options.Capabilities.RunSql.Should().BeFalse();

        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("query"));

        box.FindAll("a.ms-find-hit").Select(static x => x.GetAttribute("href")!.Split('?')[0]).Should().NotContain("postgres/query");
        box.FindAll(".ms-find-hit-title").Select(static x => x.TextContent).Should().NotContain("Query");

        // And once the capability is on, the same words offer it - it is the one page that matches, so it opens: the rail and Find agree.
        context.Options.Capabilities.RunSql = true;
        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("query"));
        context.CurrentUri.Should().Contain("postgres/query");
    }

    // The database's box composes the same frame

    [Fact]
    public async Task The_database_box_lists_the_Page_group_above_its_own_and_nothing_opens_by_itself()
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents").Returns("documents", null, FakeFindContributor.Hit(Active, "Document", "health"));
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        string before = context.CurrentUri;

        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("health"));

        box.FindAll(".ms-find-group-title").Select(static x => x.TextContent).Should().Equal("Page", "Document");
        box.FindAll("a.ms-find-hit").Count.Should().BeGreaterThan(1);
        box.FindAll("a.ms-find-hit")[^1].GetAttribute("href").Should().Be("/postgres/document?id=health");
        context.CurrentUri.Should().Be(before, "a page and a document: both are listed, neither opens");
        box.FindAll("#ms-find-input").Should().ContainSingle();
    }

    [Fact]
    public async Task One_database_hit_and_one_page_open_nothing_and_one_database_hit_alone_still_opens()
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents").Returns("documents", null, FakeFindContributor.Hit(Active, "Document", "relationships"));
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        string before = context.CurrentUri;
        IRenderedComponent<FindBox> box = context.Render<FindBox>();

        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("relationships"));
        context.CurrentUri.Should().Be(before, "one page and one document are two hits");
        box.FindAll("a.ms-find-hit").Should().HaveCount(2);

        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("zzzzqqqq"));
        documents.Returns("documents", null, FakeFindContributor.Hit(Active, "Document", "42"));
        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("zzzzqqqq"));
        context.CurrentUri.Should().EndWith("/postgres/document?id=42", "no page matched, so the existing rule holds");
    }

    [Fact]
    public async Task One_page_beside_no_database_hit_opens_in_the_database_box()
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents");
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        IRenderedComponent<FindBox> box = context.Render<FindBox>();

        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("relationships"));

        context.CurrentUri.Should().Contain("postgres/relationships");
    }

    [Fact]
    public async Task With_no_scope_yet_the_database_box_finds_pages_only_and_asks_no_contributor()
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents").Returns("documents", null, FakeFindContributor.Hit(Active, "Document", "1"));
        using PostgresComponentContext context = Context(documents);

        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        box.Find("#ms-find-input").GetAttribute("aria-label").Should().Be("Find a page");

        // The frame answers an Enter with the pages; the database kinds wait for a scope.
        IRenderedComponent<HeaderFind> frame = box.FindComponent<HeaderFind>();
        await box.InvokeAsync(() => frame.Instance.FindAsync("s"));

        documents.Calls.Should().BeEmpty();
        box.FindAll(".ms-find-group-title").Select(static x => x.TextContent).Should().Equal("Page");
    }

    [Fact]
    public async Task Escape_closes_the_pages_too()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();
        await TypeAsync(box, "s");
        box.FindAll("[data-ms-find-panel]").Should().ContainSingle();

        await box.InvokeAsync(() => box.Instance.CloseAsync());

        box.FindAll("[data-ms-find-panel]").Should().BeEmpty();
        box.Find(".ms-find-status").TextContent.Should().BeEmpty();
    }

    // A search that answers after the visitor has closed the box

    /// <summary>
    /// The database search of an Enter is still running when the visitor presses Escape, and it answers later (a contributor that ignores its token):
    /// the answer finds the pages dropped. No exception, and no page is opened for a visitor who closed the box.
    /// </summary>
    [Fact]
    public async Task A_search_that_answers_after_Escape_neither_throws_nor_opens_the_page()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeFindContributor documents = new(10, "Documents")
        {
            Behavior = async (_, _, _) =>
            {
                started.TrySetResult();
                await gate.Task.Bounded();
                return new FindContribution([], "documents", []);
            },
        };
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        string before = context.CurrentUri;
        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        HeaderFind frame = box.FindComponent<HeaderFind>().Instance;

        Task find = box.InvokeAsync(() => frame.FindAsync("relationships"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        await box.InvokeAsync(() => frame.CloseAsync());
        gate.SetResult();

        await find.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        context.CurrentUri.Should().Be(before, "the page that matched is not opened after Escape");
        box.FindAll("a.ms-find-hit").Should().BeEmpty("Escape dropped the pages");
    }

    [Fact]
    public async Task The_Page_group_stays_while_the_database_is_searching()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeFindContributor documents = new(10, "Documents")
        {
            Behavior = async (_, _, _) =>
            {
                started.TrySetResult();
                await gate.Task.Bounded();
                return new FindContribution([FakeFindContributor.Hit(Active, "Document", "1")], "documents", []);
            },
        };
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        HeaderFind frame = box.FindComponent<HeaderFind>().Instance;

        Task find = box.InvokeAsync(() => frame.FindAsync("health"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);

        box.FindAll(".ms-find-busy").Should().ContainSingle("the database is searching");
        box.FindAll(".ms-find-group-title").Select(static x => x.TextContent).Should().Equal("Page");
        box.FindAll("a.ms-find-hit").Select(static x => x.QuerySelector(".ms-find-hit-title")!.TextContent).Should().Equal("Health");

        gate.SetResult();
        await find.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        box.FindAll(".ms-find-group-title").Select(static x => x.TextContent).Should().Equal("Page", "Document");
    }

    // A navigation closes the box

    [Theory]
    [InlineData("studio/postgres/sessions")]
    [InlineData("studio/postgres/health?x=1")]
    public async Task A_navigation_closes_the_results_and_a_change_of_the_query_alone_does_too(string to)
    {
        FakeFindContributor documents = new FakeFindContributor(10, "Documents").Returns("documents", null, FakeFindContributor.Hit(Active, "Document", "health"));
        using PostgresComponentContext context = Context(documents);
        await context.ReadyAsync();
        context.Navigate("studio/postgres/health");
        IRenderedComponent<FindBox> box = context.Render<FindBox>();
        await box.InvokeAsync(() => box.FindComponent<HeaderFind>().Instance.FindAsync("health"));
        box.FindAll(".ms-find-group-title").Should().HaveCount(2, "the page and the document are listed");

        context.Navigate(to);

        box.WaitForAssertion(() => box.FindAll("[data-ms-find-panel]").Should().BeEmpty());
        box.Find(".ms-find-status").TextContent.Should().BeEmpty();
    }

    [Fact]
    public async Task The_standalone_box_closes_on_a_navigation_too_and_stops_listening_when_it_is_disposed()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        IRenderedComponent<HeaderFind> box = context.Render<HeaderFind>();
        await TypeAsync(box, "s");
        box.FindAll("[data-ms-find-panel]").Should().ContainSingle();

        context.Navigate("studio/postgres/sessions");

        box.WaitForAssertion(() => box.FindAll("[data-ms-find-panel]").Should().BeEmpty());

        await box.Instance.DisposeAsync();
        Action navigate = () => context.Navigate("studio/postgres/health");
        navigate.Should().NotThrow("a disposed box has unsubscribed");
    }
}
