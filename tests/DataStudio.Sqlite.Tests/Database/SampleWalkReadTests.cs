using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// What the browser walk of the sample found (P207), on real files and through the services the pages read: the references of a row of a table with no key (<c>sqlite_stat1</c>,
/// <c>sqlite_sequence</c>, a plain table), and a row, a cell and a page of tables whose columns declare no type - in a <c>WITHOUT ROWID</c> table too - holding every storage class, an empty blob
/// (which SQLite's <c>substr</c> answers with NULL) and NULL.
/// </summary>
public sealed class SampleWalkReadTests : IAsyncLifetime
{
    private readonly TempFolder folder = new();
    private SqliteComponentContext context = null!;

    public async ValueTask InitializeAsync()
    {
        string path = TestDatabase.Create(folder);

        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();

            TestDatabase.Execute(connection, "CREATE TABLE counted (id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT)");
            TestDatabase.Execute(connection, "INSERT INTO counted (label) VALUES ('a'), ('b')");
            TestDatabase.Execute(connection, "CREATE TABLE keyless (a, b)");
            TestDatabase.Execute(connection, "INSERT INTO keyless VALUES (1, 'x'), (2, 'y')");

            // No declared type on v and w, and no rowid: every storage class, NULL, and a blob that holds nothing.
            TestDatabase.Execute(connection, "CREATE TABLE wr (k PRIMARY KEY, v, w) WITHOUT ROWID");
            TestDatabase.Execute(connection, "INSERT INTO wr VALUES (1, X'', NULL), (2, NULL, X'CAFE'), (3, 'text', 2.5), (4, 42, ''), (5, X'DEAD', X''), (6, NULL, NULL)");
            TestDatabase.Execute(connection, "CREATE TABLE plain (id INTEGER PRIMARY KEY, v, w)");
            TestDatabase.Execute(connection, "INSERT INTO plain SELECT k, v, w FROM wr");
            // The same two values in a column of each affinity: SQLite converts a value to the column's type before it compares.
            TestDatabase.Execute(connection, "CREATE TABLE aff (id INTEGER PRIMARY KEY, n INTEGER, r REAL, s TEXT)");
            TestDatabase.Execute(connection, "INSERT INTO aff VALUES (1, 7, 7.0, '007'), (2, 8, 8.0, '7'), (3, 9, 9.0, 'x')");
            TestDatabase.Execute(connection, "ANALYZE");
        }

        context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await context.DisposeAsync();
        folder.Dispose();
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static Dictionary<string, string> Rowid(long id) => new() { ["rowid"] = "i:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    // ---------------------------------------------------------------------------------------------------
    // 1. The references of a row of a table with no key
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("sqlite_stat1")]
    [InlineData("sqlite_sequence")]
    [InlineData("keyless")]
    public async Task The_references_of_a_row_of_a_table_with_no_key_read_by_its_rowid_and_say_it_points_at_nothing(string table)
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        TableRowReferences references = await rows.GetReferencesAsync(context.State.ActiveScope!, "main", table, Rowid(1), Token);

