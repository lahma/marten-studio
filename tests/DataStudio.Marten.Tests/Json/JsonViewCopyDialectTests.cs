using Bunit;
using DataStudio.Components.Json;

namespace DataStudio.Marten.Tests.Json;

/// <summary>
/// P402-J: the node menu offers what the page's database speaks. The viewer is told one of Postgres, SQLite or neither, and a store's LINQ label apart from it;
/// it offers nothing of a database it was not told about.
/// </summary>
public class JsonViewCopyDialectTests
{
    private const string Json = """{"address":{"city":"Helsinki"},"first name":"Ada"}""";

    private static async Task<string[]> LabelsAsync(Action<ComponentParameterCollectionBuilder<JsonView>> parameters, int key = 3, string json = Json)
    {
        using JsonTestContext context = new();
        IRenderedComponent<JsonView> view = context.Render<JsonView>(p =>
        {
            p.Add(c => c.Json, json);
            parameters(p);
        });

        await view.FindAll(".ms-json-key")[key].ClickAsync();

        return [.. view.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent)];
    }

    [Fact]
    public async Task A_viewer_told_nothing_offers_the_value_and_the_JSONPath_alone()
    {
        (await LabelsAsync(static _ => { })).Should().Equal("Copy value", "Copy JSONPath");
    }

    [Fact]
    public async Task Postgres_offers_todays_expressions_and_the_containment_filter()
    {
        (await LabelsAsync(static p => p.Add(c => c.ShowPostgresCopyItems, true))).Should().Equal(
            "Copy value", "Copy JSONPath", "Copy Postgres expression", "Copy Postgres #>> path", "Copy containment filter");
    }

    [Fact]
    public async Task Postgres_with_a_stores_LINQ_label_is_todays_six_in_todays_order()
    {
        (await LabelsAsync(static p => p.Add(c => c.ShowPostgresCopyItems, true).Add(c => c.LinqPathLabel, "Copy Marten LINQ path"))).Should().Equal(
            "Copy value", "Copy JSONPath", "Copy Postgres expression", "Copy Postgres #>> path", "Copy Marten LINQ path", "Copy containment filter");
    }

    [Fact]
    public async Task SQLite_offers_its_two_expressions_and_no_Postgres_item_and_no_containment_filter()
    {
        string[] labels = await LabelsAsync(static p => p.Add(c => c.ShowSqliteCopyItems, true));

        labels.Should().Equal("Copy value", "Copy JSONPath", "Copy SQLite json_extract", "Copy SQLite ->> path");
        labels.Should().NotContain(static x => x.Contains("Postgres", StringComparison.Ordinal) || x.Contains("containment", StringComparison.Ordinal) || x.Contains("LINQ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SQLite_with_a_stores_LINQ_label_adds_that_label_and_nothing_of_Postgres()
    {
        (await LabelsAsync(static p => p.Add(c => c.ShowSqliteCopyItems, true).Add(c => c.LinqPathLabel, "Copy Fisher LINQ path"))).Should().Equal(
            "Copy value", "Copy JSONPath", "Copy SQLite json_extract", "Copy SQLite ->> path", "Copy Fisher LINQ path");
    }

    [Fact]
    public async Task The_LINQ_label_is_independent_of_the_database()
    {
        (await LabelsAsync(static p => p.Add(c => c.LinqPathLabel, "Copy Fisher LINQ path"))).Should().Equal("Copy value", "Copy JSONPath", "Copy Fisher LINQ path");
    }

    [Fact]
    public async Task The_SQLite_items_hold_the_nodes_own_path_in_SQLites_syntax()
    {
        using JsonTestContext context = new();
        IRenderedComponent<JsonView> view = context.Render<JsonView>(p => p
            .Add(c => c.Json, Json)
            .Add(c => c.ShowSqliteCopyItems, true)
            .Add(c => c.Column, "payload"));

        await view.FindAll(".ms-json-key").First(static x => x.TextContent.Contains("first name", StringComparison.Ordinal)).ClickAsync();

        string[] items = [.. view.FindAll(".ms-copy-menu .ms-menu-item").Select(static x => x.TextContent)];
        items.Should().Contain(static x => x.Contains("json_extract(payload, '$.\"first name\"')", StringComparison.Ordinal));
        items.Should().Contain(static x => x.Contains("payload ->> '$.\"first name\"'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_member_SQLite_cannot_address_gets_no_SQLite_items_and_keeps_the_rest()
    {
        string[] labels = await LabelsAsync(static p => p.Add(c => c.ShowSqliteCopyItems, true).Add(c => c.LinqPathLabel, "Copy Fisher LINQ path"), key: 1, json: """{"say \"hi\"":1}""");

        labels.Should().Equal("Copy value", "Copy JSONPath", "Copy Fisher LINQ path");
    }

    [Fact]
    public async Task The_announcement_names_what_was_copied_by_the_label_without_its_verb()
    {
        using JsonTestContext context = new();
        context.JSInterop.Setup<bool>("martenStudio.clipboard.copyText", _ => true).SetResult(true);
        IRenderedComponent<JsonView> view = context.Render<JsonView>(p => p
            .Add(c => c.Json, Json)
            .Add(c => c.LinqPathLabel, "Copy Marten LINQ path"));

        await view.FindAll(".ms-json-key")[3].ClickAsync();
        await view.FindAll(".ms-copy-menu .ms-menu-item").Single(static x => x.TextContent.Contains("Copy Marten LINQ path", StringComparison.Ordinal)).ClickAsync();

        view.Find(".ms-json-live").TextContent.Should().Be("Copied the Marten LINQ path.");
    }
}
