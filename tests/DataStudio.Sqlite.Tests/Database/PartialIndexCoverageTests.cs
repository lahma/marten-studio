using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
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
        TestDatabase.Execute(connection, "CREATE TABLE c_case (id INTEGER PRIMARY KEY, \"Parent_Id\" INTEGER REFERENCES parent (id))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_c_case ON c_case (\"Parent_Id\") WHERE PARENT_ID IS NOT NULL");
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

    [Fact]
    public async Task A_partial_indexs_tested_columns_are_spelled_as_the_table_spells_them()
    {
        SqliteCatalogSource source = new(host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>());

        CatalogRelationDetail detail = await source.ReadRelationAsync(database.Database, "main", "c_case", Token) ?? throw new InvalidOperationException("c_case is not there");
        detail.Indexes.Single(static x => x.Name == "ix_c_case").NotNullColumns.Should().Equal(["Parent_Id"], "the predicate wrote PARENT_ID");

        CatalogRelationDetail pair = await source.ReadRelationAsync(database.Database, "main", "c_pair_and", Token) ?? throw new InvalidOperationException("c_pair_and is not there");
        pair.Indexes.Single(static x => x.Name == "ix_c_pair_and").NotNullColumns.Should().Equal("a", "b");

        CatalogRelationDetail other = await source.ReadRelationAsync(database.Database, "main", "c_deleted", Token) ?? throw new InvalidOperationException("c_deleted is not there");
        other.Indexes.Single(static x => x.Name == "ix_c_deleted").NotNullColumns.Should().BeNull("WHERE deleted = 0 is no IS NOT NULL test");
    }

    /// <summary>
    /// #190: a child above the threshold is counted through a <c>WHERE parent_id IS NOT NULL</c> index - SQLite opens it for the count's <c>=</c> - and declined through any other partial one.
    /// </summary>
    [Theory]
    [InlineData("c_not_null", true)]
    [InlineData("c_pair_and", true)]
    [InlineData("c_deleted", false)]
    [InlineData("c_other", false)]
    public async Task A_large_child_is_counted_through_an_index_that_leaves_out_only_NULL_keys(string table, bool counted)
    {
        DataStudio.Database.Services.Settings.IDatabaseSettings settings = host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>();
        SqliteCatalogSource source = new(settings);
        CatalogRelationDetail detail = await source.ReadRelationAsync(database.Database, "main", table, Token) ?? throw new InvalidOperationException(table + " is not there");
        CatalogRelationDetail large = detail with { Relation = detail.Relation with { EstimatedRows = settings.ExactCountThreshold + 1 } };

        string[] key = table == "c_pair_and" ? ["a", "b"] : ["parent_id"];
        DatabaseForeignKeyInfo foreignKey = new("fk_" + table, "main", table, key, "main", "parent", key.Length == 2 ? ["id", "other_id"] : ["id"], true, null, true, "no action", "no action");
        TableRowService service = new(null!, null!, new SqliteRowSource(settings), SqliteEngine.Instance, null!, settings, null!, null!, null!);

        service.SettleSize(foreignKey, null!, large).State.Should().Be(counted ? RowInboundState.Counted : RowInboundState.NotChecked);
    }
}

