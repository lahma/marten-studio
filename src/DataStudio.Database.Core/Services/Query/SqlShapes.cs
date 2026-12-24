using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Services.Query;

/// <summary>What a formatted cell is, so the grid can style it without re-inspecting the value.</summary>
internal enum SqlCellKind
{
    /// <summary>SQL <c>NULL</c> — drawn differently from an empty string, which is the point.</summary>
    Null,

    /// <summary>Anything textual.</summary>
    Text,

    /// <summary>Any numeric type.</summary>
    Number,

    /// <summary><c>boolean</c>.</summary>
    Boolean,

    /// <summary>A date, a time or a timestamp.</summary>
    Timestamp,

    /// <summary><c>json</c> or <c>jsonb</c> — the cell the JSON viewer can open.</summary>
    Json,

    /// <summary><c>bytea</c>, shown as <c>\x…</c> and a length.</summary>
    Binary,

    /// <summary>A database array.</summary>
    Array,

    /// <summary><c>uuid</c>.</summary>
    Uuid,
}

/// <summary>One formatted cell of a SQL console result.</summary>
/// <param name="Text">What to show.</param>
/// <param name="Kind">What it is.</param>
/// <param name="IsTruncated">Whether <paramref name="Text"/> is shorter than the value.</param>
/// <param name="FullLength">
/// The value's full length in characters (or bytes, for <see cref="SqlCellKind.Binary"/>), so the UI can
/// say how much it is not showing.
/// </param>
/// <param name="Exact">
/// The value at full precision where <paramref name="Text" /> is the engine's own, shorter print of it (an engine that prints a real to 15 digits), so that a link built from the cell names the value the row
/// holds. <see langword="null" /> for every other cell, and for every cell of an engine whose text is exact.
/// </param>
internal sealed record SqlCell(string Text, SqlCellKind Kind, bool IsTruncated, int FullLength, string? Exact = null)
{
    /// <summary>
    /// How the engine writes the value in a statement a person copies, where that is not the value's text in quotes; <see langword="null" /> means its text in quotes. Only
    /// the module that read the cell knows its column, so only it sets this, and its own writer of statements is what reads it.
    /// </summary>
    public string? Literal { get; init; }

    /// <summary>Whether the engine has no way to write the value in a statement, so that no statement is made of this cell.</summary>
    public bool HasNoLiteral { get; init; }

    /// <summary>The rendering of SQL <c>NULL</c>.</summary>
    public static SqlCell Null { get; } = new("NULL", SqlCellKind.Null, false, 0);
}

/// <summary>One column of a SQL console result.</summary>
/// <param name="Name">The column name as the database returned it.</param>
/// <param name="TypeName">The database's type name, shown in the grid header.</param>
internal sealed record SqlResultColumn(string Name, string TypeName)
{
    /// <summary>
    /// The pgvector type the column holds - <c>vector</c>, <c>halfvec</c> or <c>sparsevec</c>, owned by the <c>vector</c>
    /// extension - or <see langword="null" /> for any other column. Its cells are the text the database prints, so the grid can
    /// collapse them as the database browser does. The dimensions are not known here: a result column carries a type, not
    /// the declaration of a table's column.
    /// </summary>
    public PgVectorColumn? Vector { get; init; }
}

/// <summary>A database error, as values rather than as an exception.</summary>
/// <param name="SqlState">The engine's own code for it: a five-character SQLSTATE (<c>25006</c>, <c>57014</c>), or a result-code name where the engine has those.</param>
/// <param name="MessageText">The database's own message.</param>
/// <param name="Position">The one-based character position in the statement, or zero.</param>
/// <param name="Detail">The database's detail line, when there is one.</param>
/// <param name="Hint">The database's hint line, when there is one.</param>
internal sealed record SqlError(string SqlState, string MessageText, int Position, string? Detail, string? Hint);
