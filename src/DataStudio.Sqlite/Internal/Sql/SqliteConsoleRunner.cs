using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// Runs the one statement of the SQLite console on the raw API, on the worker thread of <see cref="SqliteStatementRunner" /> and the connection it hands over (D52): the
/// statement is prepared under the authorizer, SQLite's own <em>tail</em> says whether anything follows it, and its rows are read one at a time, typed per value, capped before a
/// value is copied.
/// </summary>
/// <remarks>
/// <para>
/// <b>The studio never splits the text.</b> <c>sqlite3_prepare_v2</c> prepares the first statement and answers the rest of the text as its tail; the tail is prepared too and must
/// come back with no statement (only whitespace, comments and semicolons). A second statement that is itself refused by the authorizer, or does not parse, is still a second
/// statement: it is never run and never read, and nothing has stepped.
/// </para>
/// <para>
/// <b>What a statement the guard refuses looks like.</b> The authorizer runs when SQLite prepares, so a write, an <c>ATTACH</c>, a writing pragma, <c>load_extension()</c> and an
/// <c>EXPLAIN QUERY PLAN</c> of any of them answer <c>SQLITE_AUTH</c> from the prepare, before a statement exists: the result is an error value and nothing ran. <c>VACUUM</c> and
/// <c>VACUUM INTO</c> are the exception: they prepare, and are refused at their first step by the <c>ATTACH</c> they run inside (measured: no file is written). Only an interrupt is
/// thrown, so that the runner can tell the caller's cancellation from the budget.
/// </para>
/// <para>
/// <b>One row is bounded in memory by the limits below, and not by the budget.</b> SQLite builds every column of a row before <c>sqlite3_step</c> returns it, and an interrupt is only
/// looked for between jumps, so no budget stops a row part-built: a statement of a few bytes can ask the host's own process for a gigabyte (REVIEW-2H, F1). Three limits are
/// set on this call's connection - the console's, which dies with the call; the browser's connection keeps its own - and a result with too many columns is refused after the prepare.
/// </para>
/// <para>
/// <b>The work finishes inside the delegate.</b> Every statement is finalized before it returns, and what it returns is plain data.
/// </para>
/// </remarks>
internal static class SqliteConsoleRunner
{
    /// <summary>The state of the error a text with a second statement answers: not SQLite's.</summary>
    internal const string OneStatementState = "ONE_STATEMENT";

    /// <summary>The state of the error a text with no statement in it answers: not SQLite's.</summary>
    internal const string NoStatementState = "NO_STATEMENT";

    /// <summary>The state of the error a statement with too many result columns answers: not SQLite's.</summary>
    internal const string TooManyColumnsState = "TOO_MANY_COLUMNS";

    /// <summary>
    /// <c>SQLITE_LIMIT_LENGTH</c> of the console's connection, in bytes: 1 MiB. No string, blob or row the console builds or reads is longer, so one column costs at most this much of the host's
    /// memory, and a stored value above it is not selected in the console (<c>length()</c> and <c>substr()</c> still work on it; the browser's connection keeps its 64 MiB, D52). The console
    /// shows at most 1,024 characters, 4 KB of JSON or 32 blob bytes of any value, so nothing it shows needs more.
    /// </summary>
    internal const int MaxValueBytes = 1024 * 1024;

    /// <summary>
    /// <c>SQLITE_LIMIT_FUNCTION_ARG</c> of the console's connection: 127, SQLite's long-standing default, so any schema that loads on an older SQLite still loads here (a generated
    /// column's expression is checked against it when the schema is read), while an expression of a statement a visitor types is held to it.
    /// </summary>
    internal const int MaxFunctionArguments = 127;

    /// <summary>
    /// The most columns a console result may have: 100, checked with <c>sqlite3_column_count</c> after the prepare and before the first step. It is not <c>SQLITE_LIMIT_COLUMN</c>, which SQLite
    /// also checks while it reads the host's own schema, so a lower one would make every console statement fail on a table with more columns than the limit.
    /// </summary>
    internal const int MaxResultColumns = 100;

    private const int Ok = 0;
    private const int Row = 100;
    private const int Done = 101;
    private const int Interrupted = 9;

