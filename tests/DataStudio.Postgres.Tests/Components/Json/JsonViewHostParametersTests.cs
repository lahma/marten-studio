using Bunit;

using DataStudio.Components.Json;
using DataStudio.Database.Components.Pages.Database;

namespace DataStudio.Postgres.Tests.Components.Json;

/// <summary>
/// The three parameters a host that is not a Postgres studio sets on <c>JsonView</c> (the Kafka module shows a Kafka value with it): no download, no Postgres
/// expressions in the node menu, and a "Copy as search" the host answers. Their defaults offer no database expression and no LINQ path (P402-J): a page says which database it
/// reads, and the Postgres module's pages say Postgres.
/// </summary>
public class JsonViewHostParametersTests
{
    private const string Sample = """{"customer":{"id":"customer-042","email":"a@example.com"},"total":12.5}""";

    private static IRenderedComponent<JsonView> Render(PostgresComponentContext context, Action<ComponentParameterCollectionBuilder<JsonView>>? configure = null) =>
        context.Render<JsonView>(p =>
        {
            p.Add(x => x.Json, Sample);
            configure?.Invoke(p);
        });

    private static async Task OpenMenuOfIdAsync(IRenderedComponent<JsonView> view) =>
        await view.FindAll("[role=treeitem]").First(static r => r.TextContent.Contains("customer-042", StringComparison.Ordinal)).QuerySelector(".ms-json-key")!.ClickAsync();

    [Fact]
    public void Download_is_hidden_when_not_allowed()
    {
        using PostgresComponentContext context = new();

        Render(context).Markup.Should().Contain("Download", "by default a document can be downloaded, as before");
        IRenderedComponent<JsonView> hidden = Render(context, p => p.Add(x => x.AllowDownload, false));

        hidden.Markup.Should().NotContain("Download").And.Contain("Copy JSON");
    }

    [Fact]
    public async Task Database_items_are_offered_only_when_asked()
    {
        using PostgresComponentContext context = new();

        IRenderedComponent<JsonView> standard = Render(context, p => p.Add(x => x.ShowPostgresCopyItems, true).Add(x => x.LinqPathLabel, "Copy Marten LINQ path"));
        await OpenMenuOfIdAsync(standard);
        standard.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal(
            "Copy value", "Copy JSONPath", "Copy Postgres expression", "Copy Postgres #>> path", "Copy Marten LINQ path", "Copy containment filter");

        IRenderedComponent<JsonView> plain = Render(context);
        await OpenMenuOfIdAsync(plain);
        plain.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal("Copy value", "Copy JSONPath");
    }

    /// <summary>P402-J: the Postgres module's row page speaks Postgres: the expressions and the containment filter of today, and no LINQ path, which belongs to a store.</summary>
    [Fact]
    public async Task A_json_value_of_a_Postgres_row_offers_the_Postgres_expressions_and_no_LINQ_path()
    {
        using PostgresComponentContext context = new();

        IRenderedComponent<RowValue> value = context.Render<RowValue>(p => p
            .Add(x => x.Column, "payload")
            .Add(x => x.Kind, "json")
            .Add(x => x.Text, Sample));

        await value.FindAll(".ms-json-key")[1].ClickAsync();
        value.WaitForAssertion(() => value.Find(".ms-copy-menu-path").TextContent.Should().Be("customer"));

        value.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal(
            "Copy value", "Copy JSONPath", "Copy Postgres expression", "Copy Postgres #>> path", "Copy containment filter");
    }

    [Fact]
    public async Task Copy_as_search_appears_only_when_the_delegate_answers()
    {
        using PostgresComponentContext context = new();
        List<string> asked = [];

        string? Answer(IReadOnlyList<(string? Key, int Index)> segments, string valueJson)
        {
            asked.Add(string.Join('/', segments.Select(static x => x.Key ?? "[" + x.Index + "]")) + "=" + valueJson);
            return segments is [("customer", _), ("id", _)] ? "$.customer.id = 'customer-042'" : null;
        }

        IRenderedComponent<JsonView> view = Render(context, p => p.Add(x => x.CopyAsSearch, Answer));

        await OpenMenuOfIdAsync(view);
        view.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Contain("Copy as search");
        await view.FindAll(".ms-copy-menu .ms-menu-item").First(static x => x.TextContent.Contains("Copy as search", StringComparison.Ordinal)).ClickAsync();
        context.JSInterop.Invocations["martenStudio.clipboard.copyText"].Should().ContainSingle().Which.Arguments[0].Should().Be("$.customer.id = 'customer-042'");
        asked.Should().Contain("customer/id=\"customer-042\"");

        await view.FindAll("[role=treeitem]").First(static r => r.TextContent.Contains("12.5", StringComparison.Ordinal)).QuerySelector(".ms-json-key")!.ClickAsync();
        view.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().NotContain("Copy as search", "the delegate answered null for this node");

        IRenderedComponent<JsonView> without = Render(context);
        await OpenMenuOfIdAsync(without);
        without.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().NotContain("Copy as search");
    }
}
