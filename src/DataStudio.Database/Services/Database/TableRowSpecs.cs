namespace DataStudio.Database.Services.Database;

/// <summary>How one cell is read.</summary>
internal enum TableRowCellShape
{
    /// <summary>
    /// A small fixed-width scalar - an integer, a float, a boolean, a uuid, a timestamp - read as the value
    /// itself, because it cannot be large and the grid wants it typed (a timestamptz in the chosen zone).
    /// </summary>
    Native,

    /// <summary>Anything else, read as the first characters of its text form.</summary>
    Text,

    /// <summary><c>numeric</c> and <c>money</c>: text, exactly as Postgres prints it, shown as a number.</summary>
    Number,

    /// <summary><c>date</c>, <c>time</c>, <c>timetz</c>, <c>interval</c>: text, shown as a time.</summary>
    Temporal,

    /// <summary><c>json</c> and <c>jsonb</c>: the first characters of the text, under a larger cap.</summary>
    Json,

    /// <summary>An array: the first characters of its text form.</summary>
    Array,

    /// <summary><c>bytea</c>: the first bytes, and the octet length.</summary>
    Binary,
}

/// <summary>The caps one read applies: per cell, and over the whole read.</summary>
/// <remarks>
/// <para>
/// <b>Bytes, not characters.</b> Every text-form cap is a number of UTF-8 bytes of the text kept - what the
/// page holds and the circuit sends - never a number of characters, which is up to four times as many
/// bytes. The server cuts first, by characters (<c>substring</c> counts them, and slices a TOASTed value
/// rather than reading it whole), to one character past the cap; the reader then cuts that to the byte cap
/// on a character boundary, and anything it dropped is a cut.
/// </para>
/// <para>
/// <b>And a budget for the whole read.</b> A page of 500 rows of twenty wide columns is 40 MB of cells even
/// when each is capped. Once the cells read so far hold <see cref="Budget" /> bytes, every further cell is
/// cut to <see cref="OverBudget" /> bytes and marked cut - its whole value is still one expansion away.
/// </para>
/// </remarks>
/// <param name="Text">How many bytes of a text-form cell are kept.</param>
/// <param name="Json">How many bytes of a <c>json</c>/<c>jsonb</c> cell are kept.</param>
/// <param name="Binary">How many bytes of a <c>bytea</c> cell are kept.</param>
/// <param name="Budget">How many bytes of cell text one read keeps before it starts cutting every cell short.</param>
/// <param name="OverBudget">How many bytes a cell keeps once the budget is spent.</param>
internal sealed record TableRowCaps(int Text, int Json, int Binary, int Budget = int.MaxValue, int OverBudget = 64)
{
    /// <summary>
    /// A grid cell: a kilobyte of text, four of JSON, sixty-four bytes of binary - and a mebibyte for the
    /// whole page, past which cells keep sixty-four bytes.
    /// </summary>
    public static TableRowCaps List { get; } = new(1024, 4 * 1024, 64, 1024 * 1024, 64);

    /// <summary>
    /// Row detail: 256 KB of text or JSON per cell, four kilobytes of binary - and two mebibytes for the whole
    /// row, past which cells keep 256 bytes.
    /// </summary>
    public static TableRowCaps Detail { get; } = new(256 * 1024, 256 * 1024, 4 * 1024, 2 * 1024 * 1024, 256);
}

/// <summary>One column to read: the catalog's name and its type.</summary>
/// <param name="Name">The column, as the catalog spells it.</param>
/// <param name="Type">Its type, as the engine's catalog spells it (Postgres: <c>format_type</c>).</param>
internal sealed record TableRowColumnRead(string Name, string Type);

/// <summary>Everything one page read is built from.</summary>
internal sealed record TableRowListSpec
{
    /// <summary>The relation's schema, as the catalog spells it.</summary>
    public required string Schema { get; init; }

    /// <summary>The relation's name, as the catalog spells it.</summary>
    public required string Name { get; init; }

    /// <summary>The cells to read, in display order.</summary>
    public required IReadOnlyList<TableRowColumnRead> Columns { get; init; }

    /// <summary>How the page is walked.</summary>
    public required TableRowPagingMode Paging { get; init; }

    /// <summary>
    /// The row key's columns: read raw for every row, and the keyset (or the offset's tiebreak) when there
    /// is one. Empty for a relation with no key.
    /// </summary>
    public IReadOnlyList<string> KeyColumns { get; init; } = [];

    /// <summary>Whether to read <c>ctid::text</c> - a heap relation with no key.</summary>
    public bool SelectLocator { get; init; }

    /// <summary>
    /// For offset paging over a relation with neither a key nor a <c>ctid</c> (a view): the columns that
    /// make the order deterministic, after the sort column.
    /// </summary>
    public IReadOnlyList<string> TieBreakColumns { get; init; } = [];

    /// <summary>
    /// Whether an offset page of a table with no key comes in the order the rows are stored (<see cref="RowWalkCapabilities.UnkeyedInStoredOrder" />): it has no tie-break
    /// columns and no order, and is written as the locator walk is.
    /// </summary>
    public bool StoredOrder { get; init; }

    /// <summary>The sort column, or <see langword="null" /> for the key order.</summary>
    public string? SortColumn { get; init; }

    /// <summary>Whether the sort (or the key order) is descending.</summary>
    public bool Descending { get; init; }

    /// <summary>Where a keyset walk continues from.</summary>
    public TableRowCursor? Cursor { get; init; }

    /// <summary>The offset, for offset paging.</summary>
    public int Offset { get; init; }

    /// <summary>The rows the page shows; one more is asked for, to know whether there is a next page.</summary>
    public required int PageSize { get; init; }

    /// <summary>The filter, resolved.</summary>
    public IReadOnlyList<RowFilterTerm> Filter { get; init; } = [];

    /// <summary>The cell caps.</summary>
    public TableRowCaps Caps { get; init; } = TableRowCaps.List;
}
