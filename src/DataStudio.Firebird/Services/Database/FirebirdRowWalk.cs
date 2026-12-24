using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What Firebird says about walking one relation (<see cref="RowWalkCapabilities" />). A page can start after the last row shown only where the server's order and its
/// comparisons agree; where they do not, the order is paged by offset, which returns every row once and costs nothing more, Firebird sorting the whole result for such a
/// page either way.
/// </summary>
/// <remarks>
/// <para>
/// They disagree for text under a collation that ignores case or accents (<c>order by</c> tells <c>abc</c> from <c>ABC</c> and <c>=</c> does not), for text that ends in a
/// character below a space, for <c>NaN</c> and the infinities (measured on 3.0.14, 4.0.7 and 5.0.4). A text key that ends in such a character still loses rows in a walk by
/// key: there is no cheap test of it, and the page goes by offset where the visitor asks.
/// </para>
/// <para>
/// <b>An index serves one order.</b> A Firebird index is walked in the direction it is declared, so only the key's own order in that direction needs no sort.
/// </para>
/// </remarks>
internal static class FirebirdRowWalk
{
    /// <summary>The walk of one relation.</summary>
    /// <param name="columns">The relation's columns.</param>
    /// <param name="rowKey">Its row key, or <see langword="null" /> when it has none.</param>
    /// <param name="view">Whether it is a view, whose rows have no order of their own and whose indexes are its tables'.</param>
    /// <param name="facts">What the catalog says of its columns, or <see langword="null" />.</param>
    /// <param name="serverMajor">The server's major version.</param>
    public static RowWalkCapabilities Of(
        IReadOnlyList<DatabaseColumnInfo> columns,
        DatabaseRowKey? rowKey,
        bool view,
        FirebirdRelationFacts? facts,
        int serverMajor)
    {
        ArgumentNullException.ThrowIfNull(columns);

        FirebirdColumnFacts Of(string name) => facts?.Columns.GetValueOrDefault(name) ?? new FirebirdColumnFacts(name, FirebirdColumnKind.Other);

        string? key = rowKey is null ? null : KeyUnplaced([.. rowKey.Columns.Select(Of)]);
        Dictionary<string, string>? sorts = null;

        if (rowKey is not null)
        {
            sorts = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (DatabaseColumnInfo column in columns.Where(static x => x.Sortable && x.Quotable))
            {
                if ((SortUnplaced(Of(column.Name)) ?? key) is { } why)
                {
                    sorts[column.Name] = FirebirdWords.SortByOffset(column.Name, why);
                }
            }
        }

        bool descending = rowKey is not null && facts?.DescendingIndexes.Contains(rowKey.IndexName) == true;

        // A table with no key is walked by its record keys from Firebird 4.0, forwards and unsorted: 3.0 loses and repeats rows in that walk, and order by the key does
        // not walk by it on 4.0 and later. Read without an order, such a table comes as it is stored, on every version.
        return new RowWalkCapabilities(
            KeysetOnLocator: serverMajor >= 4,
            serverMajor >= 4 ? FirebirdWords.NoKeySortedPaging : FirebirdWords.NoKeyPagingBeforeFour,
            LocatorWalksOnly: true)
        {
            UnplacedKeyOrder = key is null ? null : FirebirdWords.KeyOrderByOffset(key),
            UnplacedSorts = sorts,
            ServedOrders = view ? null : new RowServedOrders(rowKey is not null && !descending, descending, FirebirdWords.OrderNotServed),
            UnkeyedInStoredOrder = !view,
            UnservedOperators = view ? null : new Dictionary<RowFilterOperator, string> { [RowFilterOperator.IsNotNull] = FirebirdWords.NotNullNotServed },
        };
    }

    /// <summary>Why a page in the key's order cannot start after a row, or <see langword="null" /> where it can.</summary>
    private static string? KeyUnplaced(IReadOnlyList<FirebirdColumnFacts> key)
    {
        if (key.Any(static x => x.Digits is not null))
        {
            return FirebirdWords.KeyHasDecimalFloat;
        }

        if (key.Any(static x => x.Kind is FirebirdColumnKind.Single or FirebirdColumnKind.Double && !x.FixedInDialect1))
        {
            return FirebirdWords.KeyHasFloating;
        }

        // One column that ignores case holds no two equal values, so its order and its comparisons agree.
        return key.Count > 1 && key.Any(static x => x.CaseBlind) ? FirebirdWords.KeyIgnoresCase : null;
    }

    /// <summary>Why a sort by the column cannot go on from a row, or <see langword="null" /> for a number, a date, a time or a boolean.</summary>
    private static string? SortUnplaced(FirebirdColumnFacts column) => column switch
    {
        { Kind: FirebirdColumnKind.Exact, Digits: null } or { Kind: FirebirdColumnKind.Temporal or FirebirdColumnKind.Boolean } or { FixedInDialect1: true } => null,
        { Kind: FirebirdColumnKind.Exact or FirebirdColumnKind.Single or FirebirdColumnKind.Double } => FirebirdWords.SortByFloating,
        { Kind: FirebirdColumnKind.Text or FirebirdColumnKind.NoneText or FirebirdColumnKind.TextBlob or FirebirdColumnKind.NoneTextBlob } => FirebirdWords.SortByText,
        _ => FirebirdWords.SortByOther,
    };
}
