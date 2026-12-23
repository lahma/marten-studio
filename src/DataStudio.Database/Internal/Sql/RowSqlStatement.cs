using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Internal.Sql;

/// <summary>What a bound value is for, which the module's command turns into its provider's parameter.</summary>
internal enum RowSqlParameterKind
{
    /// <summary>A number of rows, bytes or characters that fits an <see cref="int" />: a page, an offset, a cell's cap.</summary>
    Count,

    /// <summary>A number of rows that may not fit an <see cref="int" />.</summary>
    BigCount,

    /// <summary>A key, cursor or filter value, which the statement compares with a column.</summary>
    Key,

    /// <summary>A text the statement searches a column's text for.</summary>
    Text,
}

/// <summary>One parameter: its name, what it is for and its value. Values never reach the SQL text.</summary>
/// <param name="Name">The name, without the <c>@</c>.</param>
/// <param name="Kind">What the value is for.</param>
/// <param name="Value">The value, as the dialect bound it.</param>
internal sealed record RowSqlParameter(string Name, RowSqlParameterKind Kind, object Value);

/// <summary>A relation as the catalog spells it.</summary>
/// <param name="Schema">The schema.</param>
/// <param name="Name">The name.</param>
internal readonly record struct RowSqlRelation(string Schema, string Name);

/// <summary>What a reader of a built statement needs to know about its select list.</summary>
/// <typeparam name="TCell">Where one cell's expressions are, which only the module that wrote them knows.</typeparam>
/// <param name="KeyColumns">The row key's columns, in key order.</param>
/// <param name="KeyOrdinals">The text of each of <paramref name="KeyColumns" />.</param>
/// <param name="SortOrdinal">The text of the sort column, or <c>-1</c>.</param>
/// <param name="LocatorOrdinal">The text of the row's locator, or <c>-1</c>.</param>
/// <param name="Cells">The cells, in display order.</param>
/// <param name="ValueOrdinals">For the key read of <see cref="RowSqlBuilder{TCell}.BuildKeyRead" />, the text of each wanted column.</param>
internal sealed record RowSqlLayout<TCell>(
    IReadOnlyList<string> KeyColumns,
    IReadOnlyList<int> KeyOrdinals,
    int SortOrdinal,
    int LocatorOrdinal,
    IReadOnlyList<TCell> Cells,
    IReadOnlyList<int> ValueOrdinals)
{
    /// <summary>A statement with nothing to lay out - a count, an existence check.</summary>
    public static RowSqlLayout<TCell> Scalar { get; } = new([], [], -1, -1, [], []);
}

/// <summary>A built statement: its text, its parameters, and where its columns are.</summary>
/// <typeparam name="TCell">Where one cell's expressions are.</typeparam>
/// <param name="Sql">The exact text sent - the "Show SQL" disclosure's.</param>
/// <param name="Parameters">The parameters.</param>
/// <param name="Layout">Where each part of a row is.</param>
internal sealed record RowSqlStatement<TCell>(string Sql, IReadOnlyList<RowSqlParameter> Parameters, RowSqlLayout<TCell> Layout) : IRowStatement
{
    /// <summary>The parameter names as the SQL spells them - what "Show SQL" shows, never the values.</summary>
    public IReadOnlyList<string> ParameterNames => [.. Parameters.Select(static x => "@" + x.Name)];

    /// <inheritdoc />
    public IEnumerable<string?> BoundText => Parameters.Select(static x => x.Value as string);
}
