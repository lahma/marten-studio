using System.Globalization;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// SQLite's result codes by name: the text a page says in place of SQLite's own message (which can carry a path or a name no gate has masked), and what the kit logs as the
/// engine's code (<c>TableRowError.SqlState</c>, event 9237's <c>{SqlState}</c>).
/// </summary>
internal static class SqliteResultCodes
{
    /// <summary><c>SQLITE_ERROR</c>.</summary>
    internal const int Error = 1;

    /// <summary><c>SQLITE_BUSY</c>.</summary>
    internal const int Busy = 5;

    /// <summary><c>SQLITE_LOCKED</c>.</summary>
    internal const int Locked = 6;

    /// <summary><c>SQLITE_INTERRUPT</c>: what the runner raises to stop a statement, on cancellation or when the budget runs out.</summary>
    internal const int Interrupt = 9;

    /// <summary><c>SQLITE_CORRUPT</c>.</summary>
    internal const int Corrupt = 11;

    /// <summary><c>SQLITE_CANTOPEN</c>.</summary>
    internal const int CantOpen = 14;

    /// <summary><c>SQLITE_TOOBIG</c>.</summary>
    internal const int TooBig = 18;

    /// <summary><c>SQLITE_AUTH</c>: the studio's own authorizer refused the statement.</summary>
    internal const int Auth = 23;

    /// <summary><c>SQLITE_NOTADB</c>.</summary>
    internal const int NotADatabase = 26;

    private static readonly Dictionary<int, string> Primary = new()
    {
        [1] = "SQLITE_ERROR",
        [2] = "SQLITE_INTERNAL",
        [3] = "SQLITE_PERM",
        [4] = "SQLITE_ABORT",
        [5] = "SQLITE_BUSY",
        [6] = "SQLITE_LOCKED",
        [7] = "SQLITE_NOMEM",
        [8] = "SQLITE_READONLY",
        [9] = "SQLITE_INTERRUPT",
        [10] = "SQLITE_IOERR",
        [11] = "SQLITE_CORRUPT",
        [12] = "SQLITE_NOTFOUND",
        [13] = "SQLITE_FULL",
        [14] = "SQLITE_CANTOPEN",
        [15] = "SQLITE_PROTOCOL",
        [16] = "SQLITE_EMPTY",
        [17] = "SQLITE_SCHEMA",
        [18] = "SQLITE_TOOBIG",
        [19] = "SQLITE_CONSTRAINT",
        [20] = "SQLITE_MISMATCH",
        [21] = "SQLITE_MISUSE",
        [22] = "SQLITE_NOLFS",
        [23] = "SQLITE_AUTH",
        [24] = "SQLITE_FORMAT",
        [25] = "SQLITE_RANGE",
        [26] = "SQLITE_NOTADB",
    };

    private static readonly Dictionary<int, string> Extended = new()
    {
        [261] = "SQLITE_BUSY_RECOVERY",
        [262] = "SQLITE_LOCKED_SHAREDCACHE",
        [517] = "SQLITE_BUSY_SNAPSHOT",
        [773] = "SQLITE_BUSY_TIMEOUT",
        [516] = "SQLITE_LOCKED_VTAB",
    };

    /// <summary>The name of a result code: the extended one when SQLite gave one it names here, else the primary one, else the number.</summary>
    /// <param name="primary">The primary result code.</param>
    /// <param name="extended">The extended result code.</param>
    public static string Name(int primary, int extended) =>
        Extended.TryGetValue(extended, out string? exact)
            ? exact
            : Primary.TryGetValue(primary, out string? name)
                ? name
                : "SQLITE_" + primary.ToString(CultureInfo.InvariantCulture);
}
