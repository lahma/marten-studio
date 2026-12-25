using Bunit;

using DataStudio.StoreKit.Components.Pages;
using DataStudio.Marten.Tests.Database;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// 1.2-SCOPE-2 T12: the Tenants page reads nothing while it is prerendered and once when the circuit renders it, draws what the service
/// answers - the policy and 200-tenant sentences, the volumes' note, the paging - and links each row to the pages that show it.
/// </summary>
public class TenantsPageTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static async Task<(StudioComponentContext Context, FakeTenantOverviewService Data)> StartAsync(
        Func<StudioScope, TenantOverviewRequest, TenantOverview> answer,
        string query = "")
    {
        FakeTenantOverviewService data = new() { Answer = answer };
        StudioComponentContext context = new(services => services.AddSingleton<ITenantOverviewService>(data));
        await context.ReadyAsync();

        if (query.Length > 0)
        {
            context.Navigate("studio/marten/tenants" + query);
        }

        return (context, data);
    }

    [Fact]
    public async Task Nothing_is_read_while_prerendered_and_the_circuit_reads_once()
    {
        (StudioComponentContext context, FakeTenantOverviewService data) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext owned = context;

        string html = await DatabasePagePrerenderTests.StaticAsync<Tenants>(context);

        html.Should().Contain("Loading tenants");
        data.Asks.Should().BeEmpty("a prerender reads nothing");

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        data.Asks.Should().ContainSingle("the circuit's first render reads the page, once");
    }

    [Fact]
    public async Task The_rows_show_the_columns_the_service_gave_and_link_to_the_pages_that_show_them()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        string[] cells = [.. page.FindAll("tr.ms-table-row td").Take(7).Select(static x => string.Join(' ', x.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries)))];
        cells.Should().Equal("acme", "localhost.marten", "Shared tables", "~1,200", "~9,400", "~300", "#12");

        NumberHeadings.ShouldStandOverTheNumbers(page.Find("table"), "~Documents", "~Events", "~Streams");
        page.FindAll("tr.ms-table-row td")[4].GetAttribute("title").Should().Be("title");
        page.FindAll("th").Select(static x => x.TextContent.Trim()).Should().NotContain("Projections", "no row has a projections cell");

        string[] links = [.. page.FindAll("tr.ms-table-row .ms-tenants-open a").Select(static x => x.GetAttribute("href")!)];
        links.Should().Equal(
            "marten/documents?store=default&db=localhost.marten&tenant=acme",
            "marten/events/streams?store=default&db=localhost.marten&tenant=acme",
            "marten/events/feed?store=default&db=localhost.marten&tenant=acme",
            "marten/projections?store=default&db=localhost.marten&tenant=acme");
    }

    [Fact]
    public async Task Select_on_a_row_moves_the_scope_to_that_tenant()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext owned = context;
        context.Catalog.WithTenants("default", new TenantList(["acme"], false, TenantListSource.Configured));
        await context.State.RefreshAsync(Token);

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll(".ms-tenants-select").Should().ContainSingle());

        await page.Find(".ms-tenants-select").ClickAsync();

        page.WaitForAssertion(() => context.State.ActiveScope!.TenantId.Should().Be("acme"));
    }

    [Fact]
    public async Task Under_a_policy_the_one_sentence_is_said_and_never_the_more_than_two_hundred_one()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme", database: string.Empty, TenantPlacement.NotPlaced)],
            UnderPolicy = true,
            ListTruncated = true,
            IdsWithoutDatabases = true,
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        page.Find(".ms-tenants-policy").TextContent.Should().Be("These are the tenants you may address; there may be others. To open one that is not listed, choose Other… in the header's tenant box.");
        page.FindAll(".ms-tenants-truncated").Should().BeEmpty("a visitor a policy filters is not told whether discovery found more than 200 tenants");
        page.Find(".ms-tenants-unplaced").TextContent.Should().Be("KnownTenantIds names tenants without their databases; pick a database in the header to read one.");
        page.FindAll(".ms-tenants-open a").Should().BeEmpty("a tenant placed in no database has no page to open");
    }

    [Fact]
    public async Task A_database_that_is_not_one_tenants_alone_says_where_its_collections_that_are_not_tenanted_are_counted_and_only_when_the_service_says_so()
    {
        (StudioComponentContext said, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")], UntenantedNotCounted = true });
        (StudioComponentContext quiet, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext ownedSaid = said;
        await using StudioComponentContext ownedQuiet = quiet;

        IRenderedComponent<Tenants> saidPage = said.Render<Tenants>();
        IRenderedComponent<Tenants> quietPage = quiet.Render<Tenants>();
        saidPage.WaitForAssertion(() => saidPage.FindAll("tr.ms-table-row").Should().ContainSingle());
        quietPage.WaitForAssertion(() => quietPage.FindAll("tr.ms-table-row").Should().ContainSingle());

        saidPage.Find(".ms-tenants-untenanted-uncounted").TextContent
            .Should().Be("A tenant's row counts the collections that are not tenanted only where its database is that tenant's alone; the others are counted on their database's own pages.");
        quietPage.FindAll(".ms-tenants-untenanted-uncounted").Should().BeEmpty();
    }

    [Fact]
    public async Task A_store_whose_events_are_not_kept_per_tenant_says_why_the_event_columns_are_dashes_once_and_not_in_a_tooltip()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme"), FakeTenantOverviewService.Row("globex")],
            EventsNotPerTenant = true,
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().HaveCount(2));

        page.FindAll(".ms-tenants-events-shared").Should().ContainSingle()
            .Which.TextContent.Should().Be("Events are not stored per tenant in this store, so ~Events, ~Streams and Last event show — for every tenant.");
        page.FindAll(".ms-tenants-notes .ms-tenants-events-shared").Should().ContainSingle("it is in the notes above the table, as text");
    }

    /// <summary>UI-610 defect 8: Blazor drops the whitespace between the text node and the time, so the sequence and "31s ago" ran together as <c>#6131s ago</c>.</summary>
    [Fact]
    public async Task The_last_event_cell_separates_the_sequence_from_the_time_with_the_kits_separator()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme") with { LastEvent = new TenantCell("#6,131") { At = DateTimeOffset.UtcNow.AddSeconds(-31) } }],
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        // The text is exactly the sequence, a space, the separator, a space and the time: "#6,131 · 31s ago", as ProjectionRow's "v1 · 2 shards" reads.
        string cell = page.FindAll("tr.ms-table-row td")[6].TextContent.Trim();
        cell.Should().MatchRegex(@"^#6,131 · \d+s ago$");
    }

    [Fact]
    public async Task A_store_whose_events_are_kept_per_tenant_says_nothing_of_it()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        page.FindAll(".ms-tenants-events-shared").Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_policy_a_cut_list_says_it_is_cut_without_naming_which_count_cut_it()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme")],
            ListTruncated = true,
        });
        await using StudioComponentContext owned = context;

        // The header's own list is cut too, so it is a box: the typing sentence is true.
        context.Catalog.WithTenants("default", new TenantList(["acme"], IsTruncated: true, TenantListSource.Queried));
        await context.State.RefreshAsync(Token);

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        page.Find(".ms-tenants-truncated").TextContent.Should().Be("Not every tenant is listed: the list stops at 200 tenants and at the first 16 tables that hold rows per tenant. A tenant that is not listed can be chosen by typing its id.");
        page.FindAll(".ms-tenants-policy").Should().BeEmpty();
    }

    [Fact]
    public async Task Under_a_policy_the_notes_are_the_same_whether_discovery_found_few_tenants_or_was_cut_off()
    {
        (StudioComponentContext few, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")], UnderPolicy = true, ListTruncated = false });
        (StudioComponentContext many, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")], UnderPolicy = true, ListTruncated = true });
        await using StudioComponentContext ownedFew = few;
        await using StudioComponentContext ownedMany = many;

        IRenderedComponent<Tenants> fewPage = few.Render<Tenants>();
        IRenderedComponent<Tenants> manyPage = many.Render<Tenants>();
        fewPage.WaitForAssertion(() => fewPage.FindAll("tr.ms-table-row").Should().ContainSingle());
        manyPage.WaitForAssertion(() => manyPage.FindAll("tr.ms-table-row").Should().ContainSingle());

        manyPage.Find(".ms-tenants-notes").TextContent.Should().Be(fewPage.Find(".ms-tenants-notes").TextContent);
    }

    /// <summary>One line for each reason, as visible text above the table: it names its databases, unless it holds for every one on the page.</summary>
    [Fact]
    public async Task Each_reason_the_volumes_are_withheld_for_is_a_note_that_names_its_databases()
    {
        IReadOnlyList<TenantVolumesWithheld> withheld = [];
        (StudioComponentContext context, _) = await StartAsync((_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme", "db-a"), FakeTenantOverviewService.Row("globex", "db-b"), FakeTenantOverviewService.Row("initech", "db-c")],
            VolumesWithheld = withheld,
        });
        await using StudioComponentContext owned = context;

        (await NotesAsync([])).Should().BeEmpty("every database was read");
        (await NotesAsync([("db-a", "One."), ("db-b", "One."), ("db-c", "One.")])).Should().Equal("One.");
        (await NotesAsync([("db-a", null), ("db-b", "One."), ("db-c", "One.")])).Should().Equal("db-b, db-c: One.");
        (await NotesAsync([("db-a", "One."), ("db-b", "Two."), ("db-c", "One.")])).Should().Equal("db-a, db-c: One.", "db-b: Two.");

        async Task<string[]> NotesAsync(IReadOnlyList<(string DatabaseId, string? Reason)> databases)
        {
            withheld = TenantVolumesWithheld.Of(databases);
            IRenderedComponent<Tenants> page = context.Render<Tenants>();
            page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().HaveCount(3));

            return [.. page.FindAll(".ms-tenants-notes > p.ms-tenants-withheld").Select(static x => x.TextContent)];
        }
    }

    [Fact]
    public async Task A_store_that_keeps_no_tenants_says_so()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview { KeepsNoTenants = true });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Should().Contain("No document type is conjoined").And.Contain("neither is the event store"));
    }

    [Fact]
    public async Task A_refused_scope_is_the_not_authorized_frame()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => TenantOverview.Refused(TenantOverviewRefusal.StorePolicy, "no"));
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Should().Be("Not authorized"));
        page.FindAll("[data-ms-main]").Should().ContainSingle("the refusal component carries the one marker, and the page draws no second beside it").Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public async Task Paging_and_the_prefix_travel_in_the_address_and_the_pager_links_keep_both()
    {
        (StudioComponentContext context, FakeTenantOverviewService data) = await StartAsync(
            static (_, request) => new TenantOverview
            {
                Rows = [FakeTenantOverviewService.Row("t" + (request.Page ?? 0))],
                Page = request.Page ?? 0,
                HasNext = (request.Page ?? 0) < 2,
            },
            query: "?filter=t&page=2");
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        data.Asks.Should().ContainSingle().Which.Request.Should().BeEquivalentTo(new TenantOverviewRequest { Filter = "t", Page = 1 }, "the address is one-based, the request zero-based");
        page.Find(".ms-tenants-previous").GetAttribute("href").Should().Contain("filter=t").And.Contain("page=1");
        page.Find(".ms-tenants-next").GetAttribute("href").Should().Contain("filter=t").And.Contain("page=3");
    }

    [Fact]
    public async Task The_row_for_the_scopes_tenant_is_highlighted()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme"), FakeTenantOverviewService.Row("globex")],
        });
        await using StudioComponentContext owned = context;
        context.Catalog.WithTenants("default", new TenantList(["acme", "globex"], false, TenantListSource.Configured));
        await context.State.RefreshAsync(Token);
        await context.State.SetScopeAsync("default", "localhost.marten", "globex", Token);

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().HaveCount(2));

        page.FindAll("tr.ms-tenants-selected").Should().ContainSingle().Which.TextContent.Should().Contain("globex");
    }

    [Fact]
    public async Task A_failure_to_read_is_shown_with_a_retry_and_without_postgres_own_words()
    {
        (StudioComponentContext context, FakeTenantOverviewService data) = await StartAsync(static (_, _) => new TenantOverview());
        await using StudioComponentContext owned = context;
        data.Failure = new Npgsql.PostgresException("relation secret_schema.salaries does not exist", "ERROR", "ERROR", "42P01");

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.Find(".ms-error-alert").TextContent.Should().Contain("Postgres refused a read (42P01)").And.NotContain("secret_schema"));
    }

    [Fact]
    public async Task Each_row_has_a_key_so_a_tenant_in_two_databases_renders_twice()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme", "db-a"), FakeTenantOverviewService.Row("acme", "db-b")],
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().HaveCount(2));
    }

    private const string OffSentence = "Tenant discovery is off and the host listed no tenants (KnownTenantIds): there is nothing to list.";

    private const string NothingYetSentence = "No tenant has a row yet in the tables this store keeps per tenant: there is nothing to list.";

    private const string FailedSentence =
        "The tenants of this database could not be read: none of them is listed, and none can be chosen until the read succeeds. The application's log says why (event 9219).";

    /// <summary>
    /// #215 and D55: an empty list says why, as one visible line where the sentence has always stood - found by its own text and proved outside every fold, because
    /// finding the text alone would pass for a sentence inside a closed <c>details</c>.
    /// </summary>
    [Theory]
    [InlineData("off", OffSentence, "ms-tenants-unavailable")]
    [InlineData("nothing yet", NothingYetSentence, "ms-tenants-nothing-yet")]
    [InlineData("failed", FailedSentence, "ms-tenants-failed")]
    public async Task An_empty_list_says_exactly_one_of_three_sentences_and_says_it_where_it_is_seen(string state, string sentence, string cssClass)
    {
        (StudioComponentContext context, _) = await StartAsync((_, _) => new TenantOverview
        {
            ListUnavailable = state == "off",
            ListNothingYet = state == "nothing yet",
            ListFailed = state == "failed",
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("." + cssClass).Should().ContainSingle());
        AngleSharp.Dom.IElement notice = page.Find("." + cssClass);
        notice.TextContent.Trim().Should().Be(sentence);
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a notice is a visible line, never in a fold");

        string text = page.Find(".ms-page").TextContent;
        foreach (string other in new[] { OffSentence, NothingYetSentence, FailedSentence }.Where(x => x != sentence))
        {
            text.Should().NotContain(other, "the page shows exactly one of the three");
        }

        page.FindAll("tr.ms-table-row").Should().BeEmpty();
    }

    [Fact]
    public async Task A_list_with_tenants_says_none_of_the_three()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview { Rows = [FakeTenantOverviewService.Row("acme")] });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        page.FindAll(".ms-tenants-unavailable, .ms-tenants-nothing-yet, .ms-tenants-failed").Should().BeEmpty();
    }

    /// <summary>#215: a failed database beside a listed one - the notice stands above the table, as a visible line, and the table is still there.</summary>
    [Fact]
    public async Task A_failure_is_said_above_the_rows_other_databases_list_and_does_not_replace_them()
    {
        (StudioComponentContext context, _) = await StartAsync(static (_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("globex", "db-b")],
            ListFailed = true,
        });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        AngleSharp.Dom.IElement notice = page.Find(".ms-tenants-failed");
        notice.TextContent.Trim().Should().Be(FailedSentence);
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a notice is a visible line, never in a fold");
        (notice.CompareDocumentPosition(page.Find("table.ms-tenants-table")) & AngleSharp.Dom.DocumentPositions.Following).Should().Be(AngleSharp.Dom.DocumentPositions.Following, "the notice is above the table");
        page.FindAll(".ms-tenants-empty").Should().BeEmpty();
    }

    /// <summary>#215: Refresh reads from the source - the scope listings' refresh, which clears the discovery cache and reloads the page - not only the page's own reload, which would be handed the cached answer.</summary>
    [Fact]
    public async Task Refresh_clears_the_discovery_cache_through_the_scope_listings_refresh_and_reads_the_page_again()
    {
        (StudioComponentContext context, FakeTenantOverviewService data) = await StartAsync(static (_, _) => new TenantOverview { ListFailed = true });
        await using StudioComponentContext owned = context;

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => data.Asks.Should().ContainSingle());

        await page.Find("button.ms-tenants-refresh").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.WaitForAssertion(() => data.Asks.Should().HaveCount(2, "the page read again"));
        context.Catalog.InvalidateCount.Should().Be(1, "the catalog, and with it the discovery cache, was cleared first");
    }

    private const string CutSentence =
        "Not every tenant is listed: the list stops at 200 tenants and at the first 16 tables that hold rows per tenant.";

    private const string TypingSentence = " A tenant that is not listed can be chosen by typing its id.";

    /// <summary>
    /// The cut-list paragraph promises a box to type into only where the header has one: the selected database's own list is cut and nothing failed. The overview's own cut covers every
    /// database together, and a failed read leaves nothing to choose.
    /// </summary>
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    public async Task The_cut_list_paragraph_promises_typing_only_where_the_header_has_a_box(bool headerListCut, bool overviewCut, bool failed, bool typing)
    {
        (StudioComponentContext context, _) = await StartAsync((_, _) => new TenantOverview
        {
            Rows = [FakeTenantOverviewService.Row("acme")],
            ListTruncated = overviewCut || failed,
            ListFailed = failed,
        });
        await using StudioComponentContext owned = context;
        context.Catalog.WithTenants("default", new TenantList(["acme"], IsTruncated: headerListCut, TenantListSource.Queried));
        await context.State.RefreshAsync(Token);

        IRenderedComponent<Tenants> page = context.Render<Tenants>();

        page.WaitForAssertion(() => page.FindAll(".ms-tenants-truncated").Should().ContainSingle());
        string text = page.Find(".ms-tenants-truncated").TextContent;
        text.Should().StartWith(CutSentence);
        text.Contains(TypingSentence, StringComparison.Ordinal).Should().Be(typing);
        text.Should().Be(typing ? CutSentence + TypingSentence : CutSentence);
    }
}
