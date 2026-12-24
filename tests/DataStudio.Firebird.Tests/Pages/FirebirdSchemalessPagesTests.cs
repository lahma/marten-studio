using AngleSharp.Dom;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Components.Pages.Relationships;
using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Find;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>
/// Firebird 3 to 5 have no schemas, and the kit is given one (<see cref="FirebirdSettings.Schema" />) for its addresses and its records only: every kit page the module serves is rendered
/// over a database with an object of each kind, and none shows it - not in text, not in an attribute a visitor reads and not in what it copies.
/// </summary>
public class FirebirdSchemalessPagesTests
{
    private const string Schema = FirebirdSettings.Schema;

    private static async Task<FirebirdComponentContext> ContextAsync(bool viewer = false) =>
        await new FirebirdComponentContext(
            options =>
            {
                options.AddDataSource("orders", static _ => new CountingFirebirdDataSource("Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw"));
                options.Capabilities = viewer ? new FirebirdCapabilities() : new FirebirdCapabilities { BrowseDatabase = true, ViewDefinitions = true };
            },
            static services =>
            {
                services.AddSingleton<IDatabaseCatalogSource, SchemalessSamples.Catalog>();
                services.AddScoped<ITableRowService, SchemalessSamples.Rows>();
            }).ReadyAsync();