    /// <summary>
    /// Runs <paramref name="sent" /> on <paramref name="connection" />.
    /// </summary>
    /// <param name="connection">The guarded connection of the runner's call.</param>
    /// <param name="sent">The statement as sent: the typed text, behind the Explain prefix when a button asked for one.</param>
    /// <param name="limits">The row cap and the cell caps.</param>
    /// <exception cref="SqliteException">SQLite stopped the statement with <c>SQLITE_INTERRUPT</c>: the runner turns it into the caller's cancellation or the budget.</exception>
    public static ConsoleOutcome Run(SqliteConnection connection, string sent, ConsoleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(limits);

        sqlite3 db = connection.Handle ?? throw new InvalidOperationException("The connection is not open.");
        Stopwatch watch = Stopwatch.StartNew();
        sqlite3_stmt? statement = null;
        sqlite3_stmt? next = null;

        try
        {
            // Before anything is prepared: the schema is read on the first prepare, and the limits are the console's from then on.
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_LENGTH, MaxValueBytes);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_FUNCTION_ARG, MaxFunctionArguments);

            int rc = raw.sqlite3_prepare_v2(db, sent, out statement, out string tail);

            if (rc != Ok)
            {
                return Failed(db, rc, watch);
            }

            if (statement is null || statement.IsInvalid)
            {
                return Failed(new SqlError(NoStatementState, SqliteWords.ConsoleNoStatement, 0, null, null), watch);
            }

            // Before the tail is asked and before anything steps: a row of this many columns is the memory the limits above multiply.
            int columns = raw.sqlite3_column_count(statement);

            if (columns > MaxResultColumns)
            {
                return Failed(new SqlError(TooManyColumnsState, SqliteWords.ConsoleTooManyColumns(columns, MaxResultColumns), 0, null, null), watch);
            }

            // SQLite's own tail: whatever follows the first statement, prepared and never run. Nothing but whitespace, comments and semicolons prepares to no statement.
            rc = raw.sqlite3_prepare_v2(db, tail, out next, out _);

            if (rc != Ok && (rc & 0xFF) == Interrupted)
            {
                throw Interrupt(db, rc);
            }

            if (rc != Ok || (next is not null && !next.IsInvalid))
            {
                // One-based, in the statement as sent, as a position is everywhere: the first character of what follows the first statement.
                int position = sent.Length - tail.Length + 1;

                return Failed(new SqlError(OneStatementState, SqliteWords.ConsoleOneStatement, position, null, null), watch);
            }

