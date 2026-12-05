using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// What SQLite says about itself to the database kit's services (<see cref="IDatabaseEngine" />): how its exceptions read - by result code, never by its own message, which can
/// carry a path or a name no gate has masked - which schema is its own, what an identifier it can quote is, and how a row with no key is told from the others: by its
/// <c>rowid</c>.
/// </summary>
/// <remarks>
/// Registered by the SQLite module's registration, with its catalog source and its row source: one per process (D51). There is no reading role in SQLite (<see cref="ReadIdentity" />
/// is empty), so no sentence names one.
/// </remarks>
internal sealed class SqliteEngine : IDatabaseEngine
{
    /// <summary>The row id: what a table with a row id and no primary key is walked and read by.</summary>
    internal static readonly RowLocator RowId = new(
        SqliteRowQueryBuilder.Locator,
        Stable: false,
        "VACUUM may renumber the rowids of a table with no INTEGER PRIMARY KEY, so a link to this row is only good until then.",
        OpensRows: true);

    /// <summary>The one instance: it holds no state.</summary>
    public static SqliteEngine Instance { get; } = new();

    /// <inheritdoc />
    public string ReadIdentity => string.Empty;

    /// <inheritdoc />
    public string LocatorName => RowId.Name;

    /// <inheritdoc />
    public bool IsSystemSchema(string schema) => SqliteDescriptor.IsSystemSchema(schema);

    /// <inheritdoc />
    public bool IsQuotable(string? name) => SqliteSqlText.Quote(name) is not null;

    /// <inheritdoc />
    public bool IsCatalogFailure(Exception exception) =>
        exception is SqliteException or InvalidOperationException or TimeoutException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public string DescribeCatalogFailure(Exception exception, IReadOnlySet<string>? withheldSchemas)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            SqliteException sqlite => SqliteText.Instance.HostRefusedReadCode(CodeName(sqlite)),
            StudioSourceTimeoutException or SqliteCatalogUnsupportedException => exception.Message,
            _ => StudioLogValue.CapText(exception.Message) ?? string.Empty,
        };
    }

    /// <inheritdoc />
    public string? DescribeEngineFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is SqliteException sqlite ? SqliteText.Instance.HostRefusedReadCode(CodeName(sqlite)) : null;
    }

    /// <inheritdoc />
    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas)
    {
        ArgumentNullException.ThrowIfNull(withheldSchemas);

        return string.IsNullOrEmpty(message) || withheldSchemas.Count == 0 ? message : WithheldNames.RedactText(message, withheldSchemas) ?? message;
    }

    /// <inheritdoc />
    public DatabaseEngineFailureInfo ClassifyScopeFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is SqliteException sqlite
            ? sqlite.SqliteErrorCode is SqliteResultCodes.CantOpen or SqliteResultCodes.NotADatabase or SqliteResultCodes.Corrupt
                ? new DatabaseEngineFailureInfo(DatabaseEngineFailure.Unreachable, string.Empty)
                : new DatabaseEngineFailureInfo(DatabaseEngineFailure.Refused, CodeName(sqlite))
            : DatabaseEngineFailureInfo.Other;
    }

    /// <inheritdoc />
    public bool IsKeyValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return SqliteValues.IsKey(key);
    }

    /// <inheritdoc />
    public KeyPresentation PresentKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        // A text that would read as a number or a blob in a filter is written in quotes there, so the filter finds the text and not the number.
        bool quote = key.StartsWith("t:", StringComparison.Ordinal) && SqliteValues.ReadsAsNumberOrBlob(key[2..]);

        return new KeyPresentation(SqliteValues.Present(key), quote);
    }

    /// <inheritdoc />
    public string? KeyFromCell(SqlCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        switch (cell.Kind)
        {
            case SqlCellKind.Null:
            case SqlCellKind.Binary:
                // A blob's cell shows its first bytes and its length, never the value.
                return null;

            case SqlCellKind.Number:
            case SqlCellKind.Boolean:
                // A real carries its value at full precision beside the print, which keeps 15 digits.
                if (cell.Exact is { } exact)
                {
                    return "r:" + exact;
                }

                // What a cell of a number shows is SQLite's own print: an integer has no point, a real has one or an exponent.
                return long.TryParse(cell.Text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out long whole)
                    ? SqliteValues.Integer(whole)
                    : double.TryParse(cell.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double real)
                        ? SqliteValues.Real(real)
                        : null;

            default:
                return SqliteValues.Text(cell.Text);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// By the result code's name, as the row source says its failures (<c>SqliteRowSource.Describe</c>): a plain <c>SQLITE_ERROR</c> is told apart by the sentence, because SQLite says what
    /// changed under the page only in words, and the row source has already reduced those to three sentences of its own.
    /// </remarks>
    public string FailureTitle(TableRowError error, bool rowSecurity)
    {
        ArgumentNullException.ThrowIfNull(error);

        string code = error.SqlState;

        if (code.StartsWith("SQLITE_BUSY", StringComparison.Ordinal))
        {
            return "The database is busy";
        }

        if (code.StartsWith("SQLITE_LOCKED", StringComparison.Ordinal))
        {
            return "The table is locked";
        }

        if (code.StartsWith("SQLITE_INTERRUPT", StringComparison.Ordinal) || string.Equals(error.Sentence, SqliteWords.ReadTimedOut, StringComparison.Ordinal))
        {
            return "The read timed out";
        }

        if (code.StartsWith("SQLITE_AUTH", StringComparison.Ordinal))
        {
            return "The studio's read guard refused the statement";
        }

        if (code.StartsWith("SQLITE_TOOBIG", StringComparison.Ordinal))
        {
            return "A value is too large to read";
        }

        if (code.StartsWith("SQLITE_CORRUPT", StringComparison.Ordinal) || code.StartsWith("SQLITE_NOTADB", StringComparison.Ordinal))
        {
            return "The database file is damaged";
        }

        if (code.StartsWith("SQLITE_CANTOPEN", StringComparison.Ordinal))
        {
            return "The database file could not be opened";
        }

        if (code.StartsWith("SQLITE_ERROR", StringComparison.Ordinal))
        {
            if (string.Equals(error.Sentence, SqliteWords.ReadNoSuchRelation, StringComparison.Ordinal) || string.Equals(error.Sentence, SqliteWords.ReadNoSuchColumn, StringComparison.Ordinal))
            {
                return "The table changed under this page";
            }

            if (string.Equals(error.Sentence, SqliteWords.ReadNoSuchModule, StringComparison.Ordinal))
            {
                return "The virtual table's module is not built into this SQLite";
            }
        }

        return "The read failed";
    }

    /// <inheritdoc />
    public RowLocator? LocatorFor(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return relation.Kind == DatabaseObjectKind.Table && relation.Storage is { HasRowId: true } ? RowId : null;
    }

    /// <summary>The name of the result code <paramref name="exception" /> carries: <c>SQLITE_BUSY</c>.</summary>
    /// <param name="exception">The exception.</param>
    internal static string CodeName(SqliteException exception) => SqliteResultCodes.Name(exception.SqliteErrorCode, exception.SqliteExtendedErrorCode);
}
