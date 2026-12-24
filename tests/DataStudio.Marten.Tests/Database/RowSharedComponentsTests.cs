using Bunit;

using DataStudio.Components.Shared;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using ReferencedByModel = DataStudio.Database.Services.Relationships.ReferencedBy;
using ReferencedByPanel = DataStudio.StoreKit.Components.Pages.Documents.ReferencedBy;
using DataStudio.Database.Components.Pages.Relationships;
using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services.Relationships;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// What the Rows tab took out of other screens and gave back: the cell, the Show SQL disclosure and the
/// pager, each still drawing exactly what its first home drew - and the links DB-5 moved: a neighbour on
/// the object page's Relationships tab, and "referenced by" a table on document detail.
/// </summary>
public class RowSharedComponentsTests
{
    [Fact]
    public void The_console_cell_is_unchanged_by_the_extraction()
    {
        using var context = new StudioComponentContext();

        context.Render<SqlCellView>(parameters => parameters.Add(x => x.Kind, "null"))
            .Markup.Should().Contain("<span class=\"ms-query-null\" title=\"SQL NULL\">NULL</span>");

        var json = context.Render<SqlCellView>(parameters => parameters.Add(x => x.Kind, "json").Add(x => x.Text, "{\"a\":1}"));
        json.Find("button.ms-chip.ms-query-json-chip").TextContent.Trim().Should().Be("{ … } 7 chars");

        var binary = context.Render<SqlCellView>(parameters => parameters.Add(x => x.Kind, "binary").Add(x => x.Text, "\\x7b7d (2 bytes)"));
        binary.Find(".ms-query-cell-text").TextContent.Should().Be("\\x7b7d (2 bytes)", "only the row grid sniffs bytes");

        var time = context.Render<SqlCellView>(parameters => parameters
            .Add(x => x.Kind, "timestamp")
            .Add(x => x.Type, "timestamp with time zone")
            .Add(x => x.Text, "2026-09-29T14:03:00.0000000Z"));
        time.Find(".ms-query-cell-text").TextContent.Should().Be("2026-09-29T14:03:00.0000000Z", "the console shows what Postgres sent");
    }

    [Fact]
    public void Show_SQL_draws_nothing_without_a_statement_and_never_a_value()
    {
        using var context = new StudioComponentContext();

        context.Render<SqlDisclosure>().Markup.Trim().Should().BeEmpty();

        var disclosure = context.Render<SqlDisclosure>(parameters => parameters
            .Add(x => x.Sql, "select 1 where a = @p1")
            .Add(x => x.ParameterNames, ["@p1"]));

        disclosure.Find("details.ms-sql-disclosure summary").TextContent.Should().Be("Show SQL");
        disclosure.Find("pre.ms-code-sql code").TextContent.Should().Be("select 1 where a = @p1");
        disclosure.Find(".ms-sql-parameters").TextContent.Should().Be("Parameters: @p1");
    }

    [Fact]
    public void The_pager_keeps_the_documents_list_s_defaults()
    {
        using var context = new StudioComponentContext();

        var pager = context.Render<KeysetPager>(parameters => parameters.Add(x => x.HasMore, true));

        pager.Find(".ms-pager").GetAttribute("aria-label").Should().Be("Document pages");
        pager.Find("#ms-pager-jump-input").GetAttribute("placeholder").Should().Be("Jump to id");

        var rows = context.Render<KeysetPager>(parameters => parameters
            .Add(x => x.AriaLabel, "Row pages")
            .Add(x => x.ShowJump, false)
            .Add(x => x.Busy, true)
            .Add(x => x.HasMore, true));

        rows.Find(".ms-pager").GetAttribute("aria-label").Should().Be("Row pages");
        rows.FindAll(".ms-pager-jump").Should().BeEmpty();
        rows.FindAll(".ms-pager button").Should().OnlyContain(static x => x.HasAttribute("disabled"), "nothing is pressed twice while a page is read");
    }

    [Theory]
    [InlineData(0, "no rows")]
    [InlineData(1, "1 row")]
    [InlineData(2, "2 rows")]
    public void The_pager_counts_one_row_as_one(int count, string text)
    {
        using var context = new StudioComponentContext();

        context.Render<KeysetPager>(parameters => parameters.Add(x => x.RowCount, count))
            .Find(".ms-pager-position").TextContent.Should().Be(text);
    }

