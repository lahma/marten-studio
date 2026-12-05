using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// The module's real row source, with every call the kit makes through it written down: how many guarded calls (<c>InTransactionAsync</c>) a read made, and which reads each one held.
/// What a service-level test of the list's withhold probe asks (REVIEW-2D): that the probe, where an engine needs one, runs on the call that reads the page and on no call of its own.
/// </summary>
internal sealed class RecordingRowSource(SqliteRowSource inner) : IDatabaseRowSource
{
    /// <summary>One entry per guarded call, each the reads it held, in order.</summary>
    public List<List<string>> Calls { get; } = [];

    /// <summary>What the bounded probe throws, when a test needs it to fail; <see langword="null" /> to let it run.</summary>
    public Exception? ProbeFails { get; set; }

    public IRowStatement BuildList(TableRowListSpec spec) => inner.BuildList(spec);

    public IRowStatement BuildRow(string schema, string name, IReadOnlyList<TableRowColumnRead> columns, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, TableRowCaps caps) =>
        inner.BuildRow(schema, name, columns, keyColumns, keyValues, locator, caps);

    public IRowStatement BuildCell(string schema, string name, TableRowColumnRead column, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, int cap) =>
        inner.BuildCell(schema, name, column, keyColumns, keyValues, locator, cap);

    public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) => inner.BuildCount(schema, name, filter, cap);

    public IRowStatement BuildKeyRead(string schema, string name, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, IReadOnlyList<string> wanted, string? locator = null) =>
        inner.BuildKeyRead(schema, name, keyColumns, keyValues, wanted, locator);

    public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) => inner.BuildExists(schema, name, columns, values);

    public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) =>
        inner.BuildInboundCount(schema, table, columns, values);

    public SqlCellKind KindOf(string? type) => inner.KindOf(type);

    public RowSizeJudgement JudgeSize(CatalogRelation relation) => inner.JudgeSize(relation);

    public bool IsReadFailure(Exception exception) => inner.IsReadFailure(exception);

    public TableRowError Describe(Exception exception, CatalogRelation? relation) => inner.Describe(exception, relation);

    public bool IsExpected(TableRowError error, Exception exception) => inner.IsExpected(error, exception);

    public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) => inner.RedactMessage(message, withheldSchemas, boundText);

    public async Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken) =>
        new Session(await inner.BeginReadAsync(grant, cancellationToken).ConfigureAwait(false), Calls, this);

    private sealed class Session(IDatabaseRowSession session, List<List<string>> calls, RecordingRowSource owner) : IDatabaseRowSession
    {
        public RowWalkCapabilities WalkCapabilities => session.WalkCapabilities;

        public Task<T> InTransactionAsync<T>(int maxRows, TimeSpan? statementTimeout, Func<IDatabaseRowTransaction, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
        {
            List<string> held = [];
            calls.Add(held);

            return session.InTransactionAsync(maxRows, statementTimeout, (transaction, token) => work(new Transaction(transaction, held, owner), token), cancellationToken);
        }

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }

    private sealed class Transaction(IDatabaseRowTransaction transaction, List<string> held, RecordingRowSource owner) : IDatabaseRowTransaction
    {
        public Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken)
        {
            held.Add("rows");
            return transaction.ReadRowsAsync(statement, caps, cancellationToken);
        }

        public Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken)
        {
            held.Add("cell");
            return transaction.ReadCellAsync(statement, shell, cap, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(IRowStatement statement, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
        {
            held.Add("key");
            return transaction.ReadKeyAsync(statement, wanted, cancellationToken);
        }

        public Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken)
        {
            held.Add("scalar");
            return transaction.ScalarAsync<T>(statement, cancellationToken);
        }

        public Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(IRowStatement statement, DatabaseGate gate, ReferenceBudget budget, CancellationToken cancellationToken)
        {
            held.Add("try scalar");
            return transaction.TryScalarAsync<T>(statement, gate, budget, cancellationToken);
        }

        public Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken)
        {
            held.Add("probe");

            if (owner.ProbeFails is { } failure)
            {
                throw failure;
            }

            return transaction.IsAboveThresholdAsync(schema, name, threshold, cancellationToken);
        }

        public Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
            string schema,
            string name,
            long threshold,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken)
        {
            held.Add("try probe");
            return transaction.TryIsAboveThresholdAsync(schema, name, threshold, gate, budget, cancellationToken);
        }
    }
}
