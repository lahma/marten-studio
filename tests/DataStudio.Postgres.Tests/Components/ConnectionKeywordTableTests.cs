using Bunit;

using DataStudio.Database.Components.Shared;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The kit's table of an application's connection string: it draws the rows a module gives it and never sees the string, so what a row may show is the module's to
/// decide (D33).
/// </summary>
public class ConnectionKeywordTableTests
{
    [Fact]
    public async Task Each_row_is_a_keyword_with_its_value_and_its_default_and_an_unset_value_is_muted()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        ConnectionKeywordRow[] rows =
        [
            new("Data Source", "host.db", true, "not set"),
            new("Password", "set", true, "not set"),
            new("Cache", "not set", false, "<b>Default</b>"),
        ];

        IRenderedComponent<ConnectionKeywordTable> table = context.Render<ConnectionKeywordTable>(parameters => parameters.Add(static x => x.Rows, (object) rows));

        table.Find("[role='region']").GetAttribute("aria-label").Should().Be("Connection string settings", "a table scrolls in its own labelled region (D25)");
        table.FindAll("thead th").Select(static x => x.TextContent).Should().Equal("Keyword", "Value", "Default");
        table.FindAll("thead th").Should().OnlyContain(static x => x.GetAttribute("scope") == "col");

        table.FindAll("tbody tr").Select(static x => x.GetAttribute("data-keyword")).Should().Equal("Data Source", "Password", "Cache");
        table.FindAll("tbody tr").Select(static x => (x.Children[0].TextContent, x.Children[1].TextContent, x.Children[2].TextContent)).Should().Equal(
            ("Data Source", "host.db", "not set"),
            ("Password", "set", "not set"),
            ("Cache", "not set", "<b>Default</b>"));
        table.FindAll("tbody td.ms-conn-value.ms-muted").Should().ContainSingle().Which.ParentElement!.GetAttribute("data-keyword").Should().Be("Cache");
        table.FindAll("b").Should().BeEmpty("what a row says is text");
    }
}
