using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Schema;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>One key column of an index, as the rule compares it.</summary>
/// <param name="ColumnId">The column's position in the table; <c>-1</c> the row id, <c>-2</c> an expression.</param>
/// <param name="Name">The column's name, or what stands for it.</param>
/// <param name="Collation">The collation the key is ordered by.</param>
/// <param name="Descending">Whether it is descending.</param>
internal sealed record SqliteIndexKey(int ColumnId, string Name, string Collation, bool Descending);

/// <summary>An index of a table, as the rule judges it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The index.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="Origin"><c>c</c> for one somebody created; <c>u</c> and <c>pk</c> for one SQLite made for a constraint.</param>
/// <param name="Keys">Its key columns, in order.</param>
/// <param name="Predicate">
/// The text after the table's name - the key list and any <c>WHERE</c> - of a partial or expression index, whose columns alone do not say what it holds; <see langword="null" />
/// for an ordinary one.
/// </param>
internal sealed record SqliteHealthIndex(string Table, string Name, bool Unique, string Origin, IReadOnlyList<SqliteIndexKey> Keys, string? Predicate)
{
    /// <summary>What a finding says when the table is a store's, or may be; <see langword="null" /> for the application's own.</summary>
    public SqliteStoreTable? Store { get; init; }
}

/// <summary>
/// L02: an index another index of the same table already does the job of, judged by the core's <see cref="IndexRedundancyRule{TIndex}" />: the same columns, order and
/// collation, or a leading part of them. A unique index, and one SQLite made, is never reported.
/// </summary>
[SqliteHealthCheck("L02", HealthCostTier.Catalog, "Redundant index")]
internal sealed class RedundantIndexCheck : SqliteHealthCheck<IReadOnlyList<SqliteHealthIndex>>
{
    private static readonly Rule Shared = new();

    /// <inheritdoc />
    public override async Task<IReadOnlyList<SqliteHealthIndex>> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.RequireCatalogAsync().ConfigureAwait(false);
        SqliteTableOwners owners = await context.TableOwnersAsync().ConfigureAwait(false);

        return await context.ReadAsync<IReadOnlyList<SqliteHealthIndex>>(
            connection =>
            {
                List<SqliteHealthIndex> indexes = [];

                foreach (IGrouping<string, SqliteIndexKeyRow> index in SqliteHealthQueries.ReadIndexKeys(connection).GroupBy(static x => x.Index, StringComparer.Ordinal))
                {
                    SqliteIndexKeyRow first = index.First();
                    List<SqliteIndexKey> keys =
                    [
                        .. index.Select(static x => new SqliteIndexKey(
                            x.ColumnId, x.Column ?? (x.ColumnId == -1 ? "rowid" : "(expression)"), x.Collation, x.Descending)),
                    ];

                    string? predicate = first.Partial || keys.Any(static x => x.ColumnId == -2)
                        ? Predicate(SqliteCatalogQueries.ReadSchemaSql(connection, "index", first.Index)) ?? "unread " + first.Index
                        : null;

                    indexes.Add(new SqliteHealthIndex(first.Table, first.Index, first.Unique, first.Origin, keys, predicate) { Store = owners.Of(first.Table) });
                }

                return indexes;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(IReadOnlyList<SqliteHealthIndex> facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new HealthVerdict([.. Shared.Find(facts).Select(Finding)], null);
    }

    /// <summary>
    /// The text of a <c>CREATE INDEX</c> from its key list on, one space between words and comments gone, so that two statements written differently compare
    /// equal and two that differ in a value never do; <see langword="null" /> when there is no key list to read.
    /// </summary>
    /// <param name="createIndexSql">The statement <c>sqlite_master</c> keeps.</param>
    internal static string? Predicate(string? createIndexSql)
    {
        IReadOnlyList<SqliteDdl.Token> tokens = SqliteDdl.Lex(createIndexSql);
        int open = 0;

        while (open < tokens.Count && (tokens[open].IsQuoted || tokens[open].Text != "("))
        {
            open++;
        }

        return open == tokens.Count
            ? null
            : string.Join(' ', tokens.Skip(open).Select(static x => x.IsString ? "'" + x.Text + "'" : x.IsQuoted ? "\"" + x.Text + "\"" : x.Text));
    }

    private static HealthFinding Finding(CoveredIndex<SqliteHealthIndex> covered)
    {
        bool duplicate = covered.Kind == RedundancyKind.Duplicate;
        SqliteHealthIndex index = covered.Index;

        return new HealthFinding
        {
            Code = "L02",
            Severity = duplicate ? HealthSeverity.Warning : HealthSeverity.Info,
            Title = "Index " + index.Name + (duplicate ? " does the job of " : " is a leading part of ") + covered.CoveredBy.Name,
            WhyItMatters =
                "Every insert, delete and update of its columns writes both, and both take space in the file; dropping the one that adds nothing leaves "
                + "every lookup answered by the other."
                + index.Store?.Sentence,
            Subject = "main." + index.Name,
            Evidence =
            [
                new HealthEvidence("Table", index.Table),
                new HealthEvidence("Index", index.Name + " (" + Columns(index) + ")"),
                new HealthEvidence("Covered by", covered.CoveredBy.Name + " (" + Columns(covered.CoveredBy) + ")"),
                .. index.Store?.Evidence ?? [],
            ],
            Remedy = index.Store is null && SqliteHealthQueries.DropIndexStatement(index.Name) is { } sql
                ? HealthRemedy.ForMigration(sql, "Dropping it frees its pages for reuse; the file does not shrink by itself.")
                : null,
        };

        static string Columns(SqliteHealthIndex index) =>
            string.Join(", ", index.Keys.Select(static x => x.Descending ? x.Name + " DESC" : x.Name));
    }

    private sealed class Rule : IndexRedundancyRule<SqliteHealthIndex>
    {
        public override string TableKey(SqliteHealthIndex index) => index.Table;

        public override string Name(SqliteHealthIndex index) => index.Name;

        public override IReadOnlyList<string> Columns(SqliteHealthIndex index) => [.. index.Keys.Select(static x => x.Name)];

        public override string? Predicate(SqliteHealthIndex index) => index.Predicate;

        public override bool IsUnique(SqliteHealthIndex index) => index.Unique;

        // A unique index refuses rows, and one SQLite made goes with its constraint: neither is the studio's to call redundant.
        public override bool IsKept(SqliteHealthIndex index) => index.Unique || index.Origin != "c";

        public override bool SameKey(SqliteHealthIndex index, SqliteHealthIndex cover, int key)
        {
            SqliteIndexKey a = index.Keys[key];
            SqliteIndexKey b = cover.Keys[key];

            return a.ColumnId == b.ColumnId
                && a.Descending == b.Descending
                && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.Collation, b.Collation, StringComparison.OrdinalIgnoreCase);
        }
    }
}
