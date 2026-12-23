using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// What Postgres does for the database kit's row reads (<see cref="IDatabaseRowSource" />): it builds the statements (<see cref="TableRowQueryBuilder" />),
/// runs them in the read-only session, reads a cell as Postgres types it, says what a SQLSTATE means, and judges how big a relation it has never analysed is.
/// </summary>
/// <remarks>
/// Everything here is what the Postgres module's <c>TableRowService</c> did before the kit took the service over, and none of it changes: the same
/// statements, the same session, the same savepoint around a reference check, the same sentences for a SQLSTATE. What the kit keeps is every gate, the
/// plan, the verdict, the cursor and the audit.
/// </remarks>
internal sealed class PostgresRowSource : IDatabaseRowSource
{
    /// <summary>
    /// How many 8 KB heap pages a never-analysed table may occupy before a speculative count or an unindexed scan is declined: the table's size
    /// against <see cref="CountEstimator.MaxSpeculativePages" />.
    /// </summary>
    internal const long PageBytes = 8192;

    private readonly IStudioSettings settings;

    /// <summary>Creates the row source over the module's settings (the query timeout, the reading role and the sentences' option names).</summary>
    /// <param name="settings">The module's settings.</param>
    public PostgresRowSource(IStudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <inheritdoc />
    public IRowStatement BuildList(TableRowListSpec spec) => TableRowQueryBuilder.BuildList(spec);

    /// <inheritdoc />
    public IRowStatement BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps) =>
        TableRowQueryBuilder.BuildRow(schema, name, columns, keyColumns, keyValues, locator, caps);