    [Theory]
    [InlineData("database", "TICKET")]
    [InlineData("database?schema=PUBLIC", "TICKET")]
    [InlineData("database?kind=views", "V_OPEN")]
    [InlineData("database?kind=functions", "F_TOTAL")]
    [InlineData("database?kind=triggers", "TR_TICKET")]
    [InlineData("database?kind=sequences", "GEN_TICKET")]
    [InlineData("database?kind=types", "D_STATE")]
    [InlineData("database?kind=packages", "PKG_A")]
    [InlineData("database?kind=exceptions", "EX_CLOSED")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=columns", "CUSTOMER_ID")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=rows", "CUSTOMER_ID")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=keys", "FK_TICKET_CUSTOMER")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=triggers", "TR_TICKET")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=relationships", "CUSTOMER")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=definition", "CREATE TABLE")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET&tab=uses", "V_OPEN")]
    [InlineData("database/object?schema=PUBLIC&name=V_OPEN&tab=definition", "CREATE VIEW")]
    [InlineData("database/object?schema=PUBLIC&name=MISSING", "There is no object 'MISSING' in this database.")]
    [InlineData("database/row?schema=PUBLIC&name=TICKET&key.ID=1", "NOTE")]
    [InlineData("relationships", "TICKET")]
    [InlineData("relationships?view=table", "CUSTOMER")]
    public async Task A_page_draws_its_objects_and_never_the_schema(string address, string drawn)
    {
        await using FirebirdComponentContext context = await ContextAsync();

        await NoSchemaAsync(context, address, drawn);
    }

    [Theory]
    [InlineData("database", "What is shown is the structure of this database's tables, views, routines and triggers.")]
    [InlineData("database/object?schema=PUBLIC&name=TICKET", "CUSTOMER_ID")]
    public async Task A_visitor_who_may_see_the_structure_alone_is_shown_no_schema_either(string address, string drawn)
    {
        await using FirebirdComponentContext context = await ContextAsync(viewer: true);

        await NoSchemaAsync(context, address, drawn);
    }

    /// <summary>What Firebird calls otherwise than the kit does: its one user type, its computed columns, and the rows it keeps no estimate of.</summary>
    [Fact]
    public async Task A_page_says_Firebirds_own_words_for_domains_computed_columns_and_rows()
    {
        await using FirebirdComponentContext context = await ContextAsync();

        context.Navigate("studio/firebird/database?kind=types");
        IRenderedComponent<DatabaseObjects> types = context.Render<DatabaseObjects>();
        await types.WaitForAssertionAsync(() => types.Markup.Should().Contain("D_STATE"), TimeSpan.FromSeconds(10));
        types.Find(".ms-db-kind-tabs").TextContent.Should().Contain("Domains").And.NotContain("Types");

        context.Navigate("studio/firebird/database");
        IRenderedComponent<DatabaseObjects> tables = context.Render<DatabaseObjects>();
        await tables.WaitForAssertionAsync(() => tables.Markup.Should().Contain("TICKET"), TimeSpan.FromSeconds(10));
        tables.Markup.Should().Contain("not counted").And.NotContain("analyzed");
        tables.FindAll("[title='Firebird keeps no estimate of a table&#x27;s rows. The rows page counts them.'], [title*='The rows page counts them.']")
            .Should().NotBeEmpty();

        context.Navigate("studio/firebird/database/object?schema=" + Schema + "&name=TICKET&tab=columns");
        IRenderedComponent<ObjectDetail> columns = context.Render<ObjectDetail>();
        await columns.WaitForAssertionAsync(() => columns.Markup.Should().Contain("CUSTOMER_ID"), TimeSpan.FromSeconds(10));
        columns.Markup.Should().Contain(">computed<").And.NotContain(">virtual<").And.NotContain("analyzed");
    }

    /// <summary>No sentence of a shared page names another engine, or calls a count an estimate where the server keeps none.</summary>
    [Fact]
    public async Task A_shared_page_speaks_of_Firebird_where_it_speaks_of_an_engine()
    {
        await using FirebirdComponentContext context = await ContextAsync();

        context.Navigate("studio/firebird/relationships");
        IRenderedComponent<Relationships> relationships = context.Render<Relationships>();
        await relationships.WaitForAssertionAsync(() => relationships.Find(".ms-about p").TextContent.Should().Contain(
            "Firebird keeps no estimate of a table's rows, so none is given here; nothing on this screen writes anything."), TimeSpan.FromSeconds(10));
        relationships.Find(".ms-about p").TextContent.Should().NotContain("estimates;");

        context.Render<SqlCellView>(parameters => parameters.Add(x => x.Kind, "timestamp").Add(x => x.Type, "TIMESTAMP").Add(x => x.Text, "2026-01-01 10:00:00").Add(x => x.Rich, true))
            .Find(".ms-row-notz").GetAttribute("title").Should().Be("timestamp without time zone: Firebird keeps no zone for it, so the studio converts nothing");
    }

    [Fact]
    public async Task Find_names_a_table_as_the_server_does()
    {
        await using FirebirdComponentContext context = await ContextAsync();
        RelationFindContributor find = context.Services.GetServices<IFindContributor>().OfType<RelationFindContributor>().Single();

        FindContribution found = await find.FindAsync(
            context.Services.GetRequiredService<StudioState>().ActiveScope!, FindQuery.Parse("TICKET"), Xunit.TestContext.Current.CancellationToken);

        FindHit hit = found.Hits.Should().ContainSingle().Which;
        hit.Title.Should().Be("TICKET");
        hit.Id.Should().Be("TICKET");
    }

    private static IRenderedComponent<IComponent> Render(FirebirdComponentContext context, string address) => address.Split('?')[0] switch
    {
        "database" => context.Render<DatabaseObjects>(),
        "database/object" => context.Render<ObjectDetail>(),
        "database/row" => context.Render<RowDetail>(),
        _ => context.Render<Relationships>(),
    };

    private static IReadOnlyList<IElement> Copies(IRenderedComponent<IComponent> page) =>
        [.. page.FindAll("button").Where(static x => x.HasAttribute("blazor:onclick") && (x.TextContent.Contains("Copy", StringComparison.Ordinal) || x.Closest("[id*='copy']") is not null))];

    private static async Task NoSchemaAsync(FirebirdComponentContext context, string address, string drawn)
    {
        context.Navigate("studio/firebird/" + address);
        IRenderedComponent<IComponent> page = Render(context, address);

        await page.WaitForAssertionAsync(() => page.Find("*").ParentElement!.TextContent.Should().Contain(drawn), TimeSpan.FromSeconds(10));

        // Every button that copies puts its text on the clipboard through the script: press each one that answers a click, then read what was handed to the script.
        int copies = Copies(page).Count;

        for (int index = 0; index < copies; index++)
        {
            await Copies(page)[index].ClickAsync(new());
        }

        IEnumerable<string> copied = context.JSInterop.Invocations
            .Where(static x => x.Identifier.Contains("copy", StringComparison.OrdinalIgnoreCase))
            .SelectMany(static x => x.Arguments.OfType<string>());

        copied.Should().NotContain(x => x.Contains(Schema, StringComparison.Ordinal));

        // An address holds the schema and is not read, nor are the keys a slot keeps in data-schema; every other word of the page is: its text and every attribute besides.
        IElement root = page.Find("*").ParentElement!;
        root.TextContent.Should().NotContain(Schema);

        string[] attributes = [.. root.QuerySelectorAll("*")
            .SelectMany(static x => x.Attributes.Where(static a => a.Name is not ("href" or "data-schema")).Select(a => x.LocalName + " " + a.Name + "=\"" + a.Value + "\""))
            .Where(static x => x.Contains(Schema, StringComparison.Ordinal))];

        attributes.Should().BeEmpty();
    }
}
