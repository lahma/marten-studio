using DataStudio.Marten.Services;
using Bunit;

using DataStudio.Marten.Services.Documents;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Database;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// The documents browser: the rail, the list, the parse strip, the chooser and the pager.
/// </summary>
public class DocumentsPageTests
{
    [Fact]
    public void The_rail_draws_the_bands_in_order_with_pinned_first()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(
            documents: [FakeDocuments.Collection("customer"), FakeDocuments.Collection("order")],
            discovered: [FakeDocuments.Collection("orphan", registered: false)]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.TextOfAll(".ms-rail-name").Should().Equal(
        [
            "Pinned",
            "Recent",
            "Documents",
            "Discovered (unregistered)",
        ]);
        page.TextOfAll(".ms-rail-count").Should().Equal("0", "1", "2", "1");
    }

    /// <summary>The rail scrolls inside itself on a desktop, so the keyboard can reach it, and it says what it is.</summary>
    [Fact]
    public void The_rail_takes_the_keyboards_focus_and_has_a_name()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer")]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        var rail = page.Find("nav.ms-rail");
        rail.GetAttribute("tabindex").Should().Be("0");
        rail.GetAttribute("aria-label").Should().Be("Document collections");
    }

    [Fact]
    public void A_subclass_is_nested_under_its_root_rather_than_listed_beside_it()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents:
        [
            FakeDocuments.Collection(
                "vehicle",
                hierarchy: true,
                subclasses: [FakeDocuments.Collection("car"), FakeDocuments.Collection("truck")]),
        ]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.FindAll(".ms-rail-sublist .ms-collection-alias").Select(x => x.TextContent.Trim())
            .Should().Equal("car", "truck");
    }

    [Fact]
    public void An_estimated_count_is_prefixed_with_a_tilde_and_an_exact_one_is_not()
    {
        // D8: a number that looks exact when it is not is how a dashboard loses somebody's trust the first
        // time they check it.
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents:
        [
            FakeDocuments.Collection("customer", count: 1234),
            FakeDocuments.Collection("order", count: 5, estimate: false),
        ]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.TextOfAll(".ms-rail-badge-count").Should().Equal("~1,234", "5");
    }

    [Fact]
    public async Task Asking_for_an_exact_count_replaces_the_estimate_in_place()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer", count: 1234)]);
        context.Data.ExactCount = DocumentCount.Exact(1200);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        await page.Find(".ms-rail-action").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.TextOfAll(".ms-rail-badge-count").Should().Equal("1,200");
    }

    [Fact]
    public void The_flags_say_what_is_true_about_a_collection()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents:
        [
            FakeDocuments.Collection("order", softDeleted: true, conjoined: true, hierarchy: true),
        ]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.FindAll(".ms-rail-flag").Select(x => x.TextContent.Trim())
            .Should().Contain(["D", "T", "H"]);
    }

    [Fact]
    public void A_discovered_table_is_marked_as_one_nothing_claims()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(discovered: [FakeDocuments.Collection("orphan", registered: false)]);

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.FindAll(".ms-rail-flag-discovered").Should().NotBeEmpty();
    }

    [Fact]
    public void A_rail_that_could_not_be_read_says_so_rather_than_rendering_an_empty_store()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = CollectionRail.Failed("the database refused the read");

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.Find(".ms-error-alert").TextContent.Should().Contain("the database refused the read");
    }

    [Fact]
    public void With_no_collection_chosen_the_page_says_to_pick_one_and_still_draws_the_rail()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.Find(".ms-empty-title").TextContent.Should().Be("Pick a collection");
        page.FindAll(".ms-rail-group").Should().NotBeEmpty();
    }

    /// <summary>UX3-POLISH-2 5/5: the index has no table to lead with, so its empty state is the page's main content, and there is exactly one.</summary>
    [Fact]
    public void The_pick_a_collection_state_is_the_main_content()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    /// <summary>UX3-POLISH-2 (WCAG 2.4.3, 1.3.2): the list is drawn before the rail, so the reading order and the tab order reach the documents before every pinned, recent and collection link.</summary>
    [Fact]
    public void The_list_is_drawn_before_the_rail_in_the_markup()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();

        var page = context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>();

        page.Find(".ms-doc-layout").ClassList.Should().NotContain("ms-doc-layout-list-first");
        var children = page.Find(".ms-doc-layout").Children;
        children.Select(static x => x.ClassList.Contains("ms-doc-main") ? "list" : x.ClassList.Contains("ms-doc-rail") ? "rail" : "?").Should().Equal("list", "rail");
        children[0].ClassList.Should().Contain("ms-doc-main-lead");
        children[1].ClassList.Should().Contain("ms-doc-rail-beside");
        page.Markup.IndexOf("ms-doc-main ", StringComparison.Ordinal).Should().BeLessThan(page.Markup.IndexOf("ms-doc-rail ", StringComparison.Ordinal), "the list comes before the rail in the document");
    }

    [Fact]
    public void A_list_renders_a_row_per_document_with_a_link_that_carries_the_id_in_the_query_string()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows:
        [
            FakeDocuments.Row("8f1d5a6e-0000-0000-0000-000000000001"),
            FakeDocuments.Row("8f1d5a6e-0000-0000-0000-000000000002"),
        ]);

        var page = Render(context, "customer");

        page.FindAll(".ms-doc-row").Should().HaveCount(2);
        page.Find(".ms-doc-id").GetAttribute("href")
            .Should().Contain("marten/documents/customer/doc?")
            .And.Contain("id=8f1d5a6e-0000-0000-0000-000000000001");
    }

    [Fact]
    public async Task Every_document_row_takes_focus_and_carries_data_ms_row_so_the_shell_moves_between_rows_on_the_arrow_keys()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows:
        [
            FakeDocuments.Row("1"),
            FakeDocuments.Row("2"),
        ]);

        var page = Render(context, "customer");

        var rows = page.FindAll("tr.ms-doc-row");
        rows.Should().HaveCount(2);

        foreach (var row in rows)
        {
            row.GetAttribute("tabindex").Should().Be("0");
            row.GetAttribute("data-ms-row").Should().NotBeNull("studio.js moves the focus, and keeps the browser's own Space and arrows off a row, by this");
        }

        // A moved focus announces the row by its document's id and says whether its preview is open, as a row of the database browser does.
        rows[0].GetAttribute("aria-label").Should().Be("1");
        rows[1].GetAttribute("aria-label").Should().Be("2");
        rows.Should().OnlyContain(x => !x.HasAttribute("aria-expanded"), "a row of a plain table has no expanded state (axe: aria-conditional-attr)");
        rows.Should().OnlyContain(x => x.QuerySelector(".ms-doc-expander")!.GetAttribute("aria-expanded") == "false", "the button that opens the row says it");

        await page.Find("tr.ms-doc-row .ms-doc-expander").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var opened = page.FindAll("tr.ms-doc-row");
        opened[0].QuerySelector(".ms-doc-expander")!.GetAttribute("aria-expanded").Should().Be("true", "its preview is open");
        opened[1].QuerySelector(".ms-doc-expander")!.GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void A_deleted_row_and_a_tenanted_row_carry_badges()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows:
        [
            FakeDocuments.Row("1", deleted: true),
            FakeDocuments.Row("2", tenant: "acme"),
        ]);

        var page = Render(context, "customer");

        page.FindAll(".ms-badge-deleted").Should().ContainSingle();
        page.Find(".ms-badge-tenant").TextContent.Trim().Should().Be("acme");
    }

    [Fact]
    public void An_empty_result_says_so_rather_than_rendering_a_headerless_table()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page();

        var page = Render(context, "customer");

        page.Find(".ms-table-empty").TextContent.Should().Contain("No documents match");
    }

    [Fact]
    public void A_failed_read_blanks_only_the_list_region()
    {
        // Plan §4.8: a database being down breaks its own region, never navigation.
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = DocumentPage.Failed("57014: canceling statement due to statement timeout", "57014");

        var page = Render(context, "customer");

        page.Find(".ms-error-alert").TextContent.Should().Contain("57014");
        page.FindAll(".ms-rail-group").Should().NotBeEmpty("the rail is a different region");
    }

    [Fact]
    public void The_parse_strip_echoes_every_term_and_shows_the_worst_verdict()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(verdict: new SearchVerdict
        {
            // Both levels, the way DocumentDataService.BuildVerdict sets them: the strip's colour is
            // FilterLevel, because Level also carries the sort's verdict and DocumentTable renders that
            // one beside the column header instead.
            Level = IndexVerdictLevel.Red,
            FilterLevel = IndexVerdictLevel.Red,
            Chips =
            [
                new SearchChip(SearchChipKind.Predicate, "id:1", IndexVerdictLevel.Green, "id is the primary key.", null),
                new SearchChip(SearchChipKind.Predicate, "Nickname = bob", IndexVerdictLevel.Red,
                    "Nickname is only in the JSON.", "options.Schema.For<Customer>().Duplicate(x => x.Nickname);"),
            ],
            Suggestion = "options.Schema.For<Customer>().Duplicate(x => x.Nickname);",
        });

        var page = Render(context, "customer");

        page.Find(".ms-verdict-badge").TextContent.Trim().Should().Be("full scan");
        page.TextOfAll(".ms-search-chip").Should().Equal("id:1", "Nickname = bob");
        page.Find(".ms-verdict-reason .ms-code-inline").TextContent
            .Should().Be("options.Schema.For<Customer>().Duplicate(x => x.Nickname);");
    }

    [Fact]
    public void The_show_sql_disclosure_carries_the_statement_and_its_parameter_names()
    {
        // D14: there is no live SQL tail, and this is what answers the question people actually have.
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page();

        var page = Render(context, "customer");

        page.Find(".ms-code-sql").TextContent.Should().Contain("mt_doc_customer");
        page.Find(".ms-sql-parameters").TextContent.Should().Contain("@limit");
    }

    [Fact]
    public async Task A_red_verdict_is_described_but_not_run_until_run_anyway_is_pressed()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(
            state: DocumentListState.BlockedByVerdict,
            verdict: new SearchVerdict { Level = IndexVerdictLevel.Red, FilterLevel = IndexVerdictLevel.Red });

        var page = Render(context, "customer");

        page.FindAll(".ms-doc-table").Should().BeEmpty("the read was withheld");
        context.Data.Requests.Should().ContainSingle().Which.RunAnyway.Should().BeFalse();

        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")]);
        await page.Find(".ms-verdict-blocked .ms-btn").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        context.Data.Requests[^1].RunAnyway.Should().BeTrue();
        page.FindAll(".ms-doc-row").Should().ContainSingle();
    }

    [Fact]
    public void The_deleted_tri_state_is_offered_only_where_there_is_something_to_include()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents:
        [
            FakeDocuments.Collection("customer"),
            FakeDocuments.Collection("order", softDeleted: true),
        ]);
        context.Data.Page = FakeDocuments.Page();

        Render(context, "customer").FindAll(".ms-segmented").Should().ContainSingle("only the paging toggle");

        using var second = new DocumentsComponentContext();
        second.Data.Rail = context.Data.Rail;
        second.Data.Page = FakeDocuments.Page();

        Render(second, "order").FindAll(".ms-segmented").Should().HaveCount(2);
    }

    [Fact]
    public void The_column_chooser_offers_the_table_columns_and_the_json_keys_sampled_from_the_page()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page() with
        {
            JsonSuggestions = [new JsonPropertySuggestion("Name", 3), new JsonPropertySuggestion("Email", 1)],
        };

        var page = Render(context, "customer");

        page.TextOfAll(".ms-column-chooser-label").Should().Contain(["Id", "Last modified", "Name", "Email"]);
    }

    [Fact]
    public async Task Choosing_a_column_mirrors_it_into_the_url_and_remembers_it_in_the_browser()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page() with
        {
            JsonSuggestions = [new JsonPropertySuggestion("Name", 3)],
        };

        var page = Render(context, "customer");

        var checkbox = page.FindAll(".ms-column-chooser-option input")
            .First(x => x.ParentElement!.TextContent.Contains("Name", StringComparison.Ordinal));

        await checkbox.ChangeAsync(new ChangeEventArgs { Value = true });

        context.CurrentUri.Should().Contain("cols=");
        context.CurrentUri.Should().Contain("json%3AName");
        context.JSInterop.Invocations.Should().Contain(x => x.Identifier == "martenStudio.prefs.set");
    }

    [Fact]
    public async Task Sorting_by_a_column_puts_the_key_and_the_direction_in_the_url()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")]);

        var page = Render(context, "customer");

        await page.FindAll(".ms-doc-sort")[1].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        context.CurrentUri.Should().Contain("sort=meta%3ALastModified");
        context.CurrentUri.Should().Contain("dir=desc");
    }

    [Fact]
    public async Task Next_is_only_offered_when_there_is_another_page_and_it_carries_the_cursor()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")], hasMore: true);

        var page = Render(context, "customer");

        var next = page.FindAll(".ms-pager .ms-btn").First(x => x.TextContent.Trim() == "Next");
        next.HasAttribute("disabled").Should().BeFalse();

        await next.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        context.CurrentUri.Should().Contain("cursor=");
    }

    [Fact]
    public void The_pager_says_why_offset_paging_stops_rather_than_silently_returning_nothing()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")], hasMore: true);
        context.Navigate("studio/marten/documents/customer?paging=offset&page=500&size=50");

        var page = Render(context, "customer");

        page.Find(".ms-pager-note").TextContent.Should().Contain("Offset paging stops at");
    }

    /// <summary>The service reads 500 documents at most, so a page that stepped by the host's larger number would leave the ones between out.</summary>
    [Theory]
    [InlineData("?size=1000&paging=offset&page=2", 50)]
    [InlineData("?paging=offset&page=2", 1000)]
    public void A_numbered_page_steps_by_the_documents_a_page_holds(string query, int defaultPageSize)
    {
        using var context = new DocumentsComponentContext();
        context.Options.MaxPageSize = 1000;
        context.Options.DefaultPageSize = defaultPageSize;
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")], hasMore: true);
        context.Navigate("studio/marten/documents/customer" + query);

        Render(context, "customer");

        var request = context.Data.Requests[^1];
        request.PageSize.Should().Be(500);
        request.Offset.Should().Be(500);
    }

    [Fact]
    public async Task A_row_expands_into_a_compact_json_preview_and_never_needs_a_hover()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1", """{"Name":"Customer 01"}""")]);

        var page = Render(context, "customer");

        page.FindAll(".ms-doc-preview-row").Should().BeEmpty();

        await page.Find(".ms-doc-expander").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.Find(".ms-doc-preview-row").TextContent.Should().Contain("Customer 01");
    }

    [Fact]
    public async Task A_document_too_large_to_inline_says_so_instead_of_showing_an_empty_one()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1", json: null, size: 2_000_000)]);

        var page = Render(context, "customer");
        await page.Find(".ms-doc-expander").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.Find(".ms-doc-preview-empty").TextContent.Should().Contain("over the studio's inline budget");
    }

    [Fact]
    public void The_recent_pseudo_collection_lists_documents_of_every_type_with_their_colour()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Recent =
        [
            new RecentDocument("customer", "1", new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero), 200),
            new RecentDocument("order", "2", new DateTimeOffset(2026, 9, 14, 11, 0, 0, TimeSpan.Zero), 100),
        ];

        var page = Render(context, CollectionAliases.Recent);

        page.TextOfAll(".ms-doc-table tbody .ms-collection-alias").Should().Equal("customer", "order");
    }

    /// <summary>
    /// The <c>_recent</c> pseudo-collection is drawn as "Recently modified" wherever a visitor reads it (the rail's chip, the page's heading, the document's title and every tooltip and label): its key is only the address,
    /// which still ends in <c>_recent</c>.
    /// </summary>
    [Fact]
    public void The_recent_pseudo_collection_is_drawn_as_recently_modified_and_its_key_is_never_shown()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer")]);
        context.Data.Recent = [new RecentDocument("customer", "1", new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero), 200)];

        foreach (string alias in new[] { string.Empty, CollectionAliases.Recent })
        {
            var page = alias.Length == 0
                ? context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>()
                : Render(context, alias);

            page.TextOfAll(".ms-rail-group:nth-of-type(2) .ms-collection-alias").Should().Equal("Recently modified");
            page.Find(".ms-rail-group:nth-of-type(2) a.ms-rail-link, .ms-rail-group:nth-of-type(2) a").GetAttribute("href").Should().Contain("/_recent", "the address is unchanged");
            VisibleWordsOf(page).Should().NotContain(static x => x.Contains("_recent", StringComparison.OrdinalIgnoreCase), "no text, title or label says the key");
        }

        Render(context, CollectionAliases.Recent).Find("h1").TextContent.Should().Contain("Recently modified");
    }

    /// <summary>Every text node and every <c>title</c>, <c>aria-label</c> and <c>alt</c> of a rendered page: what a visitor, a tooltip or a screen reader says. An address is not a word.</summary>
    internal static List<string> VisibleWordsOf(AngleSharp.Dom.IElement root) =>
    [
        .. root.QuerySelectorAll("*").SelectMany(static e => e.ChildNodes.Where(static n => n.NodeType == AngleSharp.Dom.NodeType.Text).Select(static n => n.TextContent)),
        .. root.QuerySelectorAll("[title], [aria-label], [alt]").SelectMany(static e => new[] { e.GetAttribute("title"), e.GetAttribute("aria-label"), e.GetAttribute("alt") }.OfType<string>()),
    ];

    internal static List<string> VisibleWordsOf(Bunit.IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page) =>
        VisibleWordsOf(page.Find(".ms-doc-page"));

    /// <summary>
    /// UI-4 D1: one id of a conjoined collection lives under two tenants, and the recent list must draw both rows, each linking to its own tenant's document. The next test pins
    /// the rows' key.
    /// </summary>
    [Fact]
    public void The_recent_pseudo_collection_draws_one_id_under_two_tenants_as_two_rows_each_linking_to_its_tenant()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Recent =
        [
            new RecentDocument("customer", "shared", new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero), 200, "acme"),
            new RecentDocument("customer", "shared", new DateTimeOffset(2026, 9, 14, 11, 0, 0, TimeSpan.Zero), 200, "globex"),
            new RecentDocument("order", "plain", new DateTimeOffset(2026, 9, 14, 10, 0, 0, TimeSpan.Zero), 100),
        ];

        var page = Render(context, CollectionAliases.Recent);

        string[] links = [.. page.FindAll(".ms-doc-table tbody a.ms-doc-id").Select(static x => x.GetAttribute("href")!)];

        links.Should().HaveCount(3);
        links[0].Should().Contain("tenant=acme").And.Contain("id=shared");
        links[1].Should().Contain("tenant=globex").And.Contain("id=shared");
        links[2].Should().NotContain("tenant=");
        page.TextOfAll(".ms-doc-table thead th").Should().Equal("Collection", "Id", "Tenant", "Last modified");
        page.TextOfAll(".ms-doc-table tbody td.ms-recent-tenant").Should().Equal("acme", "globex", string.Empty);
        page.FindAll(".ms-doc-table tbody a.ms-doc-id").Select(static x => x.TextContent.Trim()).Should().Equal("shared", "shared", "plain");
    }

    /// <summary>
    /// The row's key is its whole identity: a redraw while the rows are on screen compares their keys, and with a key of collection and id alone two tenants' rows of
    /// one id threw "More than one sibling of element 'tr' has the same key value", which ended the circuit (REVIEW-203).
    /// </summary>
    [Fact]
    public void The_recent_list_redrawn_with_one_id_under_two_tenants_on_screen_keeps_both_rows()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Recent =
        [
            new RecentDocument("customer", "shared", new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero), 200, "acme"),
            new RecentDocument("customer", "shared", new DateTimeOffset(2026, 9, 14, 11, 0, 0, TimeSpan.Zero), 200, "globex"),
        ];

        var page = Render(context, CollectionAliases.Recent);
        page.TextOfAll(".ms-doc-table tbody td.ms-recent-tenant").Should().Equal("acme", "globex");

        page.Render();

        page.TextOfAll(".ms-doc-table tbody td.ms-recent-tenant").Should().Equal("acme", "globex");
    }

    /// <summary>UI-5 N1: rows with no tenant draw no tenant column at all.</summary>
    [Fact]
    public void The_recent_pseudo_collection_draws_no_tenant_column_when_no_row_has_a_tenant()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Recent = [new RecentDocument("customer", "1", new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero), 200)];

        var page = Render(context, CollectionAliases.Recent);

        page.TextOfAll(".ms-doc-table thead th").Should().Equal("Collection", "Id", "Last modified");
        page.FindAll(".ms-recent-tenant").Should().BeEmpty();
    }

    /// <summary>
    /// The <c>_recent</c> region draws the reason it has no rows, rather than an empty table.
    /// </summary>
    /// <remarks>
    /// "Nothing has been written lately" and "this read did not finish" are the same empty table without
    /// this, which is the studio being quietly wrong about the one thing the region exists to say. The
    /// markup for it shipped in <c>cbf5112</c> with nothing asserting it.
    /// </remarks>
    [Fact]
    public void The_recent_region_draws_its_notice_where_the_rows_would_be()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.RecentResult = RecentDocuments.Failed("42P01: relation \"mt_doc_customer\" does not exist");

        var page = Render(context, CollectionAliases.Recent);

        page.Find(".ms-doc-table .ms-table-empty").TextContent.Should()
            .Contain("does not exist")
            .And.NotContain("nothing to order by", "the generic empty text is for a store that keeps no timestamps");
    }

    /// <summary>
    /// A <c>_recent</c> read abandoned by <c>statement_timeout</c> says so, and names what would fix it.
    /// </summary>
    /// <remarks>
    /// <c>RecentDocuments.TooLarge(MartenStoreText.Instance)</c> is the <c>57014</c> answer: <c>TooLargeToScan</c> and the notice
    /// travel together, so the region reads as a bounded read that stopped rather than as an empty store.
    /// </remarks>
    [Fact]
    public void A_recent_read_that_ran_out_of_time_says_so_and_names_the_fix()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.RecentResult = RecentDocuments.TooLarge(MartenStoreText.Instance);

        context.Data.RecentResult.TooLargeToScan.Should()
            .BeTrue("this test is about the timeout branch and not about any other empty one");

        var page = Render(context, CollectionAliases.Recent);

        page.Find(".ms-doc-table .ms-table-empty").TextContent.Should()
            .Contain("Too large to scan")
            .And.Contain("IndexLastModified");
    }

    /// <summary>
    /// The list header's title says why the number beside it is the only one on offer.
    /// </summary>
    /// <remarks>
    /// Both branches, because they are different markup: an estimate the studio declined to improve on
    /// draws the number with a <c>~</c>, and a refusal with no number at all draws "unknown size". Each
    /// takes its title from <c>DocumentCount.Reason</c>, which is where the sentence lives so that the
    /// rail's badge and this header cannot drift.
    /// </remarks>
    [Fact]
    public void The_list_header_title_says_why_an_exact_count_was_declined()
    {
        using (var context = new DocumentsComponentContext())
        {
            context.Data.Rail = FakeDocuments.Rail();
            context.Data.Page = FakeDocuments.Page() with
            {
                Estimate = DocumentCount.RefusedAbove(DocumentCount.Estimate(5_000_000), 100_000, "MartenOptions.ExactCountThreshold"),
            };

            var page = Render(context, "customer");

            page.Find(".ms-page-header .ms-doc-subtitle").GetAttribute("title").Should()
                .Contain("Estimate only")
                .And.Contain("ExactCountThreshold");
        }

        using (var context = new DocumentsComponentContext())
        {
            context.Data.Rail = FakeDocuments.Rail();
            context.Data.Page = FakeDocuments.Page() with
            {
                Estimate = DocumentCount.RefusedExact(
                    DocumentCount.Unknown, 0, DocumentDataService.CrossTenantEstimateNote),
            };

            var page = Render(context, "customer");

            var header = page.Find(".ms-page-header .ms-doc-subtitle");

            header.TextContent.Trim().Should().Be("unknown size");
            header.GetAttribute("title").Should().Contain("conjoined-tenanted").And.Contain("exact count");
        }

        using (var context = new DocumentsComponentContext())
        {
            context.Data.Rail = FakeDocuments.Rail();
            context.Data.Page = FakeDocuments.Page() with
            {
                Estimate = DocumentCount.RefusedAbove(DocumentCount.Unknown, 100_000, "MartenOptions.ExactCountThreshold"),
            };

            var header = Render(context, "customer").Find(".ms-page-header .ms-doc-subtitle");

            header.TextContent.Trim().Should().Be("more than 100,000 documents", "no estimate stands beside the refusal, and the probe found that much");
            header.GetAttribute("title").Should().Be("An exact count is refused above 100,000 rows (MartenOptions.ExactCountThreshold).");
        }
    }

    [Fact]
    public void An_unregistered_collection_is_marked_read_only()
    {
        using var context = new DocumentsComponentContext();
        context.Data.Rail = FakeDocuments.Rail(discovered: [FakeDocuments.Collection("orphan", registered: false)]);
        context.Data.Page = FakeDocuments.Page();

        var page = Render(context, "orphan");

        page.Find(".ms-page-header .ms-badge-warning").TextContent.Trim().Should().Be("read-only");
    }

    private static IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> Render(
        DocumentsComponentContext context,
        string alias) =>
        context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(
            parameters => parameters.Add(x => x.Alias, alias));
}
