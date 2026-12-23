using System.Data.Common;
using System.Globalization;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// What SQLite does for the database kit's row reads (<see cref="IDatabaseRowSource" />): it builds the statements (<see cref="SqliteRowQueryBuilder" />), runs them on the guarded
/// connection (D52), reads a cell as SQLite types it - by <c>typeof</c>, per value - and says what a result code means.
/// </summary>
/// <remarks>
/// <para>
/// <b>A session is one runner call.</b> <see cref="BeginReadAsync" /> holds nothing open: the database is the grant's, and every <see cref="IDatabaseRowSession.InTransactionAsync{T}" />
/// is one <see cref="SqliteStatementRunner" /> call - one connection, one read transaction, its statements run one after another on the runner's worker thread inside
/// <c>QueryTimeout</c> - so no reader or transaction outlives the call and the host's writer is never held off by a read the studio forgot.
/// </para>
/// <para>
/// <b>The withhold judgement is always <see cref="RowSizeJudgement.Probe" />.</b> A table with no <c>sqlite_stat1</c> row has no size the catalog gives, and the file's pages are
/// not a table's, so the bounded probe (<c>limit 1 offset threshold</c>) decides, on the call's own connection - and the kit's list runs it inside the one call that then reads the page
/// (REVIEW-2E F8), so a withheld check never costs a second connection or a second <c>QueryTimeout</c>. A reference check that fails fails alone: a failed read does not abort
/// SQLite's transaction, so no savepoint is needed.
/// </para>
/// </remarks>
internal sealed class SqliteRowSource : DatabaseRowSource<SqliteCellLayout>
{
    private readonly IDatabaseSettings settings;
    private readonly TimeProvider timeProvider;

    /// <summary>Creates the row source over the module's settings (the query timeout).</summary>
    /// <param name="settings">The module's settings.</param>
    public SqliteRowSource(IDatabaseSettings settings)
        : this(settings, null)
    {
    }

    /// <summary>Creates the row source with the clock of the runner's budget.</summary>
    /// <param name="settings">The module's settings.</param>
    /// <param name="timeProvider">The clock; the system's when <see langword="null" />.</param>
    internal SqliteRowSource(IDatabaseSettings settings, TimeProvider? timeProvider)
        : base(SqliteRowQueryBuilder.Builder)
    {
        ArgumentNullException.ThrowIfNull(settings);

        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public override SqlCellKind KindOf(string? type) => SqliteRowQueryBuilder.KindOf(type);

    /// <inheritdoc />
    public override RowSizeJudgement JudgeSize(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return RowSizeJudgement.Probe;
    }

    /// <inheritdoc />
    public override bool IsReadFailure(Exception exception) =>
        exception is SqliteException or InvalidOperationException or TimeoutException or InvalidCastException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public override TableRowError Describe(Exception exception, CatalogRelation? relation)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string optionName = settings.Text.OptionName("QueryTimeout");
        string seconds = SqliteReadConnection.Seconds(settings.QueryTimeout);
        bool isView = relation?.Kind == DatabaseObjectKind.View;

        if (exception is StudioSourceTimeoutException)
        {
            return new TableRowError(SqliteResultCodes.Name(SqliteResultCodes.Interrupt, SqliteResultCodes.Interrupt), SqliteWords.ReadInterrupted(optionName, seconds, isView), null);
        }

        if (exception is StudioSourceRefusedException refused)
        {
            // The studio's own sentence: the database file is not there.
            return new TableRowError(string.Empty, refused.Message, null);
        }

        if (exception is SqliteException sqlite)
        {
            string code = SqliteEngine.CodeName(sqlite);

            string sentence = sqlite.SqliteErrorCode switch
            {
                SqliteResultCodes.Busy => SqliteWords.ReadBusy(SqliteReadConnection.BusyTimeoutSeconds.ToString(CultureInfo.InvariantCulture)),
                SqliteResultCodes.Locked => SqliteWords.ReadLocked,
                SqliteResultCodes.Interrupt => SqliteWords.ReadInterrupted(optionName, seconds, isView),
                SqliteResultCodes.Auth => SqliteWords.ReadRefusedByGuard,
                SqliteResultCodes.TooBig => SqliteWords.ReadValueTooLarge,
                SqliteResultCodes.Corrupt or SqliteResultCodes.NotADatabase => SqliteWords.ReadDamaged,
                SqliteResultCodes.CantOpen => SqliteWords.ReadCannotOpen,
                SqliteResultCodes.Error => ErrorSentence(sqlite.Message),
                _ => SqliteWords.ReadRefused,
            };

            // SQLite's own message is never said: it can carry a path or a name no gate has masked.
            return new TableRowError(code, sentence, null);
        }

        return exception is TimeoutException
            ? new TableRowError(string.Empty, SqliteWords.ReadTimedOut, null)
            : new TableRowError(string.Empty, SqliteWords.ReadFailed, null);
    }

