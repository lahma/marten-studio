namespace DataStudio.Database.Services.Database;

/// <summary>One index on a foreign key's own table, as <see cref="ForeignKeyNameCoverage" /> reads it: its key columns by name.</summary>
/// <param name="KeyColumns">The index's key columns in index order, with <see langword="null" /> for an expression.</param>
/// <param name="IsValid">Whether the engine maintains and uses it.</param>
/// <param name="IsPartial">Whether it has a predicate: a partial index holds only the rows its <c>WHERE</c> admits.</param>
internal sealed record CoveringIndexColumns(IReadOnlyList<string?> KeyColumns, bool IsValid, bool IsPartial);

/// <summary>
/// Whether an index lets the engine find the rows that point at a referenced row without reading the whole referencing table - the rule of the engines that
/// judge it over attribute numbers, over column <em>names</em>, for an engine whose catalog gives indexes by name.
/// </summary>
/// <remarks>
/// <b>The rule.</b> A valid, non-partial index whose leading key columns are exactly the key's columns, in any order, covers it; one whose first key column
/// is one of the key's columns serves it in part. The database browser's Keys badge says "no index covers" only when neither holds. Names compare ignoring
/// ASCII case, as a case-insensitive catalog compares them; an expression in the leading columns is not one of the key's columns.
/// </remarks>
internal static class ForeignKeyNameCoverage
{
    /// <summary>Whether some usable index leads with every one of <paramref name="keyColumns" />.</summary>
    /// <param name="keyColumns">The foreign key's columns.</param>
    /// <param name="indexes">The indexes on the table itself.</param>
    public static bool IsCovered(IReadOnlyList<string> keyColumns, IEnumerable<CoveringIndexColumns> indexes)
    {
        ArgumentNullException.ThrowIfNull(keyColumns);
        ArgumentNullException.ThrowIfNull(indexes);

        if (keyColumns.Count == 0)
        {
            return true;
        }

        HashSet<string> key = new(keyColumns, StringComparer.OrdinalIgnoreCase);

        foreach (CoveringIndexColumns index in indexes)
        {
            if (!Usable(index) || index.KeyColumns.Count < key.Count)
            {
                continue;
            }

            List<string?> leading = [.. index.KeyColumns.Take(key.Count)];

            if (leading.All(static x => x is not null) && key.SetEquals(leading!) && leading.Distinct(StringComparer.OrdinalIgnoreCase).Count() == key.Count)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether any usable index serves the lookup at all - covers it or leads with one of its columns: <see langword="false" /> only when the lookup reads the
    /// whole table, which is what <see cref="CatalogForeignKey.Covered" /> says.
    /// </summary>
    /// <param name="keyColumns">The foreign key's columns.</param>
    /// <param name="indexes">The indexes on the table itself.</param>
    public static bool IsServed(IReadOnlyList<string> keyColumns, IEnumerable<CoveringIndexColumns> indexes)
    {
        ArgumentNullException.ThrowIfNull(keyColumns);
        ArgumentNullException.ThrowIfNull(indexes);

        IReadOnlyList<CoveringIndexColumns> candidates = [.. indexes];

        if (IsCovered(keyColumns, candidates))
        {
            return true;
        }

        HashSet<string> key = new(keyColumns, StringComparer.OrdinalIgnoreCase);

        return candidates.Any(x => Usable(x) && x.KeyColumns.Count > 0 && x.KeyColumns[0] is { } first && key.Contains(first));
    }

    private static bool Usable(CoveringIndexColumns index) => index.IsValid && !index.IsPartial;
}
