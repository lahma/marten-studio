using AngleSharp.Dom;

using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;
using Bunit;


using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using GraphModel = DataStudio.Database.Services.Relationships.RelationshipGraph;
using RelationshipsPage = DataStudio.Database.Components.Pages.Relationships.Relationships;
using DataStudio.Database.Services.Relationships;

namespace DataStudio.Marten.Tests.Relationships;

/// <summary>
/// The Relationships screen once tables take part in keys: the view switch, the schema chips, the cap,
/// the square table nodes and their links, the dashed NOT VALID key, the composite labels - and, in every
/// view, a table that lists exactly what the picture draws.
/// </summary>
/// <remarks>
/// <see cref="RelationshipsPageTests" /> is the other half, held unchanged: with no table in any key the
/// screen is exactly the one it always was.
/// </remarks>
public class RelationshipsTablesPageTests
{
    [Fact]
    public void Both_is_the_default_view_and_draws_document_types_and_tables()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement both = ViewButton(page, "Both");
        both.GetAttribute("aria-pressed").Should().Be("true");
        ViewButton(page, "Documents").GetAttribute("aria-pressed").Should().Be("false");

        page.FindAll(".ms-graph-svg .ms-graph-node:not(.ms-graph-node-table)").Should().HaveCount(2);
        page.FindAll(".ms-graph-svg .ms-graph-node-table").Should().HaveCount(6, "audit_log takes part in no key");
        page.FindAll(".ms-graph-svg .ms-graph-edge").Should().HaveCount(5);

