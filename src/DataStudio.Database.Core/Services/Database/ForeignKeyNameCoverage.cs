namespace DataStudio.Database.Services.Database;

/// <summary>One index on a foreign key's own table, as <see cref="ForeignKeyNameCoverage" /> reads it: its key columns by name.</summary>
/// <param name="KeyColumns">The index's key columns in index order, with <see langword="null" /> for an expression.</param>
/// <param name="IsValid">Whether the engine maintains and uses it.</param>
/// <param name="IsPartial">Whether it has a predicate: a partial index holds only the rows its <c>WHERE</c> admits.</param>
/// <param name="NotNullColumns">
/// For a partial index, the columns its predicate tests and nothing else does, each only for <c>IS NOT NULL</c>, alone or joined with <c>AND</c>;
/// <see langword="null" /> without a predicate, or when the predicate says anything else or was not read.
/// </param>
internal sealed record CoveringIndexColumns(IReadOnlyList<string?> KeyColumns, bool IsValid, bool IsPartial, IReadOnlyList<string>? NotNullColumns = null);

/// <summary>
/// Whether an index lets the engine find the rows that point at a referenced row without reading the whole referencing table - the rule of the engines that
/// judge it over attribute numbers, over column <em>names</em>, for an engine whose catalog gives indexes by name.
/// </summary>
/// <remarks>
/// <b>The rule.</b> A valid index, not partial unless its predicate only tests the key's own columns for <c>IS NOT NULL</c> (the lookup's equality never matches
/// a NULL, so the engine uses it: #177), whose leading key columns are exactly the key's columns, in any order, covers it; one whose first key column
/// is one of the key's columns serves it in part. The predicate is always judged against the whole key. The database browser's Keys badge says "no index covers" only when neither holds. Names compare ignoring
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
            if (!Usable(index, key) || index.KeyColumns.Count < key.Count)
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

        return candidates.Any(x => Usable(x, key) && x.KeyColumns.Count > 0 && x.KeyColumns[0] is { } first && key.Contains(first));
    }

    /// <summary>Valid, and not partial unless the predicate only tests columns of the whole key for <c>IS NOT NULL</c>.</summary>
    private static bool Usable(CoveringIndexColumns index, HashSet<string> wholeKey) =>
        index.IsValid
        && (!index.IsPartial || (index.NotNullColumns is { Count: > 0 } tested && tested.All(wholeKey.Contains)));
}
