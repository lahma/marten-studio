using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// What a person who typed a statement reads of what SQLite said (D52): SQLite's own message where it is the visitor's own words - a syntax error, a table that is not there, the
/// guard's refusal, a value too large - and a sentence of the studio's where a path or a name nothing has masked could ride in it. <c>RunSql</c> is not limited by
/// <c>BrowsableSchemas</c> (D27), so the first is no more than the visitor's own statement shows; the row source never says SQLite's message, and this is the one place that does.
/// </summary>
internal static class SqliteConsoleErrors
{
    /// <summary>The longest message of SQLite's that is said: a token of a statement can be as long as the statement.</summary>
    private const int MaxMessageLength = 1000;

    private const int IoError = 10;

    /// <summary>The error a result code <paramref name="resultCode" /> is, with <paramref name="message" /> SQLite's own text.</summary>
    /// <param name="resultCode">The result code, primary or extended.</param>
    /// <param name="message">What <c>sqlite3_errmsg</c> said.</param>
    public static SqlError From(int resultCode, string? message)
    {
        int primary = resultCode & 0xFF;

        // SQLite answers a function the authorizer denied (load_extension) with a plain SQLITE_ERROR and the words "not authorized to use function": it is the guard's refusal all the same, and
        // reads as one.
        if (primary == SqliteResultCodes.Error && message is not null && message.StartsWith("not authorized", StringComparison.OrdinalIgnoreCase))
        {
            primary = SqliteResultCodes.Auth;
            resultCode = SqliteResultCodes.Auth;
        }

        string state = SqliteResultCodes.Name(primary, resultCode);

        // The console's own limits (SqliteConsoleRunner) are answered by SQLite as a plain error or TOOBIG with words of its own; the message is read to choose the studio's sentence, never said.
        if (primary == SqliteResultCodes.Error && message is not null && message.Contains("too many columns", StringComparison.OrdinalIgnoreCase))
        {
            return new SqlError(Internal.Sql.SqliteConsoleRunner.TooManyColumnsState, SqliteWords.ConsoleTooManyColumns(Internal.Sql.SqliteConsoleRunner.MaxResultColumns), 0, null, null);
        }

        return new SqlError(state, Says(primary, message) ?? Sentence(primary, state), 0, null, null);
    }

    /// <summary>The error a connection that could not be opened is: a sentence only, whatever SQLite said.</summary>
    /// <param name="resultCode">The result code, primary or extended.</param>
    public static SqlError FromConnection(int resultCode)
    {
        string state = SqliteResultCodes.Name(resultCode & 0xFF, resultCode);

        return new SqlError(state, SqliteWords.ConsoleConnectionFailed(state), 0, null, null);
    }

    /// <summary>The error a statement SQLite would not prepare for its length is: longer than the console reads, or holding a literal longer than the value limit.</summary>
    public static SqlError StatementTooLong() =>
        new(Internal.Sql.SqliteConsoleRunner.StatementTooLongState, SqliteWords.ConsoleStatementTooLong(Internal.Sql.SqliteConsoleRunner.MaxSqlBytes, Internal.Sql.SqliteConsoleRunner.MaxValueBytes), 0, null, null);

    /// <summary>The error a statement the budget stopped is.</summary>
    /// <param name="timeout">The budget.</param>
    public static SqlError TimedOut(TimeSpan timeout) =>
        new(SqliteResultCodes.Name(SqliteResultCodes.Interrupt, SqliteResultCodes.Interrupt), SqliteWords.ConsoleInterrupted(Seconds(timeout)), 0, null, null);

    /// <summary>The headline above an error's own message, or <see langword="null" /> when the message says it all.</summary>
    /// <param name="error">What the engine said.</param>
    /// <param name="timeout">The budget the statement ran under.</param>
    /// <param name="text">The module's words, for the option a sentence names.</param>
    public static string? Describe(SqlError error, TimeSpan timeout, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(text);

        return error.SqlState switch
        {
            // A write the authorizer denied, or a transaction that would take the write lock (BEGIN IMMEDIATE, refused as read-only): the guard says no.
            "SQLITE_AUTH" or "SQLITE_READONLY" => SqliteWords.ConsoleRefusedByGuard,
            "SQLITE_INTERRUPT" => SqliteWords.ConsoleTimedOut(text.OptionName("QueryTimeout"), Seconds(timeout)),
            "SQLITE_TOOBIG" => SqliteWords.ConsoleValueTooLarge,
            _ => null,
        };
    }

    private static string? Says(int primary, string? message)
    {
        if (primary is not (SqliteResultCodes.Error or SqliteResultCodes.Auth or SqliteResultCodes.Interrupt or SqliteResultCodes.TooBig) || string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        return message.Length <= MaxMessageLength ? message : message[..MaxMessageLength] + "…";
    }

    private static string Sentence(int primary, string state) => primary switch
    {
        SqliteResultCodes.CantOpen => SqliteWords.ReadCannotOpen,
        SqliteResultCodes.NotADatabase or SqliteResultCodes.Corrupt => SqliteWords.ReadDamaged,
        SqliteResultCodes.Busy => SqliteWords.ReadBusy(Seconds(TimeSpan.FromSeconds(Internal.Sql.SqliteReadConnection.BusyTimeoutSeconds))),
        SqliteResultCodes.Locked => SqliteWords.ReadLocked,
        IoError => SqliteWords.ConsoleIoError,
        _ => SqliteWords.ConsoleStatementFailed(state),
    };

    private static string Seconds(TimeSpan span) => Internal.Sql.SqliteReadConnection.Seconds(span);
}