            return Read(db, statement, limits, watch);
        }
        finally
        {
            Finalize(next);
            Finalize(statement);
        }
    }

    private static ConsoleOutcome Read(sqlite3 db, sqlite3_stmt statement, ConsoleLimits limits, Stopwatch watch)
    {
        int count = raw.sqlite3_column_count(statement);
        List<SqlResultColumn> columns = new(count);
        string[] declared = new string[count];

        for (int i = 0; i < count; i++)
        {
            declared[i] = raw.sqlite3_column_decltype(statement, i).utf8_to_string() ?? string.Empty;
            columns.Add(new SqlResultColumn(raw.sqlite3_column_name(statement, i).utf8_to_string() ?? string.Empty, declared[i]));
        }

        // EXPLAIN QUERY PLAN, typed or put there by the Explain button, is a tree: four columns, id, parent, notused, detail. A typed EXPLAIN (the opcodes) is a grid.
        bool plan = raw.sqlite3_stmt_isexplain(statement) == 2 && count == 4;
        List<IReadOnlyList<SqlCell>> rows = [];
        List<ConsolePlanNode>? nodes = plan ? [] : null;
        bool truncated = false;

        while (true)
        {
            int rc = raw.sqlite3_step(statement);

            if (rc == Done)
            {
                break;
            }

            if (rc != Row)
            {
                return Failed(db, rc, watch);
            }

            if (rows.Count >= limits.MaxRows)
            {
                // One row past the cap is read only to say "capped", and never copied.
                truncated = true;
                break;
            }

            SqlCell[] cells = new SqlCell[count];

            for (int i = 0; i < count; i++)
            {
                cells[i] = ReadCell(statement, i, declared[i], limits.Cells);
            }

            rows.Add(cells);

            nodes?.Add(new ConsolePlanNode(raw.sqlite3_column_int64(statement, 0), raw.sqlite3_column_int64(statement, 1), cells[3].Text));
        }

        watch.Stop();

        return new ConsoleOutcome(columns, rows, truncated, watch.Elapsed, [], null)
        {
            // The tree and never the JSON field: a plan of this module is drawn by the kit, within its bounds, and nothing of it is shown whole.
            PlanTree = nodes,
        };
    }

    /// <summary>
    /// One cell, typed as SQLite types this value (<c>sqlite3_column_type</c>, which is <c>typeof()</c>): a number, a blob as its first bytes in hex and its length, or text cut at a
    /// character boundary. The cap is applied before anything is copied, because a value can be 64 MiB (D52) and a row cap of 500 would make that a gigabyte of the host's memory.
    /// </summary>
    private static SqlCell ReadCell(sqlite3_stmt statement, int index, string declared, ConsoleCellCaps caps)
    {
        int type = raw.sqlite3_column_type(statement, index);

        if (type == raw.SQLITE_NULL)
        {
            return SqlCell.Null;
        }

        if (type == raw.SQLITE_BLOB)
        {
            ReadOnlySpan<byte> blob = raw.sqlite3_column_blob(statement, index);

            return TableRowService.BinaryCell(blob[..Math.Min(blob.Length, caps.MaxBinaryBytes)].ToArray(), blob.Length, caps.MaxBinaryBytes, "x'", "'");
        }

        string typeOf = type == raw.SQLITE_INTEGER ? "integer" : type == raw.SQLITE_FLOAT ? "real" : "text";
        SqlCellKind kind = SqliteRowQueryBuilder.CellKind(typeOf, declared);
        string? exact = null;

        if (type == raw.SQLITE_FLOAT && raw.sqlite3_column_double(statement, index) is var real && double.IsFinite(real))
        {
            // A real's text is SQLite's own print, which keeps 15 digits: the value itself, in the form that reads back as the same double, rides beside it.
            exact = real.ToString("R", CultureInfo.InvariantCulture);
        }

        // Text, then its length: SQLite's documented order, and the one that converts a value stored as UTF-16 to the UTF-8 the length is of.
        utf8z text = raw.sqlite3_column_text(statement, index);
        int length = raw.sqlite3_column_bytes(statement, index);

        if (length == 0)
        {
            return new SqlCell(string.Empty, kind, false, 0, exact);
        }

        int cap = kind == SqlCellKind.Json ? caps.MaxJsonLength : caps.MaxCellLength;
        int keep = Math.Min(length, cap);

        // The value stays where SQLite has it; only the bytes kept are decoded, and a cut never lands inside a character.
        ReadOnlySpan<byte> bytes = MemoryMarshal.CreateReadOnlySpan(in text.GetPinnableReference(), length);

        if (keep < length)
        {
            while (keep > 0 && (bytes[keep] & 0xC0) == 0x80)
            {
                keep--;
            }
        }

        string shown = Encoding.UTF8.GetString(bytes[..keep]);

        return keep < length
            ? new SqlCell(shown + "…", kind, true, length, exact)
            : new SqlCell(shown, kind, false, length, exact);
    }

    /// <summary>A step or prepare SQLite stopped: an interrupt is thrown for the runner, anything else is the statement's error as a value.</summary>
    private static ConsoleOutcome Failed(sqlite3 db, int rc, Stopwatch watch)
    {
        if ((rc & 0xFF) == Interrupted)
        {
            throw Interrupt(db, rc);
        }

        return Failed(SqliteConsoleErrors.From(rc, raw.sqlite3_errmsg(db).utf8_to_string()), watch);
    }

    private static ConsoleOutcome Failed(SqlError error, Stopwatch watch)
    {
        watch.Stop();

        return new ConsoleOutcome([], [], false, watch.Elapsed, [], error);
    }

    private static SqliteException Interrupt(sqlite3 db, int rc) =>
        new(raw.sqlite3_errmsg(db).utf8_to_string() ?? "interrupted", rc & 0xFF, rc);

    private static void Finalize(sqlite3_stmt? statement)
    {
        if (statement is not null && !statement.IsInvalid)
        {
            raw.sqlite3_finalize(statement);
        }
    }
}
