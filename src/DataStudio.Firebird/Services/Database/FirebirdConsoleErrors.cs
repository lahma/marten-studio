using System.Text;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What a person who typed a statement reads of what Firebird said: its own message and SQLSTATE, and the place it names turned into the editor's. A failure to reach the
/// database is a sentence of the studio's, which the caller writes: the server's words there can name a path.
/// </summary>
internal static class FirebirdConsoleErrors
{
    /// <summary>The reason of a statement refused because the catalog could not be read.</summary>
    internal const string CatalogUnreadableReason = "CatalogUnreadable";

    /// <summary>The SQLSTATE Firebird gives a statement it cancelled, which the studio's time limit is said under.</summary>
    internal const string TimedOutState = "HY008";

    /// <summary>The state of a failure the server gave no SQLSTATE for.</summary>
    internal const string NoState = "HY000";

    /// <summary>The longest message said: a token of a statement can be as long as the statement.</summary>
    private const int MaxMessageLength = 1000;

    private const int SyntaxAt = 335544634;
    private const int DsqlAt = 336397208;
    private const int UnexpectedEndAt = 335544851;

    /// <summary><c>isc_sqlerr</c>: the SQL error code follows it.</summary>
    private const int SqlErrorCode = 335544436;

    /// <summary>The error a statement's own failure is.</summary>
    /// <param name="exception">What preparing, running or reading it threw.</param>
    /// <param name="statement">The statement as sent, which a place is counted in.</param>
    /// <param name="server">The server's version.</param>
    public static SqlError From(Exception exception, string statement, Version server)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(server);

        if (exception is not FbException firebird)
        {
            // The provider could not decode what came back, or failed in another way: its words are not the server's, so only the type is said.
            return new SqlError(NoState, FirebirdWords.ConsoleAnswerUnreadable(exception.GetType().Name, server.Major), 0, null, null);
        }

        int[] numbers = [.. firebird.Errors.Cast<FbError>().Select(static x => x.Number)];
        int code = Array.IndexOf(numbers, SqlErrorCode);

        return new SqlError(
            string.IsNullOrEmpty(firebird.SQLSTATE) ? NoState : firebird.SQLSTATE,
            Message(firebird.Message),
            OffsetOf(numbers, statement) + 1,
            code >= 0 && code + 1 < numbers.Length ? FirebirdWords.ConsoleSqlErrorCode(numbers[code + 1]) : null,
            null);
    }

    /// <summary>The error a statement the time limit ended is.</summary>
    /// <param name="message">The reader's sentence, which names the limit and the option.</param>
    public static SqlError TimedOut(string message) => new(TimedOutState, message, 0, null, null);

    /// <summary>Whether the failure is the connection rather than the statement.</summary>
    public static bool IsConnectionLost(Exception exception) =>
        exception is FbException && FirebirdEngine.Instance.ClassifyScopeFailure(exception).Kind == DatabaseEngineFailure.Unreachable;

    /// <summary>
    /// Where in <paramref name="statement" /> the server's error numbers point, zero-based, or <c>-1</c>: a line and a column follow the code of a syntax error, of an
    /// unknown name and of an unexpected end.
    /// </summary>
    internal static int OffsetOf(IReadOnlyList<int> numbers, string statement)
    {
        for (int i = 0; i + 2 < numbers.Count; i++)
        {
            if (numbers[i] is SyntaxAt or DsqlAt or UnexpectedEndAt)
            {
                return OffsetOf(statement, numbers[i + 1], numbers[i + 2]);
            }
        }

        return -1;
    }

    /// <summary>
    /// The character offset of the one-based <paramref name="line" /> and <paramref name="column" />, the column counted in UTF-8 bytes as the server counts it, or
    /// <c>-1</c> when the statement has no such place: after an unterminated string the server's numbers are not a place at all.
    /// </summary>
    internal static int OffsetOf(string statement, int line, int column)
    {
        if (line < 1 || column < 1)
        {
            return -1;
        }

        int start = 0;

        for (int i = 1; i < line; i++)
        {
            int end = statement.IndexOf('\n', start);

            if (end < 0)
            {
                return -1;
            }

            start = end + 1;
        }

        int lineEnd = statement.IndexOf('\n', start) is var found && found >= 0 ? found : statement.Length;
        int wanted = column - 1;
        int bytes = 0;
        int offset = start;

        while (offset < lineEnd && bytes < wanted)
        {
            Rune.DecodeFromUtf16(statement.AsSpan(offset), out Rune rune, out int consumed);
            bytes += rune.Utf8SequenceLength;
            offset += consumed;
        }

        return bytes == wanted ? offset : -1;
    }

    /// <summary>The server's message on one line and bounded.</summary>
    private static string Message(string message)
    {
        string line = string.Join("; ", message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return line.Length <= MaxMessageLength ? line : line[..MaxMessageLength] + "…";
    }
}