    [Fact]
    public void The_offset_cap_is_said_in_no_engines_name()
    {
        using var context = new StudioComponentContext();

        context.Render<KeysetPager>(parameters => parameters.Add(x => x.OffsetPaging, true).Add(x => x.Page, 100).Add(x => x.PageSize, 100).Add(x => x.MaxOffset, 10_000))
            .Find(".ms-pager-note").TextContent.Should().Contain("the database is reading and discarding rows").And.NotContain("Postgres");
    }

    [Fact]
    public void A_neighbour_opens_on_its_own_relationships_tab()
    {
        var relationships = new FakeRelationshipDataService { Graph = FakeRelationshipDataService.WithTables() };
        using var context = new StudioComponentContext(services => services.AddSingleton<IRelationshipDataService>(relationships));
        context.WithStores("default");

        var tab = context.Render<NeighbourhoodGraph>(parameters => parameters
            .Add(x => x.Schema, "quartz")
            .Add(x => x.Name, "qrtz_triggers"));

        List<string> tableLinks = [.. tab.FindAll("a")
            .Select(static x => x.GetAttribute("href") ?? string.Empty)
            .Where(static x => x.StartsWith("postgres/database/object?", StringComparison.Ordinal))];

        tableLinks.Should().NotBeEmpty();
        tableLinks.Should().OnlyContain(static x => x.Contains("&tab=relationships", StringComparison.Ordinal),
            "hopping from neighbour to neighbour keeps the visitor on the Relationships tab");
    }

    [Fact]
    public void A_table_that_references_a_document_links_to_the_rows_it_counted()
    {
        using var context = new StudioComponentContext();

        ReferencedByEntry counted = new("legacy.customer_credit", "customer_id", null, RelationshipTableNode.SchemaHue("legacy"), 2, false, false, true)
        {
            Schema = "legacy",
            Table = "customer_credit",
            OnDelete = "Cascade",
            ChildFilter = "customer_id = 6f9619ff-8b86-d011-b42d-00cf4fc964ff",
        };

        var panel = context.Render<ReferencedByPanel>(parameters => parameters
            .Add(x => x.Model, (object?) new ReferencedByModel([counted]))
            .Add(x => x.DocumentId, "6f9619ff-8b86-d011-b42d-00cf4fc964ff"));

        string href = panel.Find(".ms-referenced-table .ms-referenced-link").GetAttribute("href")!;
        href.Should().StartWith("postgres/database/object?schema=legacy&name=customer_credit&tab=rows&q=customer_id%20%3D%206f9619ff");

        // Not counted - the gate said no - is its object page, where the Rows tab would only say no again.
        panel = context.Render<ReferencedByPanel>(parameters => parameters
            .Add(x => x.Model, (object?) new ReferencedByModel([counted with { NotCounted = "The gate is shut." }]))
            .Add(x => x.DocumentId, "6f9619ff-8b86-d011-b42d-00cf4fc964ff"));

        panel.Find(".ms-referenced-table .ms-referenced-link").GetAttribute("href").Should().Be("postgres/database/object?schema=legacy&name=customer_credit");
    }

    [Fact]
    public void A_foreign_key_read_that_was_cut_short_says_so_even_with_nothing_listed()
    {
        using var context = new StudioComponentContext();

        var panel = context.Render<ReferencedByPanel>(parameters => parameters
            .Add(x => x.Model, (object?) new ReferencedByModel([]) { Truncated = true })
            .Add(x => x.DocumentId, "6f9619ff-8b86-d011-b42d-00cf4fc964ff"));

        panel.Find(".ms-referenced-truncated").TextContent.Should().Be("More foreign keys point here than were read.");

        panel = context.Render<ReferencedByPanel>(parameters => parameters
            .Add(x => x.Model, (object?) new ReferencedByModel([]))
            .Add(x => x.DocumentId, "6f9619ff-8b86-d011-b42d-00cf4fc964ff"));

        panel.FindAll(".ms-referenced-truncated").Should().BeEmpty("a complete read says nothing about being complete");
    }
}
