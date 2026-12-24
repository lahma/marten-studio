using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// What the database kit draws for an engine with packages, exceptions and a record of what uses what - and that the Postgres module, which has
/// none of them, draws neither: no Packages or Exceptions tab, no "Uses" tab, no badge or note where it has nothing to say.
/// </summary>
public class NamedObjectsAndUsesTests
{
    private static readonly DatabaseObjectOwnership Other = new(DatabaseObjectOwner.Other);

    private static DatabaseObjectList List(DatabaseObjectCategory category, params DatabaseObjectSummary[] items) =>
        new(new DatabaseObjectQuery(category), items, DatabaseOwnerCounts.None, false, 500, FakeDatabaseObjects.Access(), DatabaseRefusal.None, null);

    [Fact]
    public async Task A_package_is_its_name_its_parts_and_a_definition_read_when_its_row_is_opened()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.DatabaseObjects.Definition = new DatabaseObjectDefinition(
            new DatabaseObjectRef(DatabaseObjectKind.Package, "legacy", "billing"), "CREATE PACKAGE billing", null, DatabaseRefusal.None, null);

        IRenderedComponent<DatabaseNamedObjectsGrid> grid = context.Render<DatabaseNamedObjectsGrid>(parameters => parameters
            .Add(x => x.Model, (object) List(
                DatabaseObjectCategory.Packages,
                new DatabasePackageSummary("legacy", "billing", Other, "Charges.", true, true, true),
                new DatabasePackageSummary("legacy", "headers_only", Other, null, true, false, true))));

        grid.FindAll("thead th").Select(static x => x.TextContent.Trim()).Should().Contain(["Name", "Parts", "Comment"]).And.NotContain("Number");
        grid.FindAll("tbody tr").Should().HaveCount(2);
        grid.Find("tbody").TextContent.Should().Contain("header and body").And.Contain("header only").And.Contain("Charges.");
        context.DatabaseObjects.DefinitionsAsked.Should().BeEmpty("a definition is read only when its row is opened");

        await grid.Find("tbody tr button.ms-db-expander").ClickAsync(new());