        references.Error.Should().BeNull("a row with no key to compare reads nothing but its own presence");
        references.Refusal.Should().Be(DatabaseRefusal.None);
        references.Found.Should().BeTrue();
        references.Outbound.Should().BeEmpty();
        references.Inbound.Should().BeEmpty();
        references.Statements.Should().NotBeEmpty();
    }

    [Fact]
    public async Task The_references_of_a_rowid_no_row_has_say_it_is_not_there()
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        TableRowReferences references = await rows.GetReferencesAsync(context.State.ActiveScope!, "main", "keyless", Rowid(999), Token);

        references.Error.Should().BeNull();
        references.Found.Should().BeFalse();
    }

    // ---------------------------------------------------------------------------------------------------
    // 2. A column that declares no type holds whatever it holds
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("wr")]
    [InlineData("plain")]
    public async Task A_page_of_an_untyped_table_reads_every_storage_class_an_empty_blob_and_NULL(string table)
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        TableRowPage page = await rows.ListRowsAsync(context.State.ActiveScope!, "main", table, new TableRowRequest(), Token);

        page.Error.Should().BeNull();
        page.State.Should().Be(TableRowPageState.Loaded);
        page.Rows.Should().HaveCount(6);

        int v = IndexOf(page.Columns, "v");
        int w = IndexOf(page.Columns, "w");

        page.Rows[0].Cells[v].Kind.Should().Be(SqlCellKind.Binary, "X'' is a blob, empty");
        page.Rows[0].Cells[w].Kind.Should().Be(SqlCellKind.Null);
        page.Rows[1].Cells[v].Kind.Should().Be(SqlCellKind.Null);
        page.Rows[1].Cells[w].Kind.Should().Be(SqlCellKind.Binary);
        page.Rows[2].Cells[v].Text.Should().Be("text");
        page.Rows[2].Cells[w].Text.Should().Be("2.5");
        page.Rows[3].Cells[v].Kind.Should().Be(SqlCellKind.Number);
        page.Rows[3].Cells[w].Kind.Should().Be(SqlCellKind.Text, "an empty text is a text, not NULL");
        page.Rows[4].Cells[w].Kind.Should().Be(SqlCellKind.Binary);
        page.Rows[5].Cells[v].Kind.Should().Be(SqlCellKind.Null);
        page.Rows[5].Cells[w].Kind.Should().Be(SqlCellKind.Null);
    }

    [Theory]
    [InlineData("wr", "k", "i:1")]
    [InlineData("wr", "k", "i:5")]
    [InlineData("plain", "id", "i:1")]
    [InlineData("plain", "id", "i:5")]
    public async Task A_row_of_an_untyped_table_with_an_empty_blob_opens_and_its_cell_reads_as_no_bytes(string table, string key, string value)
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        Dictionary<string, string> identity = new() { [key] = value };

        TableRowDetail detail = await rows.GetRowAsync(context.State.ActiveScope!, "main", table, identity, Token);

        detail.Error.Should().BeNull();
        detail.Found.Should().BeTrue();
        detail.Cells[IndexOf(detail.Columns, "v")].Kind.Should().Be(SqlCellKind.Binary);

        TableCellValue cell = await rows.GetCellAsync(context.State.ActiveScope!, "main", table, identity, value == "i:1" ? "v" : "w", Token);

        cell.Error.Should().BeNull();
        cell.Found.Should().BeTrue();
        cell.Bytes.Should().NotBeNull().And.BeEmpty();
        cell.Truncated.Should().BeFalse();
    }

    [Fact]
    public async Task A_cell_that_is_NULL_in_a_table_that_declares_no_type_is_NULL()
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        TableCellValue cell = await rows.GetCellAsync(context.State.ActiveScope!, "main", "wr", new Dictionary<string, string> { ["k"] = "i:6" }, "v", Token);

        cell.Error.Should().BeNull();
        cell.IsNull.Should().BeTrue();
    }

    [Fact]
    public async Task A_page_of_each_table_with_no_key_loads()
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        foreach (string table in new[] { "sqlite_stat1", "sqlite_sequence", "keyless" })
        {
            (await rows.ListRowsAsync(context.State.ActiveScope!, "main", table, new TableRowRequest(), Token)).State.Should().Be(TableRowPageState.Loaded, table);
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // 4. What the filter help says SQLite compares
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("n = \"007\"", "i:1")]
    [InlineData("n = 7", "i:1")]
    [InlineData("r = \"007\"", "i:1")]
    [InlineData("s = \"007\"", "i:1")]
    [InlineData("s = 7", "i:2")]
    [InlineData("s = \"7\"", "i:2")]
    public async Task A_filter_value_is_compared_by_the_columns_type_as_SQLite_compares_it(string filter, string expected)
    {
        using IServiceScope scope = context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        TableRowPage page = await rows.ListRowsAsync(context.State.ActiveScope!, "main", "aff", new TableRowRequest { Filter = filter }, Token);

        page.Error.Should().BeNull();
        page.State.Should().Be(TableRowPageState.Loaded);
        page.Rows.Select(static x => x.Key!["id"]).Should().Equal([expected], "a quoted \"007\" matches 7 in an INTEGER or REAL column and only '007' in a TEXT one; a bare 7 matches '7' in a TEXT column");
    }

    private static int IndexOf(IReadOnlyList<TableRowColumn> columns, string name) =>
        columns.Select(static (x, i) => (x.Name, i)).Single(x => x.Name == name).i;
}
