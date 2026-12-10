using AngleSharp.Dom;

using Bunit;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>The Columns tab of an ordinary table badges the affinity SQLite gives a declared type that does not name it, beside the declared type as written.</summary>
public sealed class ColumnAffinityPageTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public async Task The_columns_tab_shows_the_declared_type_as_written_and_a_badge_with_its_affinity()
    {
        string path = folder.File("affinity.db");

        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE t (a VARCHAR(40), b INTEGER)");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=columns");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-cell-type").Should().HaveCount(2), TimeSpan.FromSeconds(10));

        IElement[] cells = [.. page.FindAll(".ms-db-cell-type")];

        cells[0].TextContent.Should().Contain("VARCHAR(40)");
        IElement badge = cells[0].QuerySelector(".ms-db-badge")!;
        badge.TextContent.Trim().Should().Be("TEXT affinity");
        badge.GetAttribute("title").Should().Be(
            "TEXT affinity: the declared type contains CHAR, CLOB or TEXT. SQLite stores a number as text, and any other value as it is; it enforces no length the declaration names.");

        cells[1].TextContent.Should().Contain("INTEGER");
        cells[1].QuerySelector(".ms-db-badge").Should().BeNull("INTEGER already names its affinity");
    }
}