        grid.WaitForAssertion(() => grid.Find(".ms-db-definition-row").TextContent.Should().Contain("CREATE PACKAGE billing"));
        context.DatabaseObjects.DefinitionsAsked.Should().Equal(new DatabaseObjectRef(DatabaseObjectKind.Package, "legacy", "billing"));
    }

    [Fact]
    public async Task An_exception_is_its_number_and_message_and_one_whose_definition_is_withheld_is_never_asked_for()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        IRenderedComponent<DatabaseNamedObjectsGrid> grid = context.Render<DatabaseNamedObjectsGrid>(parameters => parameters
            .Add(x => x.Model, (object) List(
                DatabaseObjectCategory.Exceptions,
                new DatabaseExceptionSummary("legacy", "no_stock", Other, null, true, 7, null, false),
                new DatabaseExceptionSummary("legacy", "over_limit", Other, null, true, 8, "Over the limit", true),
                new DatabaseExceptionSummary("legacy", "silent", Other, null, true, 9, null, true)))
            .Add(x => x.Exceptions, true));

        grid.FindAll("thead th").Select(static x => x.TextContent.Trim()).Should().Contain(["Number", "Message"]).And.NotContain("Parts");
        grid.FindAll("tbody tr td.ms-db-cell-type:nth-of-type(4)").Select(static x => x.TextContent.Trim())
            .Should().Equal(["message withheld", "Over the limit", "—"], "a message the gate kept does not read as a missing one");
        grid.Find("tbody tr .ms-db-none").GetAttribute("title").Should().StartWith("Its message is a definition");
        grid.Find("tbody tr").TextContent.Should().Contain("7");

        await grid.Find("tbody tr button.ms-db-expander").ClickAsync(new());

        grid.Find(".ms-db-definition-row .ms-db-refusal").TextContent.Should().NotBeEmpty();
        context.DatabaseObjects.DefinitionsAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task The_postgres_browser_has_no_packages_or_exceptions()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Navigate("studio/postgres/database?kind=packages");

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-relations").Should().NotBeEmpty("a kind the module does not list is its first one"));
        page.FindAll("nav a").Select(static x => x.TextContent).Should().NotContain(static x => x.Contains("Packages", StringComparison.Ordinal) || x.Contains("Exceptions", StringComparison.Ordinal));
        page.FindAll(".ms-db-named-objects").Should().BeEmpty();
    }

    [Fact]
    public async Task An_object_page_with_no_record_of_uses_has_no_tab_for_it_and_a_link_to_one_opens_the_default()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Navigate("studio/postgres/database/object?schema=legacy&name=orders&tab=uses");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-object-tabs a").Should().NotBeEmpty());
        page.FindAll(".ms-db-object-tabs a").Should().HaveCount(6).And.NotContain(static x => x.TextContent.Contains("Uses", StringComparison.Ordinal));
        page.Find(".ms-db-object-tabs a[aria-current=page]").TextContent.Should().NotContain("Uses");
        page.FindAll(".ms-db-uses").Should().BeEmpty();
        page.FindAll(".ms-db-object-notice").Should().BeEmpty();
    }

    [Fact]
    public async Task A_uses_tab_that_could_not_be_read_says_so_and_claims_nothing_about_either_list()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.DatabaseObjects.Detail = FakeDatabaseObjects.Detail("legacy", "orders") with
        {
            Uses = new DatabaseUses([], [], false, "It could not be read."),
        };
        context.Navigate("studio/postgres/database/object?schema=legacy&name=orders&tab=uses");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-object-tab").TextContent.Should().Contain("It could not be read."));
        page.Find(".ms-db-object-tabs a[aria-current=page]").TextContent.Trim().Should().Be("Uses", "there is no count of what was not read");
        page.FindAll("[data-uses]").Should().BeEmpty("an empty list would say that nothing uses it");
    }

    [Fact]
    public async Task The_uses_tab_links_each_object_to_where_it_is_shown_and_never_names_a_hidden_one()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.DatabaseObjects.Detail = FakeDatabaseObjects.Detail("legacy", "orders") with
        {
            Uses = new DatabaseUses(
                [],
                [
                    new(DatabaseObjectKind.View, "legacy", "v_orders", "total", null, null, true),
                    new(DatabaseObjectKind.Package, "legacy", "billing", "charge", "trigger orders_bill", null, true),
                    new(DatabaseObjectKind.Table, null, null, null, null, null, false),
                ],
                false),
        };
        context.Navigate("studio/postgres/database/object?schema=legacy&name=orders&tab=uses");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-uses").Should().NotBeEmpty());
        page.Find(".ms-db-object-tabs a[aria-current=page]").TextContent.Should().Contain("Uses").And.Contain("3");

        page.Find("[data-uses=uses]").TextContent.Should().Contain("It uses no other object");
        page.Find("[data-uses=uses]").QuerySelectorAll("table").Should().BeEmpty();

        var usedBy = page.Find("[data-uses=used-by]");
        usedBy.QuerySelectorAll("tbody tr").Should().HaveCount(3);
        usedBy.QuerySelectorAll("a").Select(static x => x.GetAttribute("href")).Should().SatisfyRespectively(
            view => view.Should().StartWith("postgres/database/object?schema=legacy&name=v_orders"),
            package => package.Should().StartWith("postgres/database?").And.Contain("kind=packages").And.Contain("q=billing"));
        usedBy.TextContent.Should().Contain("an object you cannot see").And.Contain("trigger orders_bill").And.Contain("total");
        usedBy.QuerySelectorAll("[role=region] table, .ms-table-scroll table").Should().NotBeEmpty("a wide table scrolls in its own region");
    }

    [Fact]
    public async Task An_engine_s_note_and_notice_are_on_the_object_page_and_an_inactive_index_is_not_called_invalid()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseObjectDetail detail = FakeDatabaseObjects.Detail("legacy", "orders");
        context.DatabaseObjects.Detail = detail with
        {
            Relation = detail.Relation! with
            {
                Storage = new RelationStorage(true, false, null, null, false)
                {
                    Note = new ColumnTypeNote("external", "Its rows are in a file."),
                    Notice = "Reading it runs a function.",
                },
            },
            Indexes = [new("orders_total_ix", "(total)", false, false, false, false, []) { Inactive = true, Notes = [new ColumnTypeNote("selectivity 0.5", "Per segment.")] }],
        };
        context.Navigate("studio/postgres/database/object?schema=legacy&name=orders&tab=keys");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-object-notice").Should().ContainSingle().Which.TextContent.Should().Be("Reading it runs a function."));
        page.Find(".ms-db-object-meta").TextContent.Should().Contain("external");

        var index = page.FindAll("tbody tr").First(static x => x.TextContent.Contains("orders_total_ix", StringComparison.Ordinal));
        index.TextContent.Should().Contain("inactive").And.Contain("selectivity 0.5").And.NotContain("invalid");
    }
}
