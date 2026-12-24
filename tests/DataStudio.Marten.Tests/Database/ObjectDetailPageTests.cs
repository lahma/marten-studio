using AngleSharp.Dom;

using Bunit;

using DataStudio.Database.Services.Database;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DetailPage = DataStudio.Database.Components.Pages.Database.ObjectDetail;
using DataStudio.Services;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// Object detail over <see cref="FakeDatabaseObjects" />: Quartz's <c>qrtz_triggers</c> in full, a Marten
/// document table that must never get a row grid, a view with a definition, and the neutral panel for a
/// link to something that is not there or not visible.
/// </summary>
public class ObjectDetailPageTests
{
    [Fact]
    public void The_studios_router_reaches_the_page()
    {
        MartenSpine.Routes.Match("postgres/database/object")!.PageType.Should().Be<DetailPage>();
    }

    [Fact]
    public void The_header_names_the_relation_and_says_what_it_is()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.Find(".ms-page-head .ms-page-title").TextContent.Trim().Should().Be("qrtz_triggers");
        page.Find(".ms-db-object-meta .ms-copy-badge-value").TextContent.Trim().Should().Be("quartz.qrtz_triggers");
        page.Find(".ms-db-object-meta .ms-db-badge-kind").TextContent.Trim().Should().Be("table");
        page.Find(".ms-db-object-meta .ms-db-hint").TextContent.Trim().Should().Be("Quartz.NET");
        page.Find(".ms-db-object-meta").TextContent.Should().Contain("~1,204 rows");

