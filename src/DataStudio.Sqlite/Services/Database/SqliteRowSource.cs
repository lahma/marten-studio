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
internal sealed class SqliteRowSource : IDatabaseRowSource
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
    {
        ArgumentNullException.ThrowIfNull(settings);

        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public IRowStatement BuildList(TableRowListSpec spec) => SqliteRowQueryBuilder.BuildList(spec);

    /// <inheritdoc />
    public IRowStatement BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps) =>
        SqliteRowQueryBuilder.BuildRow(schema, name, columns, keyColumns, keyValues, locator, caps);

    /// <inheritdoc />
    public IRowStatement BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap) =>
        SqliteRowQueryBuilder.BuildCell(schema, name, column, keyColumns, keyValues, locator, cap);

    /// <inheritdoc />
    public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) =>
        SqliteRowQueryBuilder.BuildCount(schema, name, filter, cap);

    /// <inheritdoc />
    public IRowStatement BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null) =>
        SqliteRowQueryBuilder.BuildKeyRead(schema, name, keyColumns, keyValues, wanted, locator);

    /// <inheritdoc />
    public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        SqliteRowQueryBuilder.BuildExists(schema, name, columns, values);

    /// <inheritdoc />
    public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        SqliteRowQueryBuilder.BuildInboundCount(schema, table, columns, values);

    /// <inheritdoc />
    public SqlCellKind KindOf(string? type) => SqliteRowQueryBuilder.KindOf(type);

    /// <inheritdoc />
    public RowSizeJudgement JudgeSize(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        return RowSizeJudgement.Probe;
    }

    /// <inheritdoc />
    public bool IsReadFailure(Exception exception) =>
        exception is SqliteException or InvalidOperationException or TimeoutException or InvalidCastException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public TableRowError Describe(Exception exception, CatalogRelation? relation)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string optionName = settings.Text.OptionName("QueryTimeout");
        string seconds = SqliteReadConnection.Seconds(settings.QueryTimeout);
        bool isView = relation?.Kind == DatabaseObjectKind.View;

        if (exception is StudioSourceTimeoutException)
        {
            return new TableRowError(SqliteResultCodes.Name(SqliteResultCodes.Interrupt, SqliteResultCodes.Interrupt), SqliteWords.ReadInterrupted(optionName, seconds, isView), null);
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
    public bool IsExpected(TableRowError error, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is StudioSourceTimeoutException)
        {
            return true;
        }

        return exception is SqliteException sqlite
            && (sqlite.SqliteErrorCode is SqliteResultCodes.Busy or SqliteResultCodes.Locked or SqliteResultCodes.Interrupt or SqliteResultCodes.TooBig
                || (sqlite.SqliteErrorCode == SqliteResultCodes.Error && ErrorSentence(sqlite.Message) != SqliteWords.ReadRefused));
    }

    /// <inheritdoc />
    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) =>
        SqliteEngine.Instance.RedactMessage(message, withheldSchemas);

    /// <inheritdoc />
    public Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken)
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
        "A table with no key and no usable rowid (a virtual table, or one with a column named rowid) pages by offset.");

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
    /// The reads of one guarded call, on its one connection. <c>callToken</c> is the call's own token, the one the runner interrupts on: a check's interrupt is the caller's, and no limit of the check's, when that one is cancelled.
    /// </summary>
    private sealed class SqliteRowTransaction(SqliteConnection connection, TimeProvider timeProvider, SqliteRowSource source, long started, TimeSpan callBudget, CancellationToken callToken) : IDatabaseRowTransaction
    {
        /// <summary>What the call keeps back from a check's limit, so that the check ends before the runner's own interrupt of the whole call does.</summary>
        private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// Set once what the call had left stopped a check: the call's time is then gone. The check's timer can fire a few milliseconds before its limit has passed by the
        /// stopwatch <see cref="LimitOf" /> reads (it truncates to whole milliseconds and keeps a coarse clock: one kernel tick on Linux, the system timer on Windows), which would leave a sliver in which a
        /// quick next check starts past the call's time (task 5jk6). Only the connection's own worker thread reads and writes it.
        /// </summary>
        private bool callSpent;

        /// <summary>
        /// The limit of one check: its own, or what is left of the call's <c>QueryTimeout</c> less a margin, whichever is less - so a panel that runs slow fails per check, with the
        /// budget's sentence, and the runner's interrupt of the whole call never reaches the References panel. Zero or less when there is no time left to start one, and zero
        /// once a check was stopped by what the call had left.
        /// </summary>
        private TimeSpan LimitOf(ReferenceBudget budget)
        {
            if (callSpent)
            {
                return TimeSpan.Zero;
            }

            TimeSpan left = callBudget - timeProvider.GetElapsedTime(started) - Margin;

            return left < budget.PerStatement ? left : budget.PerStatement;
        }

        private static (bool, T, TableRowError?) NotStarted<T>(ReferenceBudget budget) => (false, default!, new TableRowError(string.Empty, budget.Sentence, null, NotRun: true));
        /// <inheritdoc />
        public Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<SqliteCellLayout>) statement;
            RowSqlLayout<SqliteCellLayout> layout = built.Layout;
            List<TableRow> rows = [];
            List<string?> sortValues = [];
            TableRowService.CellBudget budget = new(caps);

            using SqliteCommand command = built.CreateCommand(connection);
            using SqliteDataReader reader = command.ExecuteReader();

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                Dictionary<string, string>? key = null;

                if (layout.KeyOrdinals.Count > 0)
                {
                    key = new Dictionary<string, string>(StringComparer.Ordinal);

                    for (int i = 0; i < layout.KeyOrdinals.Count; i++)
                    {
                        key[layout.KeyColumns[i]] = ReadKey(reader, layout.KeyOrdinals[i]);
                    }
                }

                string? locator = layout.LocatorOrdinal >= 0 ? ReadKey(reader, layout.LocatorOrdinal) : null;

                // A NULL sort value is a NULL, not a key: the cursor says "from a NULL" by having none.
                string? sorted = layout.SortOrdinal >= 0 ? ReadKey(reader, layout.SortOrdinal) : null;
                sortValues.Add(sorted == SqliteValues.NullKey ? null : sorted);

                SqlCell[] cells = new SqlCell[layout.Cells.Count];

                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = budget.Keep(ReadCell(reader, layout.Cells[i], caps, budget.OverBudget));
                }

                rows.Add(new TableRow(key, locator, cells));
            }

            return Task.FromResult(new RowPageRead(rows, sortValues, budget.Shortened));
        }

        /// <inheritdoc />
        public Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<SqliteCellLayout>) statement;
            SqliteCellLayout cell = built.Layout.Cells[0];

            using SqliteCommand command = built.CreateCommand(connection);
            using SqliteDataReader reader = command.ExecuteReader();

            if (!reader.Read())
            {
                return Task.FromResult(shell with { Found = false, Reason = "There is no row with that key - it may have been deleted or changed." });
            }

            string typeOf = reader.GetString(cell.TypeOrdinal);

            if (typeOf == "null")
            {
                return Task.FromResult(shell with { Found = true, IsNull = true });
            }

            long length = reader.IsDBNull(cell.LengthOrdinal) ? 0 : reader.GetInt64(cell.LengthOrdinal);

            if (typeOf == "blob")
            {
                byte[] bytes = BlobBytes(reader, cell.ValueOrdinal);
                return Task.FromResult(shell with { Found = true, Bytes = bytes, Truncated = length > bytes.Length, FullLength = length });
            }

            (string text, bool truncated) = TableRowService.CutToUtf8Bytes(reader.GetString(cell.ValueOrdinal), cap);

            return Task.FromResult(shell with { Found = true, Text = text, Truncated = truncated, FullLength = length });
        }

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(IRowStatement statement, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<SqliteCellLayout>) statement;

            using SqliteCommand command = built.CreateCommand(connection);
            using SqliteDataReader reader = command.ExecuteReader();

            if (!reader.Read())
            {
                return Task.FromResult<IReadOnlyDictionary<string, string?>?>(null);
            }

            Dictionary<string, string?> values = new(StringComparer.Ordinal);

            for (int i = 0; i < wanted.Count; i++)
            {
                int ordinal = built.Layout.ValueOrdinals[i];
                string read = ReadKey(reader, ordinal);

                // A NULL is a NULL: the references of a row say "points at nothing" by it.
                values[wanted[i]] = read == SqliteValues.NullKey ? null : read;
            }

            return Task.FromResult<IReadOnlyDictionary<string, string?>?>(values);
        }

        /// <inheritdoc />
        public Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken) => Task.FromResult(Scalar<T>(statement));

        /// <inheritdoc />
        public Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(
            IRowStatement statement,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken)
        {
            TimeSpan limit = LimitOf(budget);

            if (limit <= TimeSpan.Zero)
            {
                return Task.FromResult(NotStarted<T>(budget));
            }

            try
            {
                // Each check is held to its own limit inside the call's: a check the limit stopped fails alone, and the checks after it still run.
                T value = SqliteStatementLimit.Run(connection, limit, timeProvider, () => Scalar<T>(statement), callToken);
                return Task.FromResult<(bool, T, TableRowError?)>((true, value, null));
            }
            catch (StudioSourceTimeoutException) when (limit < budget.PerStatement)
            {
                // What the call had left stopped it, not the check's own limit: it is not checked for want of time, charged nothing, and says so in the budget's words; and the
                // call's time is gone, so no later check starts.
                callSpent = true;
                return Task.FromResult(NotStarted<T>(budget));
            }
            catch (StudioSourceTimeoutException exception)
            {
                // The per-check limit fired, not QueryTimeout: the sentence names the limit that did, and the check is charged its whole limit.
                budget.ChargeTimeout();
                TableRowError error = source.Describe(exception, null) with { Sentence = budget.TimeoutSentence };
                return Task.FromResult<(bool, T, TableRowError?)>((false, default!, error));
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode != SqliteResultCodes.Interrupt)
            {
                return Task.FromResult<(bool, T, TableRowError?)>((false, default!, source.Describe(exception, null)));
            }
        }

        /// <inheritdoc />
        public Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken) =>
            Task.FromResult(Probe(schema, name, threshold));

        private bool Probe(string schema, string name, long threshold)
        {
            RowSqlStatement<SqliteCellLayout> probe = SqliteRowQueryBuilder.BuildProbe(schema, name, threshold);

            using SqliteCommand command = probe.CreateCommand(connection);
            using SqliteDataReader reader = command.ExecuteReader();

            return reader.Read();
        }

        /// <inheritdoc />
        public Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
            string schema,
            string name,
            long threshold,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken)
        {
            TimeSpan limit = LimitOf(budget);

            if (limit <= TimeSpan.Zero)
            {
                return Task.FromResult(NotStarted<bool>(budget));
            }

            try
            {
                bool above = SqliteStatementLimit.Run(connection, limit, timeProvider, () => Probe(schema, name, threshold), callToken);
                return Task.FromResult<(bool, bool, TableRowError?)>((true, above, null));
            }
            catch (StudioSourceTimeoutException) when (limit < budget.PerStatement)
            {
                callSpent = true;
                return Task.FromResult(NotStarted<bool>(budget));
            }
            catch (StudioSourceTimeoutException exception)
            {
                budget.ChargeTimeout();
                TableRowError error = source.Describe(exception, null) with { Sentence = budget.TimeoutSentence };
                return Task.FromResult<(bool, bool, TableRowError?)>((false, false, error));
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode != SqliteResultCodes.Interrupt)
            {
                return Task.FromResult<(bool, bool, TableRowError?)>((false, false, source.Describe(exception, null)));
            }
        }

        /// <summary>A value of the key select list as a key: the class and the value (<see cref="SqliteValues" />); a real arrives as itself, in the form that reads back as the same double.</summary>
        private static string ReadKey(SqliteDataReader reader, int ordinal) =>
            reader.GetValue(ordinal) switch
            {
                string text => text,
                double real => SqliteValues.Real(real),
                long whole => SqliteValues.Integer(whole),
                byte[] bytes => SqliteValues.Blob(bytes),
                _ => SqliteValues.NullKey,
            };

        private T Scalar<T>(IRowStatement statement)
        {
            var built = (RowSqlStatement<SqliteCellLayout>) statement;

            using SqliteCommand command = built.CreateCommand(connection);
            object? value = command.ExecuteScalar();

            return (T) Convert.ChangeType(value!, typeof(T), CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The bytes of a blob value. SQLite answers <c>substr</c> of a zero-length blob with NULL, not with an empty blob (a shadow table's block can be one), so a NULL here is a blob that holds
        /// nothing: <c>typeof</c> said blob, and the length beside it says 0.
        /// </summary>
        private static byte[] BlobBytes(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? [] : (byte[]) reader.GetValue(ordinal);

        private static SqlCell ReadCell(SqliteDataReader reader, SqliteCellLayout layout, TableRowCaps caps, bool overBudget)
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
