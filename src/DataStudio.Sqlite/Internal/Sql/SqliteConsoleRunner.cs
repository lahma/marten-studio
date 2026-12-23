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
/// <b>What is bounded, and what is not (the contract, REVIEW-2H).</b> The console runs inside the host's own process, and nothing here bounds every statement. The limits below
/// (<see cref="MaxValueBytes" />, <see cref="MaxSqlBytes" />, <see cref="MaxResultColumns" />) bound the ordinary shapes: a value, a statement, a result. They do not bound a statement that
/// refers to a <c>WITH</c> table or a subquery many times: SQLite copies the referred expression into each reference, so a statement of a few hundred bytes can make SQLite allocate
/// gigabytes, partly while it prepares and partly while it builds one row, and no limit of a connection stops that. SQLite looks for the interrupt while it steps, so the budget stops a
/// running statement, a long scan, sort or count included; it cannot stop the building of one row's values, nor a prepare. So <c>RunSql</c> is for people trusted with the application's
/// process itself, and the documentation says so. The three limits are set on this call's connection, which dies with the call - the browser's connection keeps its own - and only after SQLite has
/// read the host's own schema with its own limits. Temporary files are not bounded by them either: a sort or a recursive query that spills writes them for as long as the budget allows.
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

    /// <summary>The state of the error a statement longer than the console reads answers: not SQLite's.</summary>
    internal const string StatementTooLongState = "STATEMENT_TOO_LONG";

    /// <summary>
    /// <c>SQLITE_LIMIT_LENGTH</c> of the console's connection, in bytes: 64 KiB. No string, blob or record the console builds or reads is longer, and a stored value above it is not selected
    /// in the console (<c>length()</c>, <c>typeof()</c> and <c>octet_length()</c> answer for it without loading it; the browser's connection keeps its 64 MiB, D52). The console shows at most
    /// 1,024 characters of a cell and 4 KB of JSON, so nothing it could show is lost. It bounds the ordinary shapes - nested calls of references to one value, which cost two bytes and a copy each, make about 250 MB of
    /// SQLite's memory at 8 KiB of statement - and not a statement that refers to a <c>WITH</c> table or a subquery many times (see the remarks of this class).
    /// </summary>
    internal const int MaxValueBytes = 64 * 1024;

    /// <summary>
    /// <c>SQLITE_LIMIT_SQL_LENGTH</c> of the console's connection, in bytes: 8 KiB. It keeps a typed query whole and bounds the ordinary shapes with <see cref="MaxValueBytes" /> (REVIEW-2H: 993 MB at 32 KiB, about 250 MB at 8 KiB for nested bare references);
    /// it does not bound a statement that refers to a <c>WITH</c> table or a subquery many times. It is shorter than the circuit's receive bound (9204 still keeps a statement whole up
    /// to 32 KB). Set after the schema is read, so that a host's own <c>CREATE</c> text longer than this still loads.
    /// </summary>
    internal const int MaxSqlBytes = 8 * 1024;

    /// <summary>
    /// <c>SQLITE_LIMIT_COLUMN</c> of the console's connection: 100. It refuses a result, a subquery or a view of more columns at the prepare, before anything is built - the
    /// <c>DISTINCT</c> subquery row of 2,000 columns of fresh values was the worst shape. SQLite also checks it while it reads the host's schema, which is why it is set after that
    /// (a table of 150 columns still loads, joins and answers <c>select c7</c>). The price, accepted: a select through a host's view of more than 100 columns is refused, narrow or not.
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
            // The schema first: SQLite reads the host's own schema on the first prepare, under the limits the host's text was written under, so a schema with a long CREATE or a function of
            // many arguments loads. The console's limits are set after it, and are the console's from then on. A host that changes its schema between this prepare and the visitor's first step
            // makes SQLite read it again under the console's limits, which can fail that one statement (a CREATE over the statement limit, a table over the column limit): transient, with no
            // effect on what the guard allows.
            int rc = raw.sqlite3_prepare_v2(db, "select 1", out sqlite3_stmt? schema, out _);

            Finalize(schema);

            if (rc != Ok)
            {
                return Failed(db, rc, watch);
            }

            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_LENGTH, MaxValueBytes);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_SQL_LENGTH, MaxSqlBytes);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_COLUMN, MaxResultColumns);

            rc = raw.sqlite3_prepare_v2(db, sent, out statement, out string tail);

            if (rc == raw.SQLITE_TOOBIG)
            {
                // At the prepare, TOOBIG is the statement's own length (or a literal in it past the value limit), never a value read: it has its own sentence.
                return Failed(SqliteConsoleErrors.StatementTooLong(), watch);
            }

            if (rc != Ok)
            {
                return Failed(db, rc, watch);
            }

            if (statement is null || statement.IsInvalid)
            {
                return Failed(new SqlError(NoStatementState, SqliteWords.ConsoleNoStatement, 0, null, null), watch);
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
        // EXPLAIN QUERY PLAN, typed or put there by the Explain button, is a tree: four columns, id, parent, notused, detail. A typed EXPLAIN (the opcodes) is a grid.
        Cursor cursor = new(statement, limits.Cells, raw.sqlite3_stmt_isexplain(statement) == 2 && raw.sqlite3_column_count(statement) == 4);

        // Every step of the raw API is synchronous, so the read has ended when it returns.
        ConsoleRows read = cursor.ReadAsync(limits.MaxRows, CancellationToken.None).AsTask().GetAwaiter().GetResult();

        if (cursor.Stopped is { } rc)
        {
            return Failed(db, rc, watch);
        }

        watch.Stop();

        return new ConsoleOutcome(read.Columns, read.Rows, read.Truncated, watch.Elapsed, [], null)
        {
            // The tree and never the JSON field: a plan of this module is drawn by the kit, within its bounds, and nothing of it is shown whole.
            PlanTree = cursor.Nodes is { } nodes ? SqlitePlanMarks.Mark(nodes) : null,
        };
    }

    /// <summary>The rows of the statement as SQLite steps them, and the lines of its plan when it is one.</summary>
    private sealed class Cursor(sqlite3_stmt statement, ConsoleCellCaps caps, bool plan) : ConsoleCursor
    {
        /// <summary>What a step answered that was neither a row nor the end, or <see langword="null" />.</summary>
        public int? Stopped { get; private set; }

        /// <summary>The plan's lines, when the statement is a plan.</summary>
        public List<ConsolePlanNode>? Nodes { get; } = plan ? [] : null;

        protected override int FieldCount => raw.sqlite3_column_count(statement);

        protected override SqlResultColumn Column(int ordinal) => new(
            raw.sqlite3_column_name(statement, ordinal).utf8_to_string() ?? string.Empty,
            raw.sqlite3_column_decltype(statement, ordinal).utf8_to_string() ?? string.Empty);

        protected override ValueTask<bool> NextAsync(CancellationToken cancellationToken)
        {
            int rc = raw.sqlite3_step(statement);

            if (rc != Row && rc != Done)
            {
                Stopped = rc;
            }

            return ValueTask.FromResult(rc == Row);
        }

        protected override ValueTask<SqlCell> ReadCellAsync(int ordinal, SqlResultColumn column, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ReadCell(statement, ordinal, column.TypeName, caps));

        protected override async ValueTask<SqlCell[]> ReadRowAsync(IReadOnlyList<SqlResultColumn> columns, int index, CancellationToken cancellationToken)
        {
            SqlCell[] cells = await base.ReadRowAsync(columns, index, cancellationToken).ConfigureAwait(false);

            Nodes?.Add(new ConsolePlanNode(raw.sqlite3_column_int64(statement, 0), raw.sqlite3_column_int64(statement, 1), cells[3].Text));

            return cells;
        }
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
