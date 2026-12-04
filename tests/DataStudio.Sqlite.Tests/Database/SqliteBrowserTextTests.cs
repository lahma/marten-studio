using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The text the browser shows and copies (<see cref="SqliteSqlText" />) is the row it was built from: pasted into a console, the <c>SELECT ... WHERE</c> of a key the browser read finds that row,
/// whatever the value's storage class - a text that looks like a number, a column with no declared type, a blob - and the words of this module say what is true of it.
/// </summary>
public sealed class SqliteBrowserTextTests : IDisposable
{
    private readonly BrowserDatabase database = new();
    private readonly ServiceProvider host = SqliteHost.Build();

    public void Dispose()
    {
        host.Dispose();
        database.Dispose();
    }

    [Theory]
    [InlineData("codes", "code", "TEXT")]
    [InlineData("untyped", "k", "")]
    [InlineData("blobs", "id", "BLOB")]
    [InlineData("t", "id", "INTEGER")]
    public async Task A_copied_select_where_finds_the_row_it_was_built_from_for_every_key_the_browser_reads(string table, string column, string type)
    {
        SqliteRowSource rows = new(host.GetRequiredService<IDatabaseSettings>());
        await using IDatabaseRowSession session = rows.Begin(database.Database);

        RowPageRead page = await session.InTransactionAsync(
            500,
            null,
            (transaction, token) => transaction.ReadRowsAsync(
                rows.BuildList(new TableRowListSpec { Schema = "main", Name = table, Columns = [new TableRowColumnRead(column, type)], Paging = TableRowPagingMode.Key, KeyColumns = [column], PageSize = 30 }),
                TableRowCaps.List,
                token),
            CancellationToken.None);

        page.Rows.Should().NotBeEmpty();

        using SqliteConnection connection = new(TestDatabase.HostString(database.Path));
        connection.Open();

        foreach (TableRow row in page.Rows)
        {
            string statement = SqliteSqlText.Instance.RowStatement("main", table, [new KeyValuePair<string, string?>(column, row.Key![column])])
                ?? throw new InvalidOperationException("no statement for " + row.Key[column]);

            TestDatabase.Run(connection, statement).Should().Be(1, "the statement for key " + row.Key[column] + " is: " + statement);
        }
    }

    [Fact]
    public void The_words_of_a_relation_the_module_cannot_read_and_of_a_sequence_it_does_not_have_are_true_of_sqlite()
    {
        SqliteText.Instance.NoSelectPrivilege.Should().Contain("virtual table").And.NotContain("role");
        SqliteText.Instance.SequenceNoPrivilege.Should().NotContain("role");
        SqliteText.Instance.UncomparableColumnClause.Should().NotContain("Postgres").And.NotContain("btree");
        SqliteText.Instance.ForeignTableRowsDenial(null).Should().NotContain("Postgres");
        SqliteText.Instance.PartitionedPagingNote("rowid").Should().Contain("rowid");
    }

    [Fact]
    public void No_sentence_that_can_be_shown_in_this_module_says_roles_or_partitions_it_cannot_have()
    {
        // Reachable only with a reading role (ReadIdentity is empty, tested in SqliteEngineTests) or a relation with descendants (the catalog source never sets one): by construction.
        CatalogRelation relation = SqliteCatalogSource.Relation(new SqliteTableRow("t", "table", false, false, "CREATE TABLE t (a)", false, false, null), new HashSet<string>(), []);

        relation.PartitionCount.Should().Be(0);
        relation.ForeignDescendant.Should().BeFalse();
        relation.DescendantSchemas.Should().BeNull();
        relation.ForeignServer.Should().BeNull();
    }
}
