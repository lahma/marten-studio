using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// How many rows a page of the Rows tab holds, through the kit's row service over a real file: as many as were asked for, up to <c>MaxPageSize</c>. The read takes one row more, to know there
/// is a next page, and that row is never one of the page's.
/// </summary>
public sealed class RowPageSizeTests : IDisposable
{
    private const int Rows = 1_200;

    private readonly TempFolder folder = new();
    private readonly string path;

    public RowPageSizeTests()
    {
        path = TestDatabase.Create(folder);

        using SqliteConnection connection = new(TestDatabase.HostString(path));
        connection.Open();
        TestDatabase.Execute(connection, "CREATE TABLE many (id INTEGER PRIMARY KEY, a TEXT)");
        TestDatabase.Execute(connection, "WITH RECURSIVE n (i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < " + Rows + ") INSERT INTO many (id, a) SELECT i, 'row ' || i FROM n");
    }

    public void Dispose() => folder.Dispose();

    [Theory]
    [InlineData(500, 500, 500)]       // the largest size the toolbar offers, at the option's default
    [InlineData(500, 501, 500)]       // past the option: the option
    [InlineData(520, 1_000, 520)]     // at the option's own cap
    [InlineData(1_000, 1_000, 1_000)] // the option raised past 500: the page follows it
    public async Task A_page_holds_as_many_rows_as_were_asked_for_up_to_MaxPageSize(int max, int asked, int shown)
    {
        using ServiceProvider host = SqliteHost.Build(options =>
        {
            options.MaxPageSize = max;
            options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
            options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
        });
        using IServiceScope scope = host.CreateScope();
        ITableRowService service = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        StudioScope database = new("db", "db", null);

        TableRowPage first = await service.ListRowsAsync(database, "main", "many", new TableRowRequest { PageSize = asked }, Xunit.TestContext.Current.CancellationToken);
        TableRowPage second = await service.ListRowsAsync(
            database, "main", "many", new TableRowRequest { PageSize = asked, Cursor = first.NextCursor }, Xunit.TestContext.Current.CancellationToken);

        first.State.Should().Be(TableRowPageState.Loaded);
        first.Rows.Should().HaveCount(shown);
        second.Rows.Should().HaveCount(Math.Min(shown, Rows - shown));
        second.Rows[0].Cells[0].Text.Should().Be((shown + 1).ToString(CultureInfo.InvariantCulture), "the row read to know there is a next page is that page's first, not skipped");
    }
}
