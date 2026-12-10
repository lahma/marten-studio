using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// FK-6 over real files: a comparison or a sort on a column uses the column's declared collation, and SQLite's planner seeks an index column only in that one
/// (3.40.1: a <c>NOCASE</c> column with an index <c>COLLATE BINARY</c> scans the table), so the row view counts an index only in the column's own collation.
/// </summary>
public sealed class ColumnCollationTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly BrowserDatabase database = new();
    private readonly ServiceProvider host = SqliteHost.Build();

    public ColumnCollationTests()
    {
        using SqliteConnection connection = new(TestDatabase.HostString(database.Path));
        connection.Open();

        TestDatabase.Execute(connection, "CREATE TABLE collated (id INTEGER PRIMARY KEY, nocase_col TEXT COLLATE NOCASE, rtrim_col TEXT COLLATE RTRIM, plain_col TEXT, n INTEGER)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_nocase_binary ON collated (nocase_col COLLATE BINARY)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_rtrim_plain ON collated (rtrim_col)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_plain_nocase ON collated (plain_col COLLATE NOCASE)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_mixed ON collated (n, nocase_col COLLATE BINARY)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_expression ON collated (lower(plain_col), n)");

        TestDatabase.Execute(connection, "CREATE TABLE plain (id INTEGER PRIMARY KEY, code TEXT COLLATE NOCASE)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_plain_code ON plain (code)");
    }

    public void Dispose()
    {
        host.Dispose();
        database.Dispose();
    }

    private IDatabaseSettings Settings => host.GetRequiredService<IDatabaseSettings>();

    private async Task<CatalogRelationDetail> DetailAsync(string table)
    {
        SqliteCatalogSource source = new(Settings);

        return await source.ReadRelationAsync(database.Database, "main", table, Token) ?? throw new InvalidOperationException(table + " is not there");
    }

    [Fact]
    public void The_helper_reads_the_declared_collation_of_a_column()
    {
        using SqliteConnection connection = new(TestDatabase.HostString(database.Path));
        connection.Open();

        SqliteCatalogQueries.ReadColumnCollation(connection, "collated", "nocase_col").Should().Be("NOCASE");
        SqliteCatalogQueries.ReadColumnCollation(connection, "collated", "rtrim_col").Should().Be("RTRIM");
        SqliteCatalogQueries.ReadColumnCollation(connection, "collated", "plain_col").Should().Be("BINARY");
        SqliteCatalogQueries.ReadColumnCollation(connection, "collated", "no_such_column").Should().BeNull();
        SqliteCatalogQueries.ReadColumnCollation(connection, "no_such_table", "plain_col").Should().BeNull();
    }

    [Fact]
    public async Task A_key_column_in_another_collation_than_its_columns_is_marked_so_and_is_red_for_a_search_and_a_sort()
    {
        CatalogRelationDetail detail = await DetailAsync("collated");

        detail.Indexes.Single(static x => x.Name == "ix_nocase_binary").KeyInColumnCollation.Should().Equal(false);
        detail.Indexes.Single(static x => x.Name == "ix_rtrim_plain").KeyInColumnCollation.Should().Equal(true);
        detail.Indexes.Single(static x => x.Name == "ix_plain_nocase").KeyInColumnCollation.Should().Equal(false);
        detail.Indexes.Single(static x => x.Name == "ix_mixed").KeyInColumnCollation.Should().Equal(true, false);
        detail.Indexes.Single(static x => x.Name == "ix_expression").KeyInColumnCollation.Should().Equal(true, true); // an expression counts as the same

        (IndexVerdictLevel level, string reason) = TableRowService.IndexVerdict(detail, "nocase_col", Settings.Text);

        level.Should().Be(IndexVerdictLevel.Red);
        reason.Should().Be("nocase_col leads the index ix_nocase_binary, but in another collation than the column's own, which a comparison or a sort on nocase_col does not use; filtering or sorting on it reads every row.");
        TableRowService.IndexVerdict(detail, "plain_col", Settings.Text).Level.Should().Be(IndexVerdictLevel.Red);
        TableRowService.IndexVerdict(detail, "rtrim_col", Settings.Text).Level.Should().Be(IndexVerdictLevel.Green);
    }

    [Fact]
    public async Task A_plain_index_on_the_column_is_in_its_own_collation_and_green()
    {
        CatalogRelationDetail detail = await DetailAsync("plain");

        detail.Indexes.Single(static x => x.Name == "ix_plain_code").KeyInColumnCollation.Should().Equal(true);
        TableRowService.IndexVerdict(detail, "code", Settings.Text).Should().Be((IndexVerdictLevel.Green, "code leads the index ix_plain_code."));
    }

    [Fact]
    public async Task The_row_ids_own_index_has_no_collation_facts()
    {
        CatalogRelationDetail detail = await DetailAsync("plain");

        detail.Indexes.Single(static x => x.Name == SqliteCatalogQueries.RowIdIndexName("plain")).KeyInColumnCollation.Should().BeNull();
    }
}