    /// <summary>The sentence for a plain <c>SQLITE_ERROR</c>, which SQLite says in words only: the three it says when the relation changed under the page.</summary>
    private static string ErrorSentence(string message) =>
        message.Contains("no such table", StringComparison.OrdinalIgnoreCase) ? SqliteWords.ReadNoSuchRelation
        : message.Contains("no such column", StringComparison.OrdinalIgnoreCase) ? SqliteWords.ReadNoSuchColumn
        : message.Contains("no such module", StringComparison.OrdinalIgnoreCase) ? SqliteWords.ReadNoSuchModule
        : SqliteWords.ReadRefused;

    /// <inheritdoc />
    public override bool IsExpected(TableRowError error, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is StudioSourceTimeoutException or StudioSourceRefusedException)
        {
            return true;
        }

        return exception is SqliteException sqlite
            && (sqlite.SqliteErrorCode is SqliteResultCodes.Busy or SqliteResultCodes.Locked or SqliteResultCodes.Interrupt or SqliteResultCodes.TooBig
                || (sqlite.SqliteErrorCode == SqliteResultCodes.Error && ErrorSentence(sqlite.Message) != SqliteWords.ReadRefused));
    }

    /// <inheritdoc />
    public override string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) =>
        SqliteEngine.Instance.RedactMessage(message, withheldSchemas);

    /// <inheritdoc />
    public override Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        return Task.FromResult(Begin(grant.Resolved.Target));
    }

    /// <summary>Begins a read of <paramref name="database" />. Nothing is opened here: each guarded call opens its own connection and closes it.</summary>
    /// <param name="database">The resolved database.</param>
    internal IDatabaseRowSession Begin(IStudioDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        return new SqliteRowSession(database, settings, timeProvider, this);
    }

    /// <summary>The walk SQLite offers every read: by <c>rowid</c> where a table has one, and the sentence for a table that has neither it nor a key.</summary>
    internal static RowWalkCapabilities Walk { get; } = new(
        KeysetOnLocator: true,
        "A table with no key and no usable rowid (a virtual table, or one with a column named rowid) pages by offset.")
    {
        // SQLite lets a column of a primary key hold NULL in a table with a row id, unless it is declared NOT NULL or is the row id itself, and such a key identifies no row.
        UnusedPrimaryKeyReason = "Its primary key may hold NULL",
    };

    /// <summary>One read: the database, and the runner each guarded call goes through.</summary>
    private sealed class SqliteRowSession(IStudioDatabase database, IDatabaseSettings settings, TimeProvider timeProvider, SqliteRowSource source) : IDatabaseRowSession
    {
        /// <inheritdoc />
        public RowWalkCapabilities WalkCapabilities => Walk;

        /// <inheritdoc />
        public Task<T> InTransactionAsync<T>(
            int maxRows,
            TimeSpan? statementTimeout,
            Func<IDatabaseRowTransaction, CancellationToken, Task<T>> work,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(work);

            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            long started = timeProvider.GetTimestamp();

            // The runner runs its delegate on a worker thread and finishes with the connection when it returns, so the work is run to its end inside it. Every method of the
            // transaction answers a task that is already complete, so nothing in the work waits for anything the worker thread is not doing.
            return runner.RunAsync(
                database,
                connection =>
                {
                    SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
                    SqliteRowTransaction rows = new(connection, timeProvider, source, started, settings.QueryTimeout, cancellationToken);
                    T result;

                    try
                    {
                        result = work(rows, cancellationToken).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        EndRead(transaction);
                        throw;
                    }

                    // The work has its result, and ending the read transaction cannot turn it into a failure (task 84f5).
                    EndRead(transaction);

                    return result;
                },
                cancellationToken);
        }

        /// <summary>
        /// Ends the read transaction. The runner's pump repeats its interrupt once the call's budget has run out, and it can land on this end: that interrupt is ignored, because
        /// the runner disposes the connection next and that ends the read transaction. Any other failure of the end propagates.
        /// </summary>
        private static void EndRead(SqliteTransaction transaction)
        {
            try
            {
                transaction.Dispose();
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode == SqliteResultCodes.Interrupt)
            {
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>
    /// The reads of one guarded call, on its one connection: the kit's flow (<see cref="TimeLimitedRowTransaction{TCell}" />) with SQLite's command, values and interrupt.
    /// <c>callToken</c> is the call's own token, the one the runner interrupts on: a check's interrupt is the caller's, and no limit of the check's, when that one is cancelled.
    /// </summary>
    /// <remarks>
    /// <b>Every task is complete when it is returned, and the runner depends on it.</b> The work runs inside one delegate on the runner's worker thread. The kit's loop awaits the
    /// provider's <c>ExecuteReaderAsync</c> and <c>ReadAsync</c>, which <c>Microsoft.Data.Sqlite</c> runs synchronously (it has no asynchronous I/O), so the loop never leaves
    /// that thread. <c>SqliteRowSourceTests</c> holds it.
    /// </remarks>
    private sealed class SqliteRowTransaction(SqliteConnection connection, TimeProvider timeProvider, SqliteRowSource source, long started, TimeSpan callBudget, CancellationToken callToken)
        : TimeLimitedRowTransaction<SqliteCellLayout>(timeProvider, started, callBudget)
    {
        private readonly TimeProvider clock = timeProvider;

        /// <inheritdoc />
        protected override RowCommand CreateCommand(RowSqlStatement<SqliteCellLayout> statement) => RowCommand.Of(statement.CreateCommand(connection));

        /// <inheritdoc />
        protected override Task<T> RunLimitedAsync<T>(TimeSpan limit, Func<CancellationToken, Task<T>> run, CancellationToken cancellationToken) =>
            // Each check is held to its own limit inside the call's: a check the limit stopped fails alone, and the checks after it still run.
            Task.FromResult(SqliteStatementLimit.Run(connection, limit, clock, () => run(cancellationToken).GetAwaiter().GetResult(), callToken));

        /// <inheritdoc />
        protected override bool IsCheckFailure(Exception exception) => exception is SqliteException sqlite && sqlite.SqliteErrorCode != SqliteResultCodes.Interrupt;

        /// <inheritdoc />
        protected override TableRowError DescribeCheck(Exception exception) => source.Describe(exception, null);

        /// <inheritdoc />
        protected override RowSqlStatement<SqliteCellLayout> Probe(string schema, string name, long threshold) => SqliteRowQueryBuilder.BuildProbe(schema, name, threshold);

        /// <summary>A value of the key select list as a key: the class and the value (<see cref="SqliteValues" />); a real arrives as itself, in the form that reads back as the same double.</summary>
        protected override string ReadKeyText(DbDataReader reader, int ordinal) =>
            reader.GetValue(ordinal) switch
            {
                string text => text,
                double real => SqliteValues.Real(real),
                long whole => SqliteValues.Integer(whole),
                byte[] bytes => SqliteValues.Blob(bytes),
                _ => SqliteValues.NullKey,
            };

        /// <inheritdoc />
        protected override string? ReadValueText(DbDataReader reader, int ordinal) => ReadKeyText(reader, ordinal) is var read && read == SqliteValues.NullKey ? null : read;

        /// <inheritdoc />
        protected override TableCellValue ReadWholeCell(DbDataReader reader, SqliteCellLayout cell, TableCellValue shell, int cap)
        {
            string typeOf = reader.GetString(cell.TypeOrdinal);

            if (typeOf == "null")
            {
                return shell with { Found = true, IsNull = true };
            }

            long length = reader.IsDBNull(cell.LengthOrdinal) ? 0 : reader.GetInt64(cell.LengthOrdinal);

            if (typeOf == "blob")
            {
                byte[] bytes = BlobBytes(reader, cell.ValueOrdinal);
                return shell with { Found = true, Bytes = bytes, Truncated = length > bytes.Length, FullLength = length };
            }

            (string text, bool truncated) = TableRowService.CutToUtf8Bytes(reader.GetString(cell.ValueOrdinal), cap);

            return shell with { Found = true, Text = text, Truncated = truncated, FullLength = length };
        }

        /// <summary>
        /// The bytes of a blob value. SQLite answers <c>substr</c> of a zero-length blob with NULL, not with an empty blob (a shadow table's block can be one), so a NULL here is a blob that holds
        /// nothing: <c>typeof</c> said blob, and the length beside it says 0.
        /// </summary>
        private static byte[] BlobBytes(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? [] : (byte[]) reader.GetValue(ordinal);

        /// <inheritdoc />
        protected override SqlCell ReadGridCell(DbDataReader reader, SqliteCellLayout layout, TableRowCaps caps, bool overBudget)
        {
            string typeOf = reader.GetString(layout.TypeOrdinal);

            if (typeOf == "null")
            {
                return SqlCell.Null;
            }

            SqlCellKind kind = SqliteRowQueryBuilder.CellKind(typeOf, layout.Type);
            int length = reader.IsDBNull(layout.LengthOrdinal) ? 0 : (int) Math.Min(reader.GetInt64(layout.LengthOrdinal), int.MaxValue);

            if (typeOf == "blob")
            {
                return TableRowService.BinaryCell(
                    BlobBytes(reader, layout.ValueOrdinal),
                    length,
                    overBudget ? Math.Min(caps.Binary, Math.Max(caps.OverBudget / 2, 1)) : caps.Binary,
                    "x'",
                    "'");
            }

            int cap = kind == SqlCellKind.Json ? caps.Json : caps.Text;
            SqlCell text = TableRowService.TextCell(reader.GetString(layout.ValueOrdinal), length, overBudget ? Math.Min(cap, caps.OverBudget) : cap, kind);

            // A real's text is SQLite's own print, which keeps 15 digits: the value itself, in the form that reads back as the same double, rides beside it. An infinity has no such form.
            return typeOf == "real" && layout.RealOrdinal >= 0 && !reader.IsDBNull(layout.RealOrdinal) && reader.GetDouble(layout.RealOrdinal) is var real && double.IsFinite(real)
                ? text with { Exact = real.ToString("R", CultureInfo.InvariantCulture) }
                : text;
        }
    }
}
