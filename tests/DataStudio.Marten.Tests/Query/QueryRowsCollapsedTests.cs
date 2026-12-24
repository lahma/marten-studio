using Bunit;
using DataStudio.Marten.Tests.Json;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Components.Pages.Query;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Components;


using QueryPage = DataStudio.Marten.Components.Pages.Query.Query;

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// UX3-JSON-PREVIEW: the where mode's and LINQ mode's rows start collapsed - one line each, the document's preview and its key count -
/// and a row expands in place.
/// </summary>
public class QueryRowsCollapsedTests
{
    private const string Document = """{"Name":"Alice","Age":31,"Address":{"City":"Helsinki"}}""";

    private sealed class Services(FakeQueryService queries, FakeLinqQueryService linq) : IServiceProvider
    {
        public object? GetService(Type requested) =>
            requested == typeof(IQueryService) || requested == typeof(DataStudio.Postgres.Services.Sources.ISqlConsoleService) || requested == typeof(IDatabaseConsoleService)
                ? queries
                : requested == typeof(ILinqQueryService) ? linq : null;
    }

    private static StudioComponentContext CreateContext(FakeQueryService queries, FakeLinqQueryService linq)
    {
        var context = new StudioComponentContext();
        context.WithStores("default");
        context.Options.Capabilities.RunLinqQueries = true;
        context.Services.AddFallbackServiceProvider(new Services(queries, linq));
        return context;
    }

    [Fact]
    public async Task Where_mode_draws_one_collapsed_row_per_document_and_a_row_expands_on_its_toggle()
    {
        var queries = new FakeQueryService().WithType("person");
        queries.MartenResult = new MartenQueryResult(
            "person",
            [new MartenQueryRow("1", Document), new MartenQueryRow("2", Document)],
            "select d.id, d.data::text from studio.mt_doc_person as d limit @limit",
            ["@limit = 50"],
            TimeSpan.FromMilliseconds(4),
            50,
            false,
            null,
            ExplainResult.Unavailable("No plan."));
        using var context = CreateContext(queries, new FakeLinqQueryService().WithType("person"));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-where").ChangeAsync("where data ->> 'Name' = 'Alice'");
        await page.Find(".ms-query-run").ClickAsync();

        var rows = page.FindAll(".ms-query-row-document [role=treeitem]");
        rows.Should().HaveCount(2, "each document is one collapsed row");
        rows[0].GetAttribute("aria-expanded").Should().Be("false");
        rows[0].QuerySelector(".ms-json-peek")!.PeekText().Should().Be("""{ Name: "Alice", Age: 31, Address: {…} }""");
        rows[0].QuerySelector(".ms-json-count")!.TextContent.Trim().Should().Be("3 properties");

        await rows[0].QuerySelector(".ms-json-toggle")!.ClickAsync();

        page.FindAll(".ms-query-row-document [role=treeitem]").Should().HaveCount(2 - 1 + 4, "the first document expands in place: its root and three members");
        page.FindAll(".ms-query-row-document [role=treeitem]")[0].GetAttribute("aria-expanded").Should().Be("true");
    }

    [Fact]
    public async Task Linq_mode_draws_one_collapsed_row_per_document_and_a_row_expands_on_its_toggle()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = new LinqQueryResult(
            "order",
            [new LinqQueryRow("1", Document), new LinqQueryRow("2", Document)],
            HasMore: false,
            Offset: 0,
            PageSize: 25,
            Sql: "select d.id, d.data from public.mt_doc_order as d",
            Parameters: [],
            Duration: TimeSpan.FromMilliseconds(4));
        using var context = CreateContext(new FakeQueryService(), linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        var rows = panel.FindAll(".ms-query-row-document [role=treeitem]");
        rows.Should().HaveCount(2);
        rows[0].GetAttribute("aria-expanded").Should().Be("false");
        rows[0].QuerySelector(".ms-json-peek")!.PeekText().Should().Be("""{ Name: "Alice", Age: 31, Address: {…} }""");

        await rows[0].QuerySelector(".ms-json-toggle")!.ClickAsync();

        panel.FindAll(".ms-query-row-document [role=treeitem]")[0].GetAttribute("aria-expanded").Should().Be("true");
        panel.FindAll(".ms-query-row-document [role=treeitem]").Should().HaveCount(5);
    }
}