    /// <inheritdoc />
    public IRowStatement BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap) =>
        TableRowQueryBuilder.BuildCell(schema, name, column, keyColumns, keyValues, locator, cap);

    /// <inheritdoc />
    public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) =>
        TableRowQueryBuilder.BuildCount(schema, name, filter, cap);

    /// <inheritdoc />
    public IRowStatement BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null) =>
        TableRowQueryBuilder.BuildKeyRead(schema, name, keyColumns, keyValues, wanted);

    /// <inheritdoc />
    public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        TableRowQueryBuilder.BuildExists(schema, name, columns, values);

    /// <inheritdoc />
    public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        TableInboundCount(schema, table, columns, values);

    /// <summary>
    /// The bounded count of a pointing table's rows that carry these values in these columns - the database browser's own statement, capped where
    /// every inbound count is.
    /// </summary>
    /// <remarks>
    /// Names from the catalog, quoted by the builder; values bound untyped, so Postgres applies the column's own input function and a uuid, a
    /// bigint or a domain compares correctly with no type name written into the text; <c>pg_catalog.count</c>, so a <c>count</c> of somebody
    /// else's on the path cannot answer.
    /// </remarks>
    /// <param name="schema">The pointing table's schema.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="values">The values to match.</param>
    internal static RowSqlStatement<TableRowCellLayout> TableInboundCount(
        string schema,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> values) =>
        TableRowQueryBuilder.BuildInboundCount(schema, table, columns, values, DatabaseBrowserLimits.InboundCap);

    /// <inheritdoc />
    public SqlCellKind KindOf(string? type) => TableRowQueryBuilder.KindOf(type);

    /// <inheritdoc />
    public RowSizeJudgement JudgeSize(CatalogRelation relation) => Judge(relation);

    /// <summary>
    /// How big a relation with no row estimate is, from its heap size alone: a table never analysed that occupies more than
    /// <see cref="CountEstimator.MaxSpeculativePages" /> pages is large, and Postgres judges anything else small - nothing needs the bounded probe.
    /// </summary>
    /// <param name="relation">The relation.</param>
    internal static RowSizeJudgement Judge(CatalogRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        // relpages is a guard against a large number and never evidence of a small one, but Postgres has always taken a table
        // it has never analysed to be small below this size; nothing needs the bounded probe.
        return relation.SizeBytes > CountEstimator.MaxSpeculativePages * PageBytes ? RowSizeJudgement.Large : RowSizeJudgement.Small;
    }

    /// <inheritdoc />
    public bool IsReadFailure(Exception exception) =>
        exception is NpgsqlException or InvalidOperationException or TimeoutException or InvalidCastException
        && exception is not OperationCanceledException;

    /// <inheritdoc />
    public TableRowError Describe(Exception exception, CatalogRelation? relation) => Describe(exception, relation, settings);

    /// <inheritdoc />
    public bool IsExpected(TableRowError error, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(error);

        return IsExpected(error.SqlState, exception);
    }

    /// <inheritdoc />
    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) =>
        PostgresErrorText.Redact(message, withheldSchemas, boundText);

    /// <inheritdoc />
    public async Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        NpgsqlConnection connection = grant.Resolved.Target.CreateNpgsqlConnection(StudioConnectionUsage.Read);

        try
        {
            await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return new PostgresRowSession(connection, settings);
    }

    /// <summary>
    /// Whether a failure is one the page explains in words and nothing is wrong with the studio or the database: the visitor's own timeout, a
    /// view never refreshed, a privilege the role was not given, row-level security, a lock somebody else holds, a relation changed under the
    /// page, a value that does not fit its column.
    /// </summary>
    /// <remarks>
    /// A statement that ran past its command timeout is the visitor's own budget, in either of the spellings Npgsql gives it
    /// (<see cref="PostgresFailure.IsTimeout" />); a connection that timed out while opening - a pool run dry, a server that did not answer - is
    /// not, because the open is marked (<see cref="PostgresFailure.OpenAsync" />).
    /// </remarks>
    /// <param name="sqlState">The SQLSTATE, or empty.</param>
    /// <param name="exception">The exception.</param>
    internal static bool IsExpected(string sqlState, Exception exception) =>
        sqlState is "57014" or "55000" or "42501" or "42704" or "55P03" or "42P01" or "42703"
        || sqlState.StartsWith("22", StringComparison.Ordinal)
        || PostgresFailure.IsTimeout(exception);

    /// <summary>A failed read as a value: the SQLSTATE and a sentence that names what governs it.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="relation">The relation read, when it is known.</param>
    /// <param name="settings">The module's settings, for the option names a sentence spells.</param>
    internal static TableRowError Describe(Exception exception, CatalogRelation? relation, IStudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(settings);

        if (exception is PostgresException postgres)
        {
            string timeout = settings.QueryTimeout.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";

            string sentence = postgres.SqlState switch
            {
                "55000" when relation?.Kind == DatabaseObjectKind.MaterializedView => "This materialized view has never been refreshed.",
                "42501" => settings.SqlConsoleRole is { } role
                    ? "The role '" + role + "' (" + settings.OptionName("SqlConsoleRole") + ") has no privilege to read this."
                    : "The store's Postgres role has no privilege to read this.",
                "57014" => "The read took longer than " + settings.OptionName("QueryTimeout") + " (" + timeout + ") and Postgres cancelled it." +
                           (relation?.Kind == DatabaseObjectKind.View
                               ? " A view runs its whole query for every page."
                               : " Filter on an indexed column, or raise QueryTimeout."),
                "42704" when relation?.RowSecurity == true =>
                    "Row-level security is on for this table, and one of its policies needs something this session does " +
                    "not have - often a setting the application sets for itself and the studio does not.",
                "42704" => "Postgres could not find an object the read needs.",
                "55P03" => "The read waited more than three seconds for a lock - somebody is changing this relation - and gave up.",
                "42P01" => "The relation no longer exists.",
                "42703" => "A column no longer exists: the relation changed since the page was opened.",
                _ when postgres.SqlState.StartsWith("22", StringComparison.Ordinal) =>
                    "A filter or key value does not fit its column's type.",
                _ => "Postgres refused the read.",
            };

            return new TableRowError(postgres.SqlState, sentence, postgres.MessageText);
        }

        return exception switch
        {
            _ when PostgresFailure.IsTimeout(exception) =>
                new TableRowError(string.Empty, "The read timed out before Postgres answered.", exception.Message),
            NpgsqlException => new TableRowError(string.Empty, "The database could not be reached.", exception.Message),
            _ => new TableRowError(string.Empty, "The read failed.", exception.Message),
        };
    }

    /// <summary>One cell of a row, from the columns its layout names.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="layout">Where the cell's expressions are.</param>
    /// <param name="caps">The caps.</param>
    /// <param name="overBudget">
    /// Whether the read's byte budget is spent, so the cell keeps only <see cref="TableRowCaps.OverBudget" />
    /// bytes.
    /// </param>
    internal static SqlCell ReadCell(NpgsqlDataReader reader, TableRowCellLayout layout, TableRowCaps caps, bool overBudget = false)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(caps);

        if (reader.IsDBNull(layout.ValueOrdinal))
        {
            return SqlCell.Null;
        }

        switch (layout.Shape)
        {
            case TableRowCellShape.Native:
                try
                {
                    return Formatter.Format(reader.GetValue(layout.ValueOrdinal), layout.Type);
                }
                catch (Exception exception) when (exception is InvalidCastException or NotSupportedException or OverflowException)
                {
                    // A timestamp outside .NET's range, say: the page says so rather than losing the row.
                    return new SqlCell("(cannot read " + layout.Type + ")", SqlCellKind.Text, false, 0);
                }

            case TableRowCellShape.Binary:
                return TableRowService.BinaryCell(
                    reader.GetFieldValue<byte[]>(layout.ValueOrdinal),
                    reader.GetInt32(layout.LengthOrdinal),
                    overBudget ? Math.Min(caps.Binary, Math.Max(caps.OverBudget / 2, 1)) : caps.Binary,
                    "\\x");

            default:
                int cap = layout.Shape == TableRowCellShape.Json ? caps.Json : caps.Text;

                return TableRowService.TextCell(
                    reader.GetString(layout.ValueOrdinal),
                    reader.GetInt32(layout.LengthOrdinal),
                    overBudget ? Math.Min(cap, caps.OverBudget) : cap,
                    TableRowQueryBuilder.KindOf(layout.Type));
        }
    }

    private static readonly SqlValueFormatter Formatter = new();

    /// <summary>
    /// What the server of this version can walk by: Postgres 14 range-scans by <c>ctid</c>; before it a table with no key pages by offset, and the page says so.
    /// </summary>
    /// <param name="server">The server's version, as its connection reports it.</param>
    internal static RowWalkCapabilities Walk(Version server)
    {
        ArgumentNullException.ThrowIfNull(server);

        return new RowWalkCapabilities(
            server.Major >= 14,
            "Postgres before 14 cannot range-scan by ctid, so a table with no key pages by offset.");
    }

    /// <summary>A little past the server-side <c>statement_timeout</c>, which is what should fire.</summary>
    internal static int CommandTimeoutSeconds(IStudioSettings settings) => (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;

    /// <summary>One open connection and what it knows of the server.</summary>
    private sealed class PostgresRowSession(NpgsqlConnection connection, IStudioSettings settings) : IDatabaseRowSession
    {
        /// <inheritdoc />
        public RowWalkCapabilities WalkCapabilities { get; } = Walk(connection.PostgreSqlVersion);

        /// <inheritdoc />
        public Task<T> InTransactionAsync<T>(
            int maxRows,
            TimeSpan? statementTimeout,
            Func<IDatabaseRowTransaction, CancellationToken, Task<T>> work,
            CancellationToken cancellationToken)
        {
            var session = new ReadOnlySqlSession(new ReadOnlySqlOptions
            {
                StatementTimeout = statementTimeout ?? settings.QueryTimeout,
                Role = settings.SqlConsoleRole,
                MaxRows = Math.Max(maxRows, 1),
            });

            return session.InTransactionAsync(
                connection,
                (transaction, token) => work(new PostgresRowTransaction(connection, transaction, settings), token),
                cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => connection.DisposeAsync();
    }

    /// <summary>The reads of one read-only transaction.</summary>
    private sealed class PostgresRowTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction, IStudioSettings settings) : IDatabaseRowTransaction
    {
        private int CommandTimeout => CommandTimeoutSeconds(settings);

        /// <inheritdoc />
        public async Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<TableRowCellLayout>) statement;
            List<TableRow> rows = [];
            List<string?> sortValues = [];
            RowSqlLayout<TableRowCellLayout> layout = built.Layout;
            IReadOnlyList<string> keyColumns = layout.KeyColumns;
            var budget = new TableRowService.CellBudget(caps);

            await using NpgsqlCommand command = built.CreateCommand(connection, transaction, CommandTimeout);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                Dictionary<string, string>? key = null;

                if (layout.KeyOrdinals.Count > 0)
                {
                    key = new Dictionary<string, string>(StringComparer.Ordinal);

                    for (int i = 0; i < layout.KeyOrdinals.Count; i++)
                    {
                        key[keyColumns[i]] = reader.GetString(layout.KeyOrdinals[i]);
                    }
                }

                string? locator = layout.LocatorOrdinal >= 0 ? reader.GetString(layout.LocatorOrdinal) : null;
                sortValues.Add(layout.SortOrdinal >= 0 && !reader.IsDBNull(layout.SortOrdinal) ? reader.GetString(layout.SortOrdinal) : null);

                var cells = new SqlCell[layout.Cells.Count];

                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = budget.Keep(ReadCell(reader, layout.Cells[i], caps, budget.OverBudget));
                }

                rows.Add(new TableRow(key, locator, cells));
            }

            return new RowPageRead(rows, sortValues, budget.Shortened);
        }

        /// <inheritdoc />
        public async Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<TableRowCellLayout>) statement;
            TableRowCellLayout cell = built.Layout.Cells[0];

            await using NpgsqlCommand command = built.CreateCommand(connection, transaction, CommandTimeout);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return shell with { Found = false, Reason = "There is no row with that key - it may have been deleted or changed." };
            }

            if (reader.IsDBNull(cell.ValueOrdinal))
            {
                return shell with { Found = true, IsNull = true };
            }

            long length = reader.GetInt32(cell.LengthOrdinal);

            if (cell.Shape == TableRowCellShape.Binary)
            {
                byte[] bytes = reader.GetFieldValue<byte[]>(cell.ValueOrdinal);
                return shell with { Found = true, Bytes = bytes, Truncated = length > bytes.Length, FullLength = length };
            }

            string probe = reader.GetString(cell.ValueOrdinal);
            (string text, bool truncated) = TableRowService.CutToUtf8Bytes(probe, cap);

            return shell with { Found = true, Text = text, Truncated = truncated, FullLength = length };
        }

        /// <inheritdoc />
        public async Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(
            IRowStatement statement,
            IReadOnlyList<string> wanted,
            CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<TableRowCellLayout>) statement;

            await using NpgsqlCommand command = built.CreateCommand(connection, transaction, CommandTimeout);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            Dictionary<string, string?> values = new(StringComparer.Ordinal);

            for (int i = 0; i < wanted.Count; i++)
            {
                int ordinal = built.Layout.ValueOrdinals[i];
                values[wanted[i]] = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
            }

            return values;
        }

        /// <inheritdoc />
        public async Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken)
        {
            var built = (RowSqlStatement<TableRowCellLayout>) statement;

            await using NpgsqlCommand command = built.CreateCommand(connection, transaction, CommandTimeout);
            object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

            return (T) Convert.ChangeType(value!, typeof(T), CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// One scalar statement inside a savepoint, so that a reference check Postgres refuses - a column
        /// privilege the role lacks, a timeout - fails alone rather than aborting the transaction for the rest.
        /// </summary>
        public Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(
            IRowStatement statement,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken) =>
            AloneAsync(() => ScalarAsync<T>(statement, cancellationToken), statement, gate, budget, cancellationToken);

        /// <inheritdoc />
        public Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
            string schema,
            string name,
            long threshold,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken) =>
            AloneAsync(() => IsAboveThresholdAsync(schema, name, threshold, cancellationToken), null, gate, budget, cancellationToken);

        private async Task<(bool Ok, T Value, TableRowError? Error)> AloneAsync<T>(
            Func<Task<T>> run,
            IRowStatement? statement,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken)
        {
            const string savepoint = "ms_reference";

            await transaction.SaveAsync(savepoint, cancellationToken).ConfigureAwait(false);

            try
            {
                T value = await run().ConfigureAwait(false);
                await transaction.ReleaseAsync(savepoint, cancellationToken).ConfigureAwait(false);
                return (true, value, null);
            }
            catch (PostgresException exception)
            {
                await transaction.RollbackAsync(savepoint, cancellationToken).ConfigureAwait(false);

                TableRowError error = TableRowRedaction.Redact(Describe(exception, null, settings), gate, statement);

                if (exception.SqlState != "57014")
                {
                    return (false, default!, error);
                }

                // The per-check limit fired, not QueryTimeout: the sentence names the limit that did, and the
                // check is charged its whole limit - Postgres' timer can fire a hair before this process's
                // clock agrees that the time is up.
                budget.ChargeTimeout();
                return (false, default!, error with { Sentence = budget.TimeoutSentence });
            }
        }

        /// <inheritdoc />
        public async Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken)
        {
            var estimator = new CountEstimator
            {
                ExactCountThreshold = threshold,
                CommandTimeoutSeconds = CommandTimeout,
            };

            return await estimator.IsAboveThresholdAsync(connection, schema, name, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>The failure mask a reference check applies to what Postgres said, with no row source in hand.</summary>
internal static class TableRowRedaction
{
    /// <summary>
    /// <paramref name="error" /> with Postgres' message masked through <paramref name="gate" />'s withheld schemas (<see cref="PostgresErrorText" />) - every
    /// value <paramref name="statement" /> bound left as the visitor typed it.
    /// </summary>
    /// <param name="error">The failure as <see cref="PostgresRowSource" /> described it.</param>
    /// <param name="gate">The visitor's gate.</param>
    /// <param name="statement">The statement that failed.</param>
    public static TableRowError Redact(TableRowError error, DatabaseGate gate, IRowStatement? statement) =>
        error with
        {
            EngineMessage = PostgresErrorText.Redact(error.EngineMessage, gate.WithheldSchemas, statement?.BoundText ?? []),
        };
}