        both.TextContent.Should().Contain("5", "the switch says how many keys each view draws");
        ViewButton(page, "Documents").TextContent.Should().Contain("1");
        ViewButton(page, "Tables").TextContent.Should().Contain("4");
    }

    [Fact]
    public void The_documents_view_draws_only_document_types_and_the_keys_between_them()
    {
        using var context = NewContext(out _);
        context.Navigate("studio/postgres/relationships?view=documents");

        var page = context.Render<RelationshipsPage>();

        ViewButton(page, "Documents").GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll(".ms-graph-svg .ms-graph-node-table").Should().BeEmpty();
        page.FindAll(".ms-graph-svg .ms-graph-edge").Should().ContainSingle();
        page.FindAll(".ms-graph-schemas").Should().BeEmpty("a schema chip filters tables, and this view draws none");
    }

    [Fact]
    public void The_tables_view_draws_keys_with_a_table_end_and_lists_the_tables_with_none()
    {
        using var context = NewContext(out _);
        context.Navigate("studio/postgres/relationships?view=tables");

        var page = context.Render<RelationshipsPage>();

        ViewButton(page, "Tables").GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll(".ms-graph-svg .ms-graph-edge").Should().HaveCount(4);
        page.FindAll(".ms-graph-svg .ms-graph-node:not(.ms-graph-node-table)").Should().ContainSingle(
            "customer is reached by customer_credit's key; order is reached by no key with a table end");

        IElement isolated = page.Find(".ms-graph-isolated");
        isolated.TextContent.Should().Contain("audit_log");
        isolated.QuerySelectorAll("a").Should().ContainSingle()
            .Which.GetAttribute("href").Should().StartWith("postgres/database/object?schema=legacy&name=audit_log");
    }

    [Fact]
    public async Task Choosing_a_view_redraws_and_puts_the_view_in_the_url()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        await ViewButton(page, "Tables").ClickAsync();

        ViewButton(page, "Tables").GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll(".ms-graph-svg .ms-graph-edge").Should().HaveCount(4);
        context.Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("view=tables");
    }

    [Fact]
    public async Task A_schema_chip_filters_the_table_nodes_and_says_which_is_chosen()
    {
        using var context = NewContext(out _);
        context.Navigate("studio/postgres/relationships?schema=quartz");

        var page = context.Render<RelationshipsPage>();

        page.FindAll(".ms-graph-svg .ms-graph-node-table .ms-graph-node-type").Select(static x => x.TextContent)
            .Should().OnlyContain(static x => x == "quartz");
        page.FindAll(".ms-graph-svg .ms-graph-node-table").Should().HaveCount(3);

        page.FindAll(".ms-graph-schema-chip").Single(static x => x.TextContent.Contains("quartz", StringComparison.Ordinal))
            .GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll(".ms-graph-schema-chip").Single(static x => x.TextContent.Contains("All schemas", StringComparison.Ordinal))
            .GetAttribute("aria-pressed").Should().Be("false");

        await page.FindAll(".ms-graph-schema-chip").Single(static x => x.TextContent.Contains("legacy", StringComparison.Ordinal)).ClickAsync();

        page.FindAll(".ms-graph-svg .ms-graph-node-table .ms-graph-node-type").Select(static x => x.TextContent)
            .Should().OnlyContain(static x => x == "legacy");
        context.Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("schema=legacy");
    }

    [Fact]
    public void Past_the_node_cap_the_diagram_is_replaced_and_the_table_still_lists_every_key()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);

        // One document type beside the chain, no key reaching it: what draws the view switch, so "or a view" names one.
        relationships.Graph = Chain(RelationshipViews.NodeCap + 10) with { Nodes = FakeRelationshipDataService.WithoutKeys().Nodes };

        var page = context.Render<RelationshipsPage>();

        page.FindAll("svg.ms-graph-svg").Should().BeEmpty();
        page.Find(".ms-graph-toomany").TextContent.Should().Contain(
            $"{RelationshipViews.NodeCap + 10} objects are too many to draw — pick a schema or a view");
        page.FindAll(".ms-graph-views").Should().ContainSingle();
        page.FindAll(".ms-graph-row").Should().HaveCount(RelationshipViews.NodeCap + 9);
    }

    /// <summary>
    /// UI-fix: with no document type there is no view switch - Documents would draw nothing, and Tables is Both - so past the
    /// cap the screen asks for a schema alone.
    /// </summary>
    [Fact]
    public void Past_the_node_cap_with_no_document_type_it_asks_for_a_schema_and_draws_no_view_switch()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = Chain(RelationshipViews.NodeCap + 10);

        var page = context.Render<RelationshipsPage>();

        page.Find(".ms-graph-toomany-title").TextContent.Should().Be(
            $"{RelationshipViews.NodeCap + 10} objects are too many to draw — pick a schema.");
        page.FindAll(".ms-graph-views").Should().BeEmpty();
        page.FindAll(".ms-graph-schema-chip").Should().NotBeEmpty();
        page.FindAll(".ms-graph-row").Should().HaveCount(RelationshipViews.NodeCap + 9);
    }

    [Fact]
    public void A_table_node_is_square_names_its_schema_and_links_to_object_detail_with_the_scope()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement node = page.FindAll(".ms-graph-svg .ms-graph-node-table")
            .Single(static x => x.QuerySelector(".ms-graph-node-alias")?.TextContent == "qrtz_triggers");

        node.QuerySelector(".ms-graph-node-box")!.GetAttribute("rx").Should().Be("0", "a table has square corners");
        node.QuerySelector(".ms-graph-node-type")!.TextContent.Should().Be("quartz", "the schema is the second line");

        string href = node.GetAttribute("href") ?? string.Empty;
        href.Should().StartWith("postgres/database/object?schema=quartz&name=qrtz_triggers");
        href.Should().Contain("store=default", "a pasted link has to reopen the same scope (D9)");

        page.FindAll(".ms-graph-svg .ms-graph-node:not(.ms-graph-node-table) .ms-graph-node-box")
            .Should().OnlyContain(static x => x.GetAttribute("rx") == "8", "a document type keeps its rounded corners");
    }

    [Fact]
    public void A_not_valid_key_is_drawn_dashed_and_the_legend_explains_only_what_is_drawn()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement edge = page.FindAll(".ms-graph-svg .ms-graph-edge-notvalid").Should().ContainSingle().Subject;
        edge.QuerySelector("title")!.TextContent.Should().Contain("NOT VALID");

        page.FindAll(".ms-graph-legend .ms-graph-legend-item").Should().HaveCount(3,
            "declared-and-enforced, table and NOT VALID are drawn; declared-only and physical-only are not");
        page.FindAll(".ms-graph-legend .ms-graph-edge-declared").Should().BeEmpty();
        page.FindAll(".ms-graph-legend .ms-graph-edge-notvalid").Should().ContainSingle();

        page.FindAll(".ms-graph-row").Single(static x => x.GetAttribute("data-edge")!.Contains("purchase_order_lines", StringComparison.Ordinal))
            .TextContent.Should().Contain("not valid");
    }

    [Fact]
    public void A_composite_key_is_labelled_by_what_tells_it_apart_and_lists_every_column()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement edge = page.FindAll(".ms-graph-svg .ms-graph-edge")
            .Single(static x => x.GetAttribute("data-edge")!.StartsWith("quartz.qrtz_triggers→quartz.qrtz_job_details", StringComparison.Ordinal));

        edge.QuerySelector(".ms-graph-edge-label")!.TextContent.Should().Be("job_name, job_group");
        edge.QuerySelector("title")!.TextContent.Should().Contain("sched_name, job_name, job_group",
            "the tooltip always lists every column");

        IElement row = page.FindAll(".ms-graph-row")
            .Single(x => x.GetAttribute("data-edge") == edge.GetAttribute("data-edge"));

        row.QuerySelector(".ms-graph-row-label")!.TextContent.Should().Be("job_name, job_group");
        row.QuerySelector(".ms-graph-row-columns")!.TextContent.Should().Contain("sched_name, job_name, job_group");

        page.FindAll(".ms-graph-svg .ms-graph-edge")
            .Single(static x => x.GetAttribute("data-edge")!.StartsWith("quartz.qrtz_simple_triggers", StringComparison.Ordinal))
            .QuerySelector(".ms-graph-edge-label")!.TextContent.Should().Contain("sched_name",
                "a detail table keyed by exactly its parent's key strips everything, and so shows everything");
    }

    [Theory]
    [InlineData("both")]
    [InlineData("marten/documents")]
    [InlineData("tables")]
    public void In_every_view_every_edge_drawn_is_a_row_in_the_table_and_the_other_way_round(string view)
    {
        using var context = NewContext(out _);
        context.Navigate("studio/postgres/relationships?view=" + view);

        var page = context.Render<RelationshipsPage>();

        List<string> drawn = [.. page.FindAll(".ms-graph-svg .ms-graph-edge").Select(static x => x.GetAttribute("data-edge") ?? string.Empty)];
        List<string> listed = [.. page.FindAll(".ms-graph-row").Select(static x => x.GetAttribute("data-edge") ?? string.Empty)];

        drawn.Should().NotBeEmpty();
        listed.Should().BeEquivalentTo(drawn, "the table is the accessible form of the picture and the only form below 900px");

        page.ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>
    /// The state of a key is a flat chip in the tone the state has (task mczr): declared-only and NOT VALID are warnings, physical-only is information in the code font, and
    /// an enforced key is the plain chip in the code font. The hook class it kept (<c>ms-badge-*</c>) says the same.
    /// </summary>
    [Fact]
    public void The_state_of_a_key_is_a_chip_in_the_tone_of_the_state()
    {
        using var context = NewContext(out _);
        context.Navigate("studio/postgres/relationships?view=both");

        var page = context.Render<RelationshipsPage>();

        List<IElement> badges = [.. page.FindAll(".ms-graph-row .ms-badge")];
        badges.Should().NotBeEmpty();
        foreach (IElement badge in badges)
        {
            badge.ClassList.Should().Contain(["ms-chip", "ms-chip-flat"]);
            string state = badge.TextContent.Trim();
            (string Tone, string Hook, bool Mono) expected = state switch
            {
                "declared" or "not valid" => ("warning", "ms-badge-warning", false),
                "physical" => ("info", "ms-badge-tenant", true),
                _ => ("", "ms-badge-subclass", true),
            };

            ChipTones.Of(badge).Should().Be(expected.Tone, state + " is drawn in its tone");
            badge.ClassList.Should().Contain(expected.Hook);
            badge.ClassList.Contains("ms-chip-mono").Should().Be(expected.Mono, state);
        }
    }

    [Fact]
    public void A_row_for_a_table_links_to_the_same_object_detail_as_its_node()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        List<string> fromPicture = [.. page.FindAll(".ms-graph-svg .ms-graph-node").Select(static x => x.GetAttribute("href") ?? string.Empty)];
        // The table's rows only: the Both view also lists the tables with no key as chips under the picture,
        // which link to object detail too and are, by definition, no node of it.
        List<string> fromTable = [.. page.FindAll(".ms-graph-table .ms-graph-row-link").Select(static x => x.GetAttribute("href") ?? string.Empty)];

        fromTable.Should().Contain(static x => x.StartsWith("postgres/database/object", StringComparison.Ordinal));
        fromTable.Should().BeSubsetOf(fromPicture);

        page.FindAll(".ms-graph-row").Single(static x => x.GetAttribute("data-edge")!.StartsWith("legacy.customer_credit", StringComparison.Ordinal))
            .TextContent.Should().Contain("Cascade", "the table says what a delete does, for every key");
    }

    [Fact]
    public void Keys_reaching_schemas_the_visitor_is_not_shown_are_counted_and_never_named()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        page.Find(".ms-graph-withheld").TextContent.Should().Contain(
            "1 foreign key connects what is shown here to a schema this studio does not show you");
    }

    [Fact]
    public void With_tables_but_no_key_the_empty_state_does_not_only_teach_the_marten_helper()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = new GraphModel(
            [FakeRelationshipDataService.WithTables().Nodes[0]],
            [],
            [],
            DateTimeOffset.UnixEpoch)
        {
            Tables = [FakeRelationshipDataService.Table("legacy", "audit_log")],
        };

        var page = context.Render<RelationshipsPage>();

        page.Find(".ms-empty-title").TextContent.Should().Contain("document types and tables");
        page.Find(".ms-empty-description").TextContent.Should().Contain("REFERENCES");
        page.FindAll(".ms-graph-views").Should().BeEmpty("no table takes part in a key, so there is nothing to switch between");
    }

    [Fact]
    public void A_graph_without_tables_because_the_gate_could_not_be_read_says_so()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.Sample() with
        {
            TablesUnavailable = "The catalog could not be read: 57014 canceling statement due to statement timeout",
        };

        var page = context.Render<RelationshipsPage>();

        page.FindAll(".ms-graph-views").Should().BeEmpty();
        page.Find(".ms-graph-withheld").TextContent.Should().Contain("Only document types are drawn").And.Contain("57014");
    }

    // ----------------------------------------------------------------------------------------------
    // UX-6: what has no key, the diagram's size, and what sits next to it
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("?schema=quartz")]
    [InlineData("?view=tables")]
    public void What_has_no_key_is_listed_as_chips_right_under_the_diagram_rather_than_drawn(string query)
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.WithTablesAndUnkeyedDocuments();
        context.Navigate("studio/postgres/relationships" + query);

        var page = context.Render<RelationshipsPage>();

        List<string> boxes = [.. page.FindAll(".ms-graph-svg .ms-graph-node:not(.ms-graph-node-table) .ms-graph-node-alias").Select(static x => x.TextContent)];
        boxes.Should().NotContain(["auditnote", "vehicle"], "a document type with no key is not a box with no arrow");

        IElement isolated = page.Find(".ms-graph-isolated");
        isolated.QuerySelector(".ms-section-title")!.TextContent.Should().Be("No foreign keys");
        List<string> links = [.. isolated.QuerySelectorAll("a").Select(static x => x.GetAttribute("href") ?? string.Empty)];
        links.Should().Contain(static x => x.StartsWith("marten/documents/auditnote", StringComparison.Ordinal));
        links.Should().Contain(static x => x.StartsWith("marten/documents/vehicle", StringComparison.Ordinal));
        bool auditLog = links.Exists(static x => x.StartsWith("postgres/database/object?schema=legacy&name=audit_log", StringComparison.Ordinal));
        auditLog.Should().Be(!query.Contains("quartz", StringComparison.Ordinal),
            "a table with no key is listed too - in the schema chosen, when one is");

        IElement diagramOrPanel = page.Find(".ms-graph, .ms-graph-toomany");
        diagramOrPanel.NextElementSibling!.ClassList.Should().Contain("ms-graph-isolated", "the chips are right under the picture, above the table, inside the one main content");
        diagramOrPanel.ParentElement!.HasAttribute("data-ms-main").Should().BeTrue("the marker holds the picture, the chips and the table, so below 900 px, where the picture is not drawn, it holds the table");
        diagramOrPanel.ParentElement.QuerySelector(".ms-graph-table-panel").Should().NotBeNull();
    }

    [Fact]
    public void The_documents_view_still_draws_every_document_type_and_lists_none()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.WithTablesAndUnkeyedDocuments();
        context.Navigate("studio/postgres/relationships?view=documents");

        var page = context.Render<RelationshipsPage>();

        page.FindAll(".ms-graph-svg .ms-graph-node-alias").Select(static x => x.TextContent)
            .Should().Contain(["auditnote", "vehicle"]);
        page.FindAll(".ms-graph-isolated").Should().BeEmpty();
    }

    [Fact]
    public void The_diagram_is_drawn_at_its_natural_size_in_a_labelled_scroll_region()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement frame = page.Find(".ms-graph");
        frame.ClassList.Should().Contain("ms-table-scroll", "the same edge cue and focus ring as every wide table (D25)");
        frame.GetAttribute("role").Should().Be("region");
        frame.GetAttribute("aria-label").Should().Be("Relationships diagram");
        frame.GetAttribute("tabindex").Should().Be("0", "a region only a mouse can scroll is a picture a keyboard cannot reach");

        IElement svg = frame.QuerySelector("svg.ms-graph-svg")!;
        svg.GetAttribute("width").Should().NotBeNullOrEmpty("the picture says its own size, and the stylesheet no longer shrinks it");
    }

    [Fact]
    public void The_legend_sits_next_to_the_diagram_it_describes_and_Refresh_is_one_of_the_headers_actions()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        page.Find(".ms-page-head-actions").QuerySelectorAll("button").Select(static x => x.TextContent.Trim())
            .Should().Equal(["Refresh", "About this page"], "Refresh is where it is on every other page (D55)");

        IElement bar = page.Find(".ms-graph-bar");
        bar.QuerySelector(".ms-graph-legend").Should().NotBeNull();
        bar.QuerySelector(".ms-graph-readat")!.TextContent.Should().StartWith("Read ");
        bar.QuerySelectorAll("button").Should().BeEmpty();
        bar.NextElementSibling!.HasAttribute("data-ms-main").Should().BeTrue("the diagram is the page's main content");
        bar.NextElementSibling!.FirstElementChild!.ClassList.Should().Contain("ms-graph", "the bar is the diagram's own top edge");
    }

    // ----------------------------------------------------------------------------------------------
    // Page anatomy (D55): the picture is the main content, and the page's explanations are its About
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_pages_explanations_are_its_about_and_stand_nowhere_else()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement about = page.Find("#ms-about-database-relationships");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");

        // The explanation is one paragraph of the About (the variant for a store with document types and tables), word for word.
        IElement paragraph = about.QuerySelectorAll("p.ms-schema-note").Should().ContainSingle().Subject;
        string text = string.Join(' ', paragraph.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        text.Should().StartWith("Every foreign key between this store's document types, as StoreOptions declares them and as");
        text.Should().Contain("and between them and the other tables of this database that you may see");
        text.Should().EndWith("estimates; nothing on this screen writes anything.");

        // And it is said nowhere else: any note outside the About is a line of its own (the empty state's, what the picture leaves out).
        page.FindAll(".ms-rel-page p.ms-schema-note").Where(static x => x.Closest(".ms-about") == null)
            .Should().OnlyContain(static x => !x.TextContent.Contains("nothing on this screen writes anything", StringComparison.Ordinal), "the page's explanation is not repeated");
    }

    [Fact]
    public void The_diagram_is_the_one_main_content_and_the_picker_stands_above_it()
    {
        using var context = NewContext(out _);

        var page = context.Render<RelationshipsPage>();

        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelector(".ms-graph").Should().NotBeNull();
        page.Find(".ms-graph-toolbar").CompareDocumentPosition(main).HasFlag(AngleSharp.Dom.DocumentPositions.Following).Should().BeTrue("the picker is above the picture");
    }

    [Fact]
    public void A_notice_about_a_partial_picture_is_a_visible_line_outside_the_about()
    {
        using var context = NewContext(out FakeRelationshipDataService relationships);
        relationships.Graph = FakeRelationshipDataService.Sample() with
        {
            TablesUnavailable = "The catalog could not be read: 57014 canceling statement due to statement timeout",
        };

        var page = context.Render<RelationshipsPage>();

        IElement notice = page.Find(".ms-graph-withheld");
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a partial result is said, one line, where the picture is");
    }

    private static IElement ViewButton(IRenderedComponent<RelationshipsPage> page, string label) =>
        page.FindAll(".ms-graph-views button").Single(x => x.TextContent.Trim().StartsWith(label, StringComparison.Ordinal));

    private static GraphModel Chain(int nodes)
    {
        List<RelationshipTableNode> tables = [];
        List<RelationshipEdge> edges = [];

        for (int i = 0; i < nodes; i++)
        {
            tables.Add(FakeRelationshipDataService.Table("wide", "t" + i.ToString("000", System.Globalization.CultureInfo.InvariantCulture)));
        }

        for (int i = 1; i < tables.Count; i++)
        {
            edges.Add(new RelationshipEdge(tables[i].Key, tables[i - 1].Key, "parent_id", null, false, true, "NoAction", "fk_" + i)
            {
                FromIsTable = true,
                ToIsTable = true,
            });
        }

        return new GraphModel([], edges, [], DateTimeOffset.UnixEpoch) { Tables = tables };
    }

    private static StudioComponentContext NewContext(out FakeRelationshipDataService relationships)
    {
        var fake = new FakeRelationshipDataService { Graph = FakeRelationshipDataService.WithTables() };
        var context = new StudioComponentContext(
            services => services.AddSingleton<IRelationshipDataService>(fake));

        context.WithStores("default");

        relationships = fake;
        return context;
    }
}
