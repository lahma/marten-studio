using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>One table of <c>main</c> and what its pages hold: its own, its indexes', and the two together.</summary>
/// <param name="Name">The table's name.</param>
/// <param name="OwnBytes">The bytes of the table's own b-tree.</param>
/// <param name="IndexBytes">The bytes of every index the table has, automatic ones included.</param>
/// <param name="Indexes">How many indexes it has.</param>
/// <param name="IsSqliteOwn">Whether SQLite keeps the table for itself (<c>sqlite_sequence</c>, <c>sqlite_stat1</c>, <c>sqlite_schema</c>).</param>
/// <param name="IsShadow">Whether the table is a shadow table of a virtual table (an FTS5 index's <c>_data</c> and <c>_idx</c>), which the library says from 3.37.</param>
/// <param name="IsVirtual">Whether the table is virtual and so has no pages of its own (its shadow tables have them).</param>
internal sealed record SqliteTableSize(string Name, long OwnBytes, long IndexBytes, int Indexes, bool IsSqliteOwn, bool IsShadow, bool IsVirtual)
{
    /// <summary>The table's pages and its indexes'.</summary>
    public long TotalBytes => OwnBytes + IndexBytes;
}

/// <summary>
/// Folds what <c>dbstat</c> measured, which names b-trees, into the tables a person reads: an index is added to the table <c>sqlite_schema</c> says it belongs to. A pure function of what the
/// database said, so that it is tested without a library that has <c>dbstat</c>.
/// </summary>
internal static class SqliteTableSizes
{
    /// <summary>
    /// Every table of <c>main</c> with its size, largest first (then by name), and the b-trees that belong to no table <c>sqlite_schema</c> names, as rows of their own.
    /// </summary>
    /// <param name="facts">What the table-sizing read answered.</param>
    public static IReadOnlyList<SqliteTableSize> Fold(SqliteTableSizeFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        // Names compare ignoring case, as SQLite does.
        Dictionary<string, Row> tables = new(StringComparer.OrdinalIgnoreCase);

        foreach (SqliteSchemaObject item in facts.Objects)
        {
            if (string.Equals(item.Type, "table", StringComparison.OrdinalIgnoreCase))
            {
                tables.TryAdd(item.Name, new Row(item.Name));
            }
        }

        Dictionary<string, string> indexOwners = new(StringComparer.OrdinalIgnoreCase);

        foreach (SqliteSchemaObject item in facts.Objects)
        {
            if (string.Equals(item.Type, "index", StringComparison.OrdinalIgnoreCase))
            {
                indexOwners.TryAdd(item.Name, item.TableName);

                if (tables.TryGetValue(item.TableName, out Row? owner))
                {
                    owner.Indexes++;
                }
            }
        }

        foreach (SqliteBTreeSize btree in facts.BTrees)
        {
            string name = btree.Name;

            if (tables.TryGetValue(name, out Row? table))
            {
                table.Own += btree.Bytes;
            }
            else if (indexOwners.TryGetValue(name, out string? owner) && tables.TryGetValue(owner, out Row? ownerRow))
            {
                ownerRow.Index += btree.Bytes;
            }
            else
            {
                // A b-tree no table or index names: sqlite_master itself (which is not listed in itself), or something the library keeps. It is named as dbstat names it, so that no byte goes unaccounted.
                tables[name] = new Row(name) { Own = btree.Bytes };
            }
        }

        return
        [
            .. tables.Values
                .Select(row => new SqliteTableSize(
                    row.Name,
                    row.Own,
                    row.Index,
                    row.Indexes,
                    IsSqliteOwn: row.Name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase),
                    IsShadow: Kind(facts, row.Name) == "shadow",
                    IsVirtual: Kind(facts, row.Name) == "virtual"))
                .OrderByDescending(static x => x.TotalBytes)
                .ThenBy(static x => x.Name, StringComparer.Ordinal),
        ];
    }

    private static string? Kind(SqliteTableSizeFacts facts, string name) =>
        facts.TableKinds.TryGetValue(name, out string? kind) ? kind : null;

    private sealed class Row(string name)
    {
        public string Name { get; } = name;

        public long Own { get; set; }

        public long Index { get; set; }

        public int Indexes { get; set; }
    }
}