        page.FindAll(".ms-db-breadcrumb a").Select(x => x.GetAttribute("href"))
            .Should().SatisfyRespectively(
                x => x.Should().StartWith("postgres/database?").And.Contain("store=default"),
                x => x.Should().StartWith("postgres/database?schema=quartz&kind=tables"));
    }

    /// <summary>UX3-POLISH: the comment is data of the object, not a notice: one line that may open, its whole text the line's own, so a long one never pushes the tabs down.</summary>
    [Fact]
    public void A_comment_is_one_line_that_may_open_with_its_whole_text_and_a_table_without_one_draws_no_line()
    {
        const string Comment = "The triggers of the scheduler, one row each, with the state the scheduler last left them in. Read it with the job details.";
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail plain = FakeDatabaseObjects.Detail("quartz", "qrtz_triggers");
        context.DatabaseObjects.Detail = plain with { Relation = plain.Relation! with { Comment = Comment } };

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        IElement line = page.Find(".ms-db-object-comment");
        line.TagName.Should().Be("DETAILS");
        line.ClassList.Should().Contain("ms-line-disclosure");
        line.HasAttribute("open").Should().BeFalse("closed, it is one line");
        line.QuerySelector(":scope > summary > .ms-line-disclosure-text")!.TextContent.Should().Be(Comment, "the whole comment is the line's content, cut by the stylesheet and whole once it is open");
        line.TextContent.Should().Be(Comment, "nothing else is said in it");
        line.Closest(".ms-about, [hidden], [popover]").Should().BeNull();

        using var quiet = DatabasePageData.Context();
        DatabasePageData.RenderObject(quiet, "quartz", "qrtz_triggers").FindAll(".ms-db-object-comment").Should().BeEmpty();
    }

    [Fact]
    public void A_browsable_table_opens_on_its_rows_and_the_slot_is_handed_the_relation()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        ActiveTab(page).Should().Be("Rows");

        IElement slot = page.Find(".ms-db-rows-slot");
        slot.GetAttribute("data-schema").Should().Be("quartz");
        slot.GetAttribute("data-name").Should().Be("qrtz_triggers");
        slot.TextContent.Should().Contain("sched_name, trigger_name, trigger_group");
    }

    [Fact]
    public void A_marten_document_table_has_no_row_grid_but_a_card_that_links_to_documents_with_the_scope()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "mt_doc_customer", "rows");

        page.FindAll(".ms-db-rows-slot").Should().BeEmpty("a document table's rows are never read raw");

        IElement card = page.Find(".ms-db-rows-card");
        card.TextContent.Should().Contain("Browsed in Documents, where tenancy, soft delete and the serializer apply");

        IElement link = card.QuerySelector("a.ms-btn-primary")!;
        link.GetAttribute("href").Should().StartWith("marten/documents/customer?").And.Contain("store=default").And.Contain("db=localhost.marten");
    }

    [Fact]
    public void A_table_whose_rows_may_not_be_read_opens_on_its_columns()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "mt_doc_customer");

        ActiveTab(page).Should().Be("Columns", "nobody should land on a refusal they did not ask for");
        page.FindAll(".ms-db-columns").Should().ContainSingle();
    }

    [Fact]
    public void An_event_table_s_rows_card_links_to_streams_the_feed_and_projections()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.EventSchema, "mt_events", "rows");

        List<string?> hrefs = [.. page.FindAll(".ms-db-rows-card a").Select(x => x.GetAttribute("href"))];

        hrefs.Should().HaveCount(3);
        hrefs[0].Should().StartWith("marten/events/streams");
        hrefs[1].Should().StartWith("marten/events/feed");
        hrefs[2].Should().StartWith("marten/projections");
        hrefs.Should().OnlyContain(x => x!.Contains("store=default", StringComparison.Ordinal));
    }

    [Fact]
    public void A_foreign_table_s_rows_card_says_why_and_names_no_option()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "remote_orders", "rows");

        IElement card = page.Find(".ms-db-rows-card");
        card.GetAttribute("data-refusal").Should().Be(nameof(DatabaseRefusal.ForeignTable));
        card.TextContent.Should().Contain("A foreign table is listed, never read");
    }

    [Fact]
    public void With_the_gate_shut_the_rows_card_names_the_option()
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail(FakeDatabaseObjects.StoreSchema, "host_settings");
        context.DatabaseObjects.Detail = detail with
        {
            Relation = detail.Relation! with
            {
                Rows = DatabaseRowAccess.Refused(DatabaseRefusal.CapabilityOff, DataStudio.Marten.Services.MartenText.Instance.BrowseCapabilityDenial),
            },
        };

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "host_settings", "rows");

        page.Find(".ms-db-rows-card").TextContent.Should().Contain("MartenOptions.Capabilities.BrowseDatabase");
    }

    [Fact]
    public void The_columns_tab_marks_the_key_and_links_each_foreign_key_to_its_parent()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "columns");

        List<IElement> rows = [.. page.FindAll(".ms-db-columns tbody tr")];
        rows.Should().HaveCount(8);

        rows.Where(x => x.QuerySelector(".ms-db-badge-key") is not null)
            .Select(x => x.QuerySelector(".ms-db-name")!.TextContent.Trim())
            .Should().Equal("sched_name", "trigger_name", "trigger_group");

        IElement jobName = rows.Single(x => x.QuerySelector(".ms-db-name")!.TextContent.Trim() == "job_name");
        IElement parent = jobName.QuerySelector("a.ms-db-fk-link")!;
        parent.TextContent.Trim().Should().Be("→ qrtz_job_details");
        parent.GetAttribute("href").Should().StartWith("postgres/database/object?schema=quartz&name=qrtz_job_details");

        rows.Single(x => x.QuerySelector(".ms-db-name")!.TextContent.Trim() == "next_fire_time")
            .TextContent.Should().Contain("bigint").And.Contain("null");
    }

    [Fact]
    public void The_keys_tab_shows_the_row_key_constraints_indexes_and_both_directions_of_foreign_key()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "keys");

        page.Find(".ms-db-rowkey").TextContent.Should().Contain("(sched_name, trigger_name, trigger_group)").And.Contain("primary key");

        page.Find(".ms-db-constraints").TextContent.Should().Contain("PRIMARY KEY (sched_name, trigger_name, trigger_group)");

        List<IElement> indexes = [.. page.FindAll(".ms-db-indexes tbody tr")];
        indexes.Should().HaveCount(2);
        indexes[0].QuerySelector(".ms-db-badge-key")!.TextContent.Trim().Should().Be("primary");
        indexes[1].TextContent.Should().Contain("CREATE INDEX idx_qrtz_t_next_fire_time");

        IElement outbound = page.Find(".ms-db-fks-out tbody tr");
        outbound.QuerySelector("a.ms-db-name")!.GetAttribute("href").Should().StartWith("postgres/database/object?schema=quartz&name=qrtz_job_details");
        outbound.TextContent.Should().Contain("sched_name, job_name, job_group").And.Contain("no action");

        IElement inbound = page.Find(".ms-db-fks-in tbody tr");
        inbound.QuerySelector("a.ms-db-name")!.TextContent.Trim().Should().Be("quartz.qrtz_simprop_triggers");
        inbound.QuerySelector(".ms-db-fk-action-strong")!.TextContent.Trim().Should().Be("cascade", "a cascade reaches rows somewhere else and is drawn so it is seen");
    }

    [Fact]
    public void A_foreign_key_into_a_table_you_cannot_see_is_said_to_be_out_of_view_and_never_named()
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail("quartz", "qrtz_triggers");
        context.DatabaseObjects.Detail = detail with
        {
            ForeignKeysOut =
            [
                new DatabaseForeignKeyInfo("fk_hidden", "quartz", "qrtz_triggers", ["job_name"], null, null, [], false, null, true, "no action", "no action"),
            ],
        };

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "keys");

        page.Find(".ms-db-fks-out tbody tr").TextContent.Should().Contain("not visible");
        page.FindAll(".ms-db-fks-out a").Should().BeEmpty();
    }

    [Fact]
    public void The_triggers_tab_lists_the_relation_s_triggers_without_repeating_the_table()
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail(FakeDatabaseObjects.Legacy, "orders");
        DatabaseTriggerSummary[] triggers =
        [
            .. FakeDatabaseObjects.Objects().OfType<DatabaseTriggerSummary>().Where(x => x.Table == "orders"),
        ];
        context.DatabaseObjects.Detail = detail with { Triggers = triggers };

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "orders", "triggers");

        page.FindAll(".ms-db-triggers thead th").Select(x => x.TextContent.Trim()).Should().NotContain("Table");
        page.FindAll(".ms-db-triggers tbody .ms-db-state").Select(x => x.TextContent.Trim()).Should().Equal("enabled", "disabled");
        page.ShouldPutEveryTableInALabelledScrollRegion();
    }

    [Fact]
    public void The_relationships_tab_draws_the_relation_s_neighbourhood_and_its_edge_table()
    {
        using var context = DatabasePageData.Context();
        context.RelationshipData.Graph = FakeRelationshipDataService.WithTables();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "relationships");

        IElement slot = page.Find(".ms-db-relationships");
        slot.GetAttribute("data-name").Should().Be("qrtz_triggers");

        // The neighbourhood graph is the tab: the relation emphasised, and every drawn edge listed beside the
        // picture, which is the form that survives a phone and a screen reader.
        slot.QuerySelectorAll(".ms-graph-svg .ms-graph-node-emphasis").Should().ContainSingle();
        List<string> drawn = [.. slot.QuerySelectorAll(".ms-graph-svg .ms-graph-edge").Select(static x => x.GetAttribute("data-edge") ?? string.Empty)];
        List<string> listed = [.. slot.QuerySelectorAll(".ms-graph-row").Select(static x => x.GetAttribute("data-edge") ?? string.Empty)];
        drawn.Should().NotBeEmpty().And.BeEquivalentTo(listed);

        // An image holds no controls, and the drawing's boxes are links: the drawing is a group (axe: nested-interactive).
        IElement drawing = slot.QuerySelector("svg.ms-graph-svg")!;
        drawing.GetAttribute("role").Should().Be("group");
        drawing.GetAttribute("aria-label").Should().NotBeNullOrWhiteSpace();
        drawing.QuerySelectorAll("a").Should().NotBeEmpty("the premise: the boxes are links");
    }

    [Fact]
    public void A_table_s_definition_tab_says_tables_have_none()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "definition");

        page.Find(".ms-db-definition-tab .ms-db-refusal").TextContent.Trim()
            .Should().Be("Tables have no stored definition; see Columns and Keys.");
        context.DatabaseObjects.DefinitionsAsked.Should().BeEmpty("there is nothing to ask for");
    }

    [Fact]
    public void A_view_s_definition_tab_reads_its_query_once_and_colours_it()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "order_totals", "definition");

        page.WaitForAssertion(() => page.Find(".ms-db-definition-tab .ms-sql").TextContent.Should().Contain("GROUP BY o.customer_id"));
        page.Find(".ms-about").TextContent.Should().Contain("A view keeps no rows: every read of it runs this query.", "the note about a stored definition is the page's About now, word for word");
        page.Find(".ms-db-definition-tab").TextContent.Should().NotContain("every read of it runs", "it is said once");
        context.DatabaseObjects.DefinitionsAsked.Should().ContainSingle()
            .Which.Should().Be(new DatabaseObjectRef(DatabaseObjectKind.View, FakeDatabaseObjects.Legacy, "order_totals"));
    }

    [Fact]
    public void The_header_leads_and_the_tab_is_the_main_content()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.Find(".ms-page-head .ms-page-title").TextContent.Trim().Should().Be("qrtz_triggers");
        page.Find(".ms-page-identity .ms-db-object-meta").Should().NotBeNull("the kind, the name, the owner and the facts are one identity line");
        page.FindAll(".ms-page-head-actions .ms-db-copy-menu-button").Should().ContainSingle();
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-db-object-tab");
        page.FindAll(".ms-db-object-tabs").Should().ContainSingle("the tabs stay above the main content, which is the active tab's");
        page.FindAll(".ms-about-toggle").Should().BeEmpty("a table with no stored definition has no explanation of its own");
    }

    [Fact]
    public void A_view_s_note_about_its_definition_is_the_pages_about_and_stays_word_for_word()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "order_totals", "definition");

        page.FindAll(".ms-about-toggle").Should().ContainSingle();
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue("it is closed until asked for");
        page.Find(".ms-about").TextContent.Should().Contain("A view keeps no rows: every read of it runs this query.");
        page.Find(".ms-about").Id.Should().Be("ms-about-database-object");
    }

    [Fact]
    public void The_definition_captions_are_the_about_of_the_definition_tab_only()
    {
        using var context = DatabasePageData.Context();

        foreach (string tab in new[] { "rows", "columns", "keys", "triggers" })
        {
            var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "order_totals", tab);

            page.FindAll(".ms-about, .ms-about-toggle").Should().BeEmpty($"the {tab} tab says nothing about a definition");
        }
    }

    [Fact]
    public void A_refused_rows_tab_keeps_its_notice_on_screen_inside_the_main_content()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "mt_doc_customer", "rows");

        IElement card = page.Find("[data-ms-main] .ms-db-rows-card");
        card.GetAttribute("role").Should().Be("note");
        card.TextContent.Should().Contain("Browsed in Documents, where tenancy, soft delete and the serializer apply");
    }

    [Fact]
    public void A_view_that_reads_a_hidden_table_says_so_without_naming_it()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "secret_view", "definition");

        page.WaitForAssertion(() => page.Find(".ms-db-dependencies").TextContent.Should().Contain("a relation you cannot see"));
    }

    /// <summary>
    /// DB-4 review F1: the Definition tab used to read a view's query by the view's kind alone, so opening the
    /// tab on a view whose query the gate withholds was a refused, audited read with a security Warning.
    /// </summary>
    [Theory]
    [InlineData(nameof(DatabaseRefusal.CapabilityOff))]
    [InlineData(nameof(DatabaseRefusal.HiddenDependency))]
    public void A_view_whose_query_is_withheld_says_why_and_never_asks_for_it(string why)
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail(FakeDatabaseObjects.Legacy, "order_totals");

        (DatabaseAccessState access, DatabaseRowAccess rows, string expected) = why == nameof(DatabaseRefusal.CapabilityOff)
            ? (FakeDatabaseObjects.Access(DatabaseRefusal.CapabilityOff),
                DatabaseRowAccess.Refused(DatabaseRefusal.CapabilityOff, DataStudio.Marten.Services.MartenText.Instance.BrowseCapabilityDenial),
                // The query is a definition, so what the tab says is the definitions' sentence, which names both ways in.
                DataStudio.Marten.Services.MartenText.Instance.DefinitionCapabilityDenial)
            : (FakeDatabaseObjects.Access(),
                DatabaseRowAccess.Refused(DatabaseRefusal.HiddenDependency, DataStudio.Marten.Services.MartenText.Instance.HiddenDependencyDenial),
                DataStudio.Marten.Services.MartenText.Instance.HiddenDependencyDenial);

        context.DatabaseObjects.Detail = detail with
        {
            Relation = detail.Relation! with { Rows = rows, DefinitionAvailable = false },
            Access = access,
        };

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "order_totals", "definition");

        page.Find(".ms-db-definition-tab .ms-db-refusal").TextContent.Trim().Should().Be(expected);
        page.FindAll(".ms-db-definition-tab .ms-sql").Should().BeEmpty();
        context.DatabaseObjects.DefinitionsAsked.Should().BeEmpty("the detail already said the query may not be shown");
    }

    [Fact]
    public async Task A_withheld_view_query_on_the_real_service_logs_no_warning_and_audits_nothing()
    {
        await using RealDefinitionService real = RealDefinitionService.Create();

        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail(FakeDatabaseObjects.Legacy, "order_totals");
        FakeDatabaseObjectService fake = new()
        {
            Detail = detail with
            {
                Relation = detail.Relation! with
                {
                    Schema = FakeDatabaseObjects.StoreSchema,
                    Rows = DatabaseRowAccess.Refused(DatabaseRefusal.CapabilityOff, DataStudio.Marten.Services.MartenText.Instance.BrowseCapabilityDenial),
                    DefinitionAvailable = false,
                },
                Access = FakeDatabaseObjects.Access(DatabaseRefusal.CapabilityOff),
            },
        };

        using var context = new StudioComponentContext(services => services.AddSingleton<IDatabaseObjectService>(real.Over(fake)));
        context.WithStores("default");

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "order_totals", "definition");

        page.Find(".ms-db-definition-tab .ms-db-refusal").TextContent.Trim().Should().Be(DataStudio.Marten.Services.MartenText.Instance.DefinitionCapabilityDenial);
        real.DefinitionsAsked.Should().Be(0);
        real.Logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Warning);
        real.Ring.GetLatest().Should().BeEmpty();

        // Anti-vacuity: the read the tab used to make is refused, audited and logged as a Warning.
        await real.Service.GetDefinitionAsync(
            context.State.ActiveScope!,
            new DatabaseObjectRef(DatabaseObjectKind.View, FakeDatabaseObjects.StoreSchema, "order_totals"),
            Xunit.TestContext.Current.CancellationToken);

        real.Logs.Entries.Should().Contain(static x => x.Level == LogLevel.Warning && x.EventId.Id == 9202);
        real.Ring.GetLatest().Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_trigger_on_the_triggers_tab_whose_definition_is_withheld_says_why_from_the_details_gate()
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail(FakeDatabaseObjects.StoreSchema, "host_settings");
        DatabaseTriggerSummary trigger = DatabaseObjectsPageTests.WithheldTrigger(FakeDatabaseObjects.StoreSchema, "host_settings", "host_settings_audit")
            with { FunctionSchema = FakeDatabaseObjects.StoreSchema, FunctionName = "audit" };

        context.DatabaseObjects.Detail = detail with
        {
            Triggers = [trigger],
            Access = FakeDatabaseObjects.Access(DatabaseRefusal.WritePolicy),
        };

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.StoreSchema, "host_settings", "triggers");

        await page.Find(".ms-db-triggers .ms-db-expander").ClickAsync(new MouseEventArgs());

        page.Find(".ms-db-triggers .ms-db-definition-row .ms-db-refusal").TextContent.Trim().Should().Be(
            DataStudio.Marten.Services.MartenText.Instance.DefinitionWritePolicyDenialFor("BrowseDatabase"),
            "the grid is handed the detail's own gate, which names the policy that said no, and the one capability it asked about");
        context.DatabaseObjects.DefinitionsAsked.Should().BeEmpty();
    }

    /// <summary>
    /// The Relationships tab has no count: its body is the relationship graph's neighbourhood, which the tab
    /// reads itself, and a number from this page's own catalog read disagreed with what it drew.
    /// </summary>
    [Fact]
    public void The_relationships_tab_carries_no_count_that_could_disagree_with_its_picture()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "keys");

        IElement relationships = page.FindAll(".ms-db-object-tabs a.ms-tab").Single(static x => x.TextContent.Trim() == "Relationships");
        relationships.QuerySelector(".ms-tab-count").Should().BeNull();

        page.FindAll(".ms-db-object-tabs a.ms-tab").Single(static x => x.TextContent.Trim().StartsWith("Keys", StringComparison.Ordinal))
            .QuerySelector(".ms-tab-count").Should().NotBeNull("the structure tabs still count what they list");
    }

    [Fact]
    public void Every_structure_tab_renders_from_the_fake_and_every_table_is_in_a_scroll_region()
    {
        using var context = DatabasePageData.Context();

        foreach (string tab in (string[])["columns", "keys"])
        {
            var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", tab);

            page.ShouldPutEveryTableInALabelledScrollRegion();

            page.FindAll("table.ms-table").SelectMany(static x => NumberHeadings.Of(x).Left).Should().BeEmpty("on the " + tab + " tab a number column's heading stands over its numbers");
        }
    }

    [Fact]
    public void The_tab_round_trips_through_the_url()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "keys");

        ActiveTab(page).Should().Be("Keys & indexes");

        foreach (IElement tab in page.FindAll(".ms-db-object-tabs a.ms-tab"))
        {
            string href = tab.GetAttribute("href")!;
            DatabaseRowLink link = DatabaseLinks.ReadRow(href);

            link.Schema.Should().Be("quartz");
            link.Name.Should().Be("qrtz_triggers");
            href.Should().Contain("store=default");

            DatabaseObjectTab? parsed = DatabaseLinks.ParseTab(Parameter(href, "tab"));
            parsed.Should().NotBeNull();
            tab.TextContent.Should().Contain(Label(parsed!.Value));
        }

        string columns = page.FindAll(".ms-db-object-tabs a.ms-tab").Single(x => x.TextContent.Contains("Columns", StringComparison.Ordinal)).GetAttribute("href")!;
        context.Navigate("studio/" + columns);

        page.WaitForAssertion(() => ActiveTab(page).Should().Be("Columns"));
        page.FindAll(".ms-db-columns").Should().ContainSingle();
    }

    [Fact]
    public void Open_in_query_is_offered_only_where_run_sql_is_on()
    {
        using var context = DatabasePageData.Context();

        var off = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        off.FindAll(".ms-page-head-actions a").Should().NotContain(x => x.TextContent.Trim() == "Open in Query");

        using var enabled = DatabasePageData.Context();
        enabled.WithAllCapabilities();

        var on = DatabasePageData.RenderObject(enabled, "quartz", "qrtz_triggers");

        IElement link = on.FindAll(".ms-page-head-actions a").Single(x => x.TextContent.Trim() == "Open in Query");
        string href = link.GetAttribute("href")!;

        href.Should().StartWith("postgres/query?mode=sql&sql=");
        Parameter(href, "sql").Should().Be("select * from \"quartz\".\"qrtz_triggers\" limit 100");
        href.Should().Contain("store=default");
    }

    [Fact]
    public void Open_in_query_is_not_offered_to_somebody_the_write_policy_refuses_run_sql()
    {
        using var context = DatabasePageData.Context();
        context.WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "Writers";
        context.AuthorizationService.Allow(static resource => resource.Capability != "RunSql");

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.FindAll(".ms-page-head-actions a").Should().NotContain(x => x.TextContent.Trim() == "Open in Query");
    }

    [Fact]
    public async Task The_copy_menu_copies_the_qualified_name_through_the_clipboard_helper()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.TextOfAll(".ms-db-copy-popover .ms-menu-item-label").Should().Equal("Copy qualified name", "Copy SELECT statement");
        page.Find(".ms-db-copy-menu-button").GetAttribute("popovertarget").Should().Be(page.Find(".ms-db-copy-popover").GetAttribute("id"));

        await page.FindAll(".ms-db-copy-popover .ms-menu-item")[0].ClickAsync(new MouseEventArgs());

        context.JSInterop.Invocations["martenStudio.clipboard.copyText"].Single()
            .Arguments[0].Should().Be("quartz.qrtz_triggers");

        await page.FindAll(".ms-db-copy-popover .ms-menu-item")[1].ClickAsync(new MouseEventArgs());

        context.JSInterop.Invocations["martenStudio.clipboard.copyText"][^1]
            .Arguments[0].Should().Be("select * from \"quartz\".\"qrtz_triggers\" limit 100");
    }

    [Fact]
    public void A_name_that_cannot_be_quoted_offers_no_select_to_copy_or_to_open()
    {
        using var context = DatabasePageData.Context();
        context.WithAllCapabilities();

        var page = DatabasePageData.RenderObject(context, FakeDatabaseObjects.Legacy, "bad\"name");

        page.TextOfAll(".ms-db-copy-popover .ms-menu-item-label").Should().Equal("Copy qualified name");
        page.FindAll(".ms-page-head-actions a").Should().NotContain(x => x.TextContent.Trim() == "Open in Query");
    }

    [Fact]
    public void A_relation_the_engine_does_not_read_says_why_and_is_not_offered_to_the_console()
    {
        using var context = DatabasePageData.Context();
        context.WithAllCapabilities();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail("quartz", "qrtz_triggers");
        context.DatabaseObjects.Detail = detail with
        {
            Relation = detail.Relation! with { Storage = new RelationStorage(true, false, null, null, false) { Notice = "Reading it would change the database." } },
        };

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.TextOfAll(".ms-db-object-notice").Should().Equal("Reading it would change the database.");
        page.FindAll(".ms-page-head-actions a").Should().NotContain(x => x.TextContent.Trim() == "Open in Query");
    }

    [Theory]
    [InlineData(false, "No indexes: every read of it reads every row.")]
    [InlineData(true, "A view has no indexes of its own: a read of it uses those of the tables it reads.")]
    public void What_has_no_index_is_said_for_a_table_and_for_a_view(bool view, string sentence)
    {
        using var context = DatabasePageData.Context();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail("quartz", "qrtz_triggers");
        context.DatabaseObjects.Detail = detail with
        {
            Indexes = [],
            Relation = view ? detail.Relation! with { Kind = DatabaseObjectKind.View } : detail.Relation,
        };

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers", "keys");

        page.WaitForAssertion(() => page.Find(".ms-db-object-tab").TextContent.Should().Contain(sentence).And.NotContain("sequential scan"));
    }

    [Fact]
    public void A_link_to_something_that_is_not_there_is_a_neutral_panel()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "no_such_table");

        IElement panel = page.Find(".ms-db-not-found");
        panel.TextContent.Should().Contain(DatabaseObjectAssembler.NotFound("quartz", "no_such_table", MartenText.Instance));
        page.Find(".ms-page-head h1.ms-page-title").TextContent.Should().Be("Table or view", "a page has a heading, and never the name that was not found");
        page.FindAll(".ms-db-object-tabs").Should().BeEmpty();
    }

    [Fact]
    public void A_link_outside_the_gate_gets_the_same_neutral_panel_and_leaks_nothing()
    {
        using var context = DatabasePageData.Context();
        string sentence = DatabaseGate.SchemaDenial("secret", ["quartz", "legacy"], DataStudio.Marten.Services.MartenText.Instance, DataStudio.Postgres.Services.Database.PostgresEngine.ForRole().IsSystemSchema);
        context.DatabaseObjects.Detail = DatabaseObjectDetail.Unavailable(DatabaseRefusal.SchemaNotBrowsable, sentence);

        var page = DatabasePageData.RenderObject(context, "secret", "payroll");

        page.Find(".ms-db-not-found").TextContent.Should().Contain(sentence);
        page.Find(".ms-page-head h1.ms-page-title").TextContent.Should().Be("Table or view");
        page.Find(".ms-page-head").TextContent.Should().NotContain("secret").And.NotContain("payroll");
        page.FindAll(".ms-db-object-tabs, .ms-db-columns").Should().BeEmpty();
        page.Find(".ms-db-rail").TextContent.Should().NotContain("secret", "the rail lists what the visitor may see, not what the link named");
    }

    /// <summary>
    /// UX-6, U2: a viewer's refused page said "No such table or view" above a sentence naming the policy that
    /// refused it - the object exists, so the heading misled, and "not for you" would confirm that it does
    /// (D27). One heading fits both, above the service's own sentence.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("policy")]
    [InlineData("withheld schema")]
    public void The_neutral_panel_s_heading_fits_both_not_there_and_not_shown(string why)
    {
        using var context = DatabasePageData.Context();
        (string schema, string name) = why switch
        {
            "missing" => ("quartz", "no_such_table"),
            "withheld schema" => ("secret", "payroll"),
            _ => ("quartz", "qrtz_triggers"),
        };

        context.DatabaseObjects.Detail = why switch
        {
            "policy" => DatabaseObjectDetail.Unavailable(DatabaseRefusal.WritePolicy, "Your account may not browse the database here."),
            "withheld schema" => DatabaseObjectDetail.Unavailable(DatabaseRefusal.SchemaNotBrowsable, DatabaseGate.SchemaDenial("secret", ["quartz", "legacy"], DataStudio.Marten.Services.MartenText.Instance, DataStudio.Postgres.Services.Database.PostgresEngine.ForRole().IsSystemSchema)),
            _ => null,
        };

        var page = DatabasePageData.RenderObject(context, schema, name);

        IElement panel = page.Find(".ms-db-not-found");
        panel.QuerySelector(".ms-empty-title")!.TextContent.Should().Be("Not available here");
        panel.TextContent.Should().NotContain("No such", "the heading says neither that it is missing nor that it is there");
        page.Find(".ms-page-head h1.ms-page-title").TextContent.Should().Be("Table or view", "every page has its main heading, and it never repeats a name that was not found");

        IElement back = panel.QuerySelector("a.ms-db-back-link")!;
        back.TextContent.Should().Be("Back to the database browser");
        back.GetAttribute("href").Should().StartWith("postgres/database").And.Contain("store=default");
    }

    /// <summary>
    /// UX-7: under a policy's refusal the neutral panel adds that the store's own structure is still shown - so a
    /// visitor just told their account may not browse the database knows why some tables are listed at all -
    /// and under nothing else: a capability or <c>ReadOnly</c> refusal is the whole studio's, and a missing or
    /// withheld object gets no hint that anything is there.
    /// </summary>
    [Theory]
    [InlineData(nameof(DatabaseRefusal.WritePolicy), true)]
    [InlineData(nameof(DatabaseRefusal.StorePolicy), true)]
    [InlineData(nameof(DatabaseRefusal.CapabilityOff), false)]
    [InlineData(nameof(DatabaseRefusal.SchemaNotBrowsable), false)]
    [InlineData(nameof(DatabaseRefusal.NotFound), false)]
    public void A_policy_refusal_says_the_stores_own_structure_is_still_shown(string refusalName, bool said)
    {
        DatabaseRefusal refusal = Enum.Parse<DatabaseRefusal>(refusalName);

        using var context = DatabasePageData.Context();
        context.DatabaseObjects.Detail = DatabaseObjectDetail.Unavailable(refusal, "The service's own sentence.");

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        IElement panel = page.Find(".ms-db-not-found");
        panel.TextContent.Should().Contain("The service's own sentence.");

        if (said)
        {
            panel.QuerySelector(".ms-db-still-shown")!.TextContent.Should()
                .Contain("structure of this store's own schemas").And.Contain("still shown");
        }
        else
        {
            panel.QuerySelectorAll(".ms-db-still-shown").Should().BeEmpty();
        }
    }

    [Fact]
    public void The_breadcrumb_names_a_schema_the_visitor_may_see_even_when_the_object_is_not_there()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "no_such_table");

        page.FindAll(".ms-db-breadcrumb a").Select(static x => x.TextContent.Trim()).Should().Equal("Database", "quartz");
    }

    [Fact]
    public void The_breadcrumb_never_names_a_schema_the_visitor_may_not_see()
    {
        using var context = DatabasePageData.Context();
        context.DatabaseObjects.Detail = DatabaseObjectDetail.Unavailable(
            DatabaseRefusal.SchemaNotBrowsable, DatabaseGate.SchemaDenial("secret", ["quartz", "legacy"], DataStudio.Marten.Services.MartenText.Instance, DataStudio.Postgres.Services.Database.PostgresEngine.ForRole().IsSystemSchema));

        var page = DatabasePageData.RenderObject(context, "secret", "payroll");

        page.FindAll(".ms-db-breadcrumb a").Select(static x => x.TextContent.Trim()).Should().Equal("Database");
        page.Find(".ms-db-breadcrumb").TextContent.Should().NotContain("secret");
    }

    [Fact]
    public void The_rail_stays_with_the_schema_s_tables_and_marks_this_one_and_starts_closed_on_a_phone()
    {
        using var context = DatabasePageData.Context();

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        IElement active = page.Find(".ms-db-rail-tables .ms-rail-link-active");
        active.TextContent.Should().Contain("qrtz_triggers");
        active.GetAttribute("aria-current").Should().Be("page");
        page.FindAll(".ms-db-rail-tables .ms-db-rail-name").Should().HaveCount(3);

        page.Find("details.ms-db-rail-collapse").HasAttribute("open").Should().BeFalse("an object is picked, so a phone opens on it");
        page.Find(".ms-db-rail-summary").TextContent.Trim().Should().Be("quartz · 3 tables");
    }

    [Fact]
    public async Task A_scope_change_reads_the_object_again_for_the_new_scope()
    {
        using var context = DatabasePageData.Context();
        context.Catalog.WithStore("second", "Second", databaseIdentities: "localhost.marten");

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");
        int asked = context.DatabaseObjects.ObjectsAsked.Count;

        await page.InvokeAsync(() => context.State.SetScopeAsync("second", null, null));

        page.WaitForAssertion(() => context.DatabaseObjects.ObjectsAsked.Count.Should().BeGreaterThan(asked));
        context.DatabaseObjects.LastScope!.StoreKey.Should().Be("second");
    }

    [Fact]
    public async Task A_failed_read_is_an_error_with_a_retry()
    {
        using var context = DatabasePageData.Context();
        context.DatabaseObjects.Failure = new InvalidOperationException("the catalog went away");

        var page = DatabasePageData.RenderObject(context, "quartz", "qrtz_triggers");

        page.Find(".ms-error-alert").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why");

        context.DatabaseObjects.Failure = null;
        await page.Find(".ms-error-alert button").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-page-head").Should().ContainSingle());
    }

    private static string ActiveTab(IRenderedComponent<DetailPage> page) =>
        page.Find(".ms-db-object-tabs a[aria-current=page]").ChildNodes.OfType<IText>().First().TextContent.Trim();

    private static string Label(DatabaseObjectTab tab) => tab switch
    {
        DatabaseObjectTab.Rows => "Rows",
        DatabaseObjectTab.Keys => "Keys & indexes",
        DatabaseObjectTab.Triggers => "Triggers",
        DatabaseObjectTab.Relationships => "Relationships",
        DatabaseObjectTab.Definition => "Definition",
        _ => "Columns",
    };

    private static string? Parameter(string url, string name)
    {
        int start = url.IndexOf('?', StringComparison.Ordinal);
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> query =
            Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url[start..]);

        return query.TryGetValue(name, out Microsoft.Extensions.Primitives.StringValues value) ? value.ToString() : null;
    }
}