/// <summary>
/// The Keys badge over real files and collations (<see cref="SqliteCatalogSource" />, #179): SQLite's child lookup compares in the <em>referenced</em> key's
/// collation (3.40.1, <c>EXPLAIN DELETE FROM parent ...</c>: <c>fkScanChildren</c> adds the collation to the parent value), so a child index counts only in that
/// collation; a key into the row id has no such collation and is judged as before.
/// </summary>
public sealed class CollationIndexCoverageTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly BrowserDatabase database = new();
    private readonly ServiceProvider host = SqliteHost.Build();

    public CollationIndexCoverageTests()
    {
        using SqliteConnection connection = new(TestDatabase.HostString(database.Path));
        connection.Open();

        TestDatabase.Execute(connection, "CREATE TABLE p_binary (code TEXT PRIMARY KEY)");
        TestDatabase.Execute(connection, "CREATE TABLE p_nocase (code TEXT PRIMARY KEY COLLATE NOCASE)");
        TestDatabase.Execute(connection, "CREATE TABLE p_rowid (id INTEGER PRIMARY KEY)");
        TestDatabase.Execute(connection, "CREATE TABLE p_pair (a TEXT COLLATE NOCASE, b TEXT, PRIMARY KEY (a, b))");

        // A NOCASE child column under a BINARY key.
        TestDatabase.Execute(connection, "CREATE TABLE nocase_plain (id INTEGER PRIMARY KEY, code TEXT COLLATE NOCASE REFERENCES p_binary (code))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_nocase_plain ON nocase_plain (code)");
        TestDatabase.Execute(connection, "CREATE TABLE nocase_binary_index (id INTEGER PRIMARY KEY, code TEXT COLLATE NOCASE REFERENCES p_binary (code))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_nocase_binary_index ON nocase_binary_index (code COLLATE BINARY)");

        // A BINARY child column under a NOCASE key.
        TestDatabase.Execute(connection, "CREATE TABLE binary_plain (id INTEGER PRIMARY KEY, code TEXT REFERENCES p_nocase (code))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_binary_plain ON binary_plain (code)");
        TestDatabase.Execute(connection, "CREATE TABLE binary_nocase_index (id INTEGER PRIMARY KEY, code TEXT REFERENCES p_nocase (code))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_binary_nocase_index ON binary_nocase_index (code COLLATE NOCASE)");

        // The same column on both sides, plain.
        TestDatabase.Execute(connection, "CREATE TABLE same_plain (id INTEGER PRIMARY KEY, code TEXT REFERENCES p_binary (code))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_same_plain ON same_plain (code)");

        // A key into the row id: the lookup compares in the child column's own collation, which no pragma reports - judged as before.
        TestDatabase.Execute(connection, "CREATE TABLE rowid_plain (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES p_rowid (id))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_rowid_plain ON rowid_plain (parent_id)");
        TestDatabase.Execute(connection, "CREATE TABLE rowid_none (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES p_rowid (id))");

        // FK-6: a key into the row id compares in the child column's own declared collation - a plain index on a NOCASE column is sought, an index COLLATE NOCASE on a BINARY column is not.
        TestDatabase.Execute(connection, "CREATE TABLE rowid_nocase_plain (id INTEGER PRIMARY KEY, parent_id TEXT COLLATE NOCASE REFERENCES p_rowid (id))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_rowid_nocase_plain ON rowid_nocase_plain (parent_id)");
        TestDatabase.Execute(connection, "CREATE TABLE rowid_binary_nocase_index (id INTEGER PRIMARY KEY, parent_id TEXT REFERENCES p_rowid (id))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_rowid_binary_nocase_index ON rowid_binary_nocase_index (parent_id COLLATE NOCASE)");

        // REVIEW-FK-1 N1: REFERENCES parent with no column list resolves through the parent's primary key.
        TestDatabase.Execute(connection, "CREATE TABLE implicit_plain (id INTEGER PRIMARY KEY, code TEXT REFERENCES p_binary)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_implicit_plain ON implicit_plain (code)");
        TestDatabase.Execute(connection, "CREATE TABLE implicit_none (id INTEGER PRIMARY KEY, code TEXT REFERENCES p_binary)");
        TestDatabase.Execute(connection, "CREATE TABLE implicit_nocase (id INTEGER PRIMARY KEY, code TEXT COLLATE NOCASE REFERENCES p_binary)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_implicit_nocase ON implicit_nocase (code)");
        TestDatabase.Execute(connection, "CREATE TABLE implicit_rowid (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES p_rowid)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_implicit_rowid ON implicit_rowid (parent_id)");

        // A two-column key with only one column in another collation.
        TestDatabase.Execute(connection, "CREATE TABLE pair_mixed (id INTEGER PRIMARY KEY, a TEXT, b TEXT, FOREIGN KEY (a, b) REFERENCES p_pair (a, b))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_pair_mixed ON pair_mixed (a, b)");
        TestDatabase.Execute(connection, "CREATE TABLE pair_right (id INTEGER PRIMARY KEY, a TEXT, b TEXT, FOREIGN KEY (a, b) REFERENCES p_pair (a, b))");
        TestDatabase.Execute(connection, "CREATE INDEX ix_pair_right ON pair_right (a COLLATE NOCASE, b)");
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
    [InlineData("nocase_plain", false)]
    [InlineData("nocase_binary_index", true)]
    [InlineData("binary_plain", false)]
    [InlineData("binary_nocase_index", true)]
    [InlineData("same_plain", true)]
    [InlineData("rowid_plain", true)]
    [InlineData("rowid_none", false)]
    [InlineData("rowid_nocase_plain", true)]
    [InlineData("rowid_binary_nocase_index", false)]
    [InlineData("implicit_plain", true)]
    [InlineData("implicit_none", false)]
    [InlineData("implicit_nocase", false)]
    [InlineData("implicit_rowid", true)]
    [InlineData("pair_mixed", false)]
    [InlineData("pair_right", true)]
    public async Task An_index_counts_only_in_the_referenced_keys_collation(string table, bool covered) =>
        (await CoveredAsync(table)).Should().Be(covered);

    [Fact]
    public void The_text_says_which_collation_the_lookup_compares_in()
    {
        SqliteText.Instance.ForeignKeyUncoveredTitle.Should().Contain("in the referenced key's collation").And.Contain("COLLATE NOCASE column does not serve a key into a BINARY one");
    }
}
