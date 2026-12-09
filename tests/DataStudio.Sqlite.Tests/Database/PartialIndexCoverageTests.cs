using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The Keys badge over real files (<see cref="SqliteCatalogSource" />): a partial index counts when its <c>WHERE</c> only tests the key's own columns for
/// <c>IS NOT NULL</c> - the lookup's equality never matches a NULL, so SQLite opens the index (3.40.1, <c>EXPLAIN DELETE FROM parent WHERE id = 2</c>) - and
/// not otherwise (#177).
/// </summary>
public sealed class PartialIndexCoverageTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly BrowserDatabase database = new();
    private readonly ServiceProvider host = SqliteHost.Build();

    public PartialIndexCoverageTests()
    {
        using SqliteConnection connection = new(TestDatabase.HostString(database.Path));
        connection.Open();

        TestDatabase.Execute(connection, "CREATE TABLE parent (id INTEGER PRIMARY KEY, other_id INTEGER)");
        TestDatabase.Execute(connection, "CREATE UNIQUE INDEX ux_parent_pair ON parent (id, other_id)");

        foreach (string table in new[] { "c_not_null", "c_quoted_notnull", "c_parenthesised", "c_not_null_short", "c_deleted", "c_or", "c_other", "c_pair_and", "c_pair_one", "c_not_is_null", "c_qualified", "c_string" })
        {
            string key = table.StartsWith("c_pair", StringComparison.Ordinal)
                ? "a INTEGER, b INTEGER, deleted INTEGER NOT NULL DEFAULT 0, other INTEGER, x INTEGER, FOREIGN KEY (a, b) REFERENCES parent (id, other_id)"
                : "parent_id INTEGER REFERENCES parent (id), deleted INTEGER NOT NULL DEFAULT 0, other INTEGER, x INTEGER";

            TestDatabase.Execute(connection, "CREATE TABLE " + table + " (id INTEGER PRIMARY KEY, " + key + ")");
        }

        TestDatabase.Execute(connection, "CREATE INDEX ix_c_not_null ON c_not_null (parent_id) WHERE parent_id IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_quoted_notnull ON c_quoted_notnull (parent_id) WHERE \"parent_id\" NOTNULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_parenthesised ON c_parenthesised (parent_id) WHERE (parent_id IS NOT NULL)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_not_null_short ON c_not_null_short (parent_id) WHERE parent_id NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_deleted ON c_deleted (parent_id) WHERE deleted = 0");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_or ON c_or (parent_id) WHERE parent_id IS NOT NULL OR x = 1");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_other ON c_other (parent_id) WHERE other IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_not_is_null ON c_not_is_null (parent_id) WHERE NOT (parent_id IS NULL)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_qualified ON c_qualified (parent_id) WHERE c_qualified.parent_id IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_string ON c_string (parent_id) WHERE 'parent_id' IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_pair_and ON c_pair_and (a, b) WHERE a IS NOT NULL AND b IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_pair_one ON c_pair_one (a, b) WHERE a IS NOT NULL AND other IS NOT NULL");
    }

    public void Dispose()
    {
        host.Dispose();
        database.Dispose();
    }

    private async Task<bool?> CoveredAsync(string table)
    {
        SqliteCatalogSource source = new(host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>());
        CatalogRelationDetail detail = await source.ReadRelationAsync(database.Database, "main", table, Token) ?? throw new InvalidOperationException(table + " is not there");

        return detail.ForeignKeys.Items.Single(x => x.Table == table).Covered;
    }

    [Theory]
    [InlineData("c_not_null")]
    [InlineData("c_quoted_notnull")]
    [InlineData("c_parenthesised")]
    [InlineData("c_not_null_short")]
    [InlineData("c_pair_and")]
    public async Task A_partial_index_on_IS_NOT_NULL_of_the_key_is_counted(string table) =>
        (await CoveredAsync(table)).Should().BeTrue();

    [Theory]
    [InlineData("c_deleted")]
    [InlineData("c_or")]
    [InlineData("c_other")]
    [InlineData("c_not_is_null")]
    [InlineData("c_qualified")]
    [InlineData("c_string")]
    [InlineData("c_pair_one")]
    public async Task Any_other_partial_index_is_not(string table) =>
        (await CoveredAsync(table)).Should().BeFalse();
}
