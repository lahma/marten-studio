using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The kit's reference checks for an engine that sizes a relation only by a probe (REVIEW-2D F1): one row's references with N inbound keys settle every size on the one guarded call
/// already open, in order, under the budget - never a read of their own, never before the budget starts - and a probe that fails is that check's alone.
/// </summary>
public sealed class ReferenceProbeTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly ServiceProvider host = SqliteHost.Build();

    private IDatabaseSettings Settings => host.GetRequiredService<IDatabaseSettings>();

    public void Dispose() => host.Dispose();

    private static DatabaseForeignKeyInfo Key(string table) =>
        new("fk_" + table, "main", table, ["o"], "main", "parent", ["id"], true, null, true, "no action", "no action");

    private static CatalogRelationDetail Child(string table, long? estimate = null, bool indexed = false, IReadOnlyList<string>? partialNotNull = null, bool partial = false) =>
        new(
            new CatalogRelation(null, "main", table, DatabaseObjectKind.Table, estimate, 0, false, true, false, true, 0, null, null, true),
            [],
            [],
            indexed || partial ? [new CatalogIndex("ix_" + table, "CREATE INDEX", false, false, true, partial, false, ["o"], NotNullColumns: partialNotNull)] : [],
            [],
            CatalogList<CatalogForeignKey>.Empty,
            CatalogList<CatalogViewDependency>.Empty);

    private static TableRowService.InboundCheck Pending(string table, CatalogRelationDetail child) =>
        new(Key(table), RowInboundState.Counted, null, null) { Pending = child };

    private TableRowService Service(IDatabaseRowSource rows) => new(null!, null!, rows, SqliteEngine.Instance, null!, Settings, null!, null!, null!);

    private static ReferenceBudget Budget() => new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), "SqliteOptions.QueryTimeout", SqliteText.Instance);

    private static DatabaseRowGrant Grant() => new(null!, null!, null!, null!, null, null!);

    private static Task<TableRowReferences> ReadAsync(TableRowService service, ScriptedTransaction transaction, List<TableRowService.InboundCheck> inbound, ReferenceBudget budget) =>
        service.ReadReferencesAsync(transaction, Grant(), new FakeStatement("select key"), ["id"], [], inbound, [], budget, Token);

    [Fact]
    public async Task N_inbound_keys_with_no_estimate_probe_on_the_one_open_transaction_each_before_its_count_and_all_under_the_budget()
    {
        ScriptedTransaction transaction = new();
        ReferenceBudget budget = Budget();
        List<TableRowService.InboundCheck> inbound = [.. Enumerable.Range(1, 5).Select(i => Pending("child" + i, Child("child" + i)))];

        TableRowReferences references = await ReadAsync(Service(new ScriptedRowSource()), transaction, inbound, budget);

        transaction.Calls.Should().Equal(
            "key",
            "probe child1", "count child1",
            "probe child2", "count child2",
            "probe child3", "count child3",
            "probe child4", "count child4",
            "probe child5", "count child5");
        transaction.Calls[0].Should().Be("key", "the budget starts before the first statement, so every probe after it is charged to it");
        references.Inbound.Should().HaveCount(5).And.OnlyContain(static x => x.State == RowInboundState.Counted && x.Count == 3);
    }

    [Fact]
    public async Task A_table_above_the_threshold_with_no_index_leading_with_the_key_is_not_counted_and_one_with_an_index_is_counted_without_a_probe()
    {
        ScriptedTransaction transaction = new() { ProbeSays = true };
        TableRowService service = Service(new ScriptedRowSource());

        // An index that leads with the key decides it whatever the size, so the judgement leaves nothing pending and nothing is probed (REVIEW-2E F7).
        TableRowService.InboundCheck indexed = service.SettleSize(Key("indexed"), null!, Child("indexed", indexed: true));
        indexed.Pending.Should().BeNull();

        TableRowReferences references = await ReadAsync(service, transaction, [Pending("bare", Child("bare")), indexed], Budget());

        RowInboundReference bare = references.Inbound.Single(static x => x.Table == "bare");
        bare.State.Should().Be(RowInboundState.NotChecked);
        bare.Reason.Should().StartWith("Not counted: ").And.Contain(" is a large table (more than ").And.Contain(" and no index leads with ");
        references.Inbound.Single(static x => x.Table == "indexed").State.Should().Be(RowInboundState.Counted);
        transaction.Calls.Should().Equal("key", "probe bare", "count indexed");
    }

    [Fact]
    public async Task A_check_the_call_had_no_time_left_to_run_is_not_checked_and_never_failed()
    {
        ScriptedTransaction transaction = new() { ScalarsNotRun = true };
        List<TableRowService.InboundCheck> inbound = [Pending("child", Child("child", indexed: true))];

        TableRowReferences references = await ReadAsync(Service(new ScriptedRowSource()), transaction, inbound, Budget());

        RowInboundReference reference = references.Inbound.Should().ContainSingle().Which;
        reference.State.Should().Be(RowInboundState.NotChecked, "the same cause shows the same state wherever it is found: a spent budget is not checked");
        reference.Reason.Should().Be("Not checked: no time left");
    }

    [Fact]
    public async Task A_probe_that_fails_is_that_checks_value_and_the_checks_after_it_still_run()
    {
        ScriptedTransaction transaction = new() { FailProbeOf = "child2" };

        TableRowReferences references = await ReadAsync(
            Service(new ScriptedRowSource()),
            transaction,
            [Pending("child1", Child("child1")), Pending("child2", Child("child2")), Pending("child3", Child("child3"))],
            Budget());

        references.Error.Should().BeNull("a probe failure never fails the row's references");
        references.Inbound.Select(static x => x.State).Should().Equal(RowInboundState.Counted, RowInboundState.NotChecked, RowInboundState.Counted);
        references.Inbound[1].Reason.Should().Be("probe refused");
        transaction.Calls.Should().NotContain("count child2");
    }

    [Fact]
    public void A_relation_the_engine_can_only_size_by_a_probe_is_left_pending_and_any_other_is_settled_from_the_catalog_before_the_call()
    {
        ScriptedRowSource rows = new();
        TableRowService service = Service(rows);
        DatabaseForeignKeyInfo key = Key("child");

        // No estimate and the engine says Probe: nothing is decided, and nothing is asked of the database here.
        TableRowService.InboundCheck pending = service.SettleSize(key, null!, Child("child"));
        (pending.State, pending.Pending is not null, pending.Reason).Should().Be((RowInboundState.Counted, true, null));

        // An estimate settles it from the catalog whatever the engine says: above the threshold with no index it is declined, and with one it is counted.
        long above = Settings.ExactCountThreshold + 1;
        service.SettleSize(key, null!, Child("child", estimate: above)).State.Should().Be(RowInboundState.NotChecked);
        service.SettleSize(key, null!, Child("child", estimate: above, indexed: true)).State.Should().Be(RowInboundState.Counted);
        service.SettleSize(key, null!, Child("child", estimate: 5)).Should().Match<TableRowService.InboundCheck>(static x => x.State == RowInboundState.Counted && x.Pending == null);

        // A partial index that leaves out only NULL keys finds the pointing rows (an = never matches a NULL); any other partial index does not (#190).
        service.SettleSize(key, null!, Child("child", estimate: above, partial: true, partialNotNull: ["o"])).State.Should().Be(RowInboundState.Counted);
        service.SettleSize(key, null!, Child("child", estimate: above, partial: true)).State.Should().Be(RowInboundState.NotChecked);
        service.SettleSize(key, null!, Child("child", estimate: above, partial: true, partialNotNull: ["x"])).State.Should().Be(RowInboundState.NotChecked);

        // An engine that sizes from the catalog says Large or Small, and is never asked to probe.
        rows.Judgement = RowSizeJudgement.Large;
        service.SettleSize(key, null!, Child("child")).State.Should().Be(RowInboundState.NotChecked);
        rows.Judgement = RowSizeJudgement.Small;
        service.SettleSize(key, null!, Child("child")).Should().Match<TableRowService.InboundCheck>(static x => x.State == RowInboundState.Counted && x.Pending == null);
    }

    [Fact]
    public async Task The_probe_is_asked_about_a_threshold_that_is_never_negative()
    {
        // The option refuses a negative value, so the clamp is the kit's own, asked directly; the zero the option allows reaches the probe as zero.
        TableRowService.ProbeThreshold(-5).Should().Be(0);
        TableRowService.ProbeThreshold(0).Should().Be(0);
        TableRowService.ProbeThreshold(100_000).Should().Be(100_000);

        using ServiceProvider zero = SqliteHost.Build(static o => o.ExactCountThreshold = 0);
        ScriptedTransaction transaction = new();

        await ReadAsync(
            new TableRowService(null!, null!, new ScriptedRowSource(), SqliteEngine.Instance, null!, zero.GetRequiredService<IDatabaseSettings>(), null!, null!, null!),
            transaction,
            [Pending("child1", Child("child1"))],
            Budget());

        transaction.Thresholds.Should().Equal(0L);
    }

    [Fact]
    public async Task A_key_whose_far_end_cannot_be_resolved_is_not_followed_and_the_other_references_of_the_row_still_show()
    {
        TableRowService service = Service(new ScriptedRowSource());
        DatabaseForeignKeyInfo broken = Key("broken") with { LinkedColumns = [] };
        DatabaseForeignKeyInfo wider = Key("wider") with { Columns = ["a", "b"], LinkedColumns = ["id"] };

        // Both directions say so before any catalog is read: the statement cannot be written, so none is.
        service.JudgeInboundBeforeTheCatalog(broken).Should().Match<TableRowService.InboundCheck>(static x => x.State == RowInboundState.NotChecked && x.Reason == TableRowService.UnresolvedKeyReason);
        service.JudgeInboundBeforeTheCatalog(wider)!.Reason.Should().Be(TableRowService.UnresolvedKeyReason);
        service.JudgeOutboundBeforeTheCatalog(broken with { LinkedSchema = "main", LinkedTable = "p", LinkedVisible = true })!.Reason.Should().Be(TableRowService.UnresolvedKeyReason);
        service.JudgeInboundBeforeTheCatalog(Key("fine")).Should().BeNull("a key that resolves is looked at");

        // And the row's other references still show.
        TableRowReferences references = await ReadAsync(
            service,
            new ScriptedTransaction(),
            [service.JudgeInboundBeforeTheCatalog(broken)!, Pending("fine", Child("fine"))],
            Budget());

        references.Inbound.Select(static x => x.State).Should().Equal(RowInboundState.NotChecked, RowInboundState.Counted);
        references.Inbound[0].Reason.Should().Be(TableRowService.UnresolvedKeyReason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Fakes
    // ---------------------------------------------------------------------------------------------------

    private sealed record FakeStatement(string Sql) : IRowStatement
    {
        public IReadOnlyList<string> ParameterNames => [];

        public IEnumerable<string?> BoundText => [];
    }

    private sealed class ScriptedRowSource : IDatabaseRowSource
    {
        public RowSizeJudgement Judgement { get; set; } = RowSizeJudgement.Probe;

        public RowSizeJudgement JudgeSize(CatalogRelation relation) => Judgement;

        public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) => new FakeStatement("count " + table);

        public IRowStatement BuildList(TableRowListSpec spec) => throw new NotSupportedException();

        public IRowStatement BuildRow(string schema, string name, IReadOnlyList<TableRowColumnRead> columns, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, TableRowCaps caps) => throw new NotSupportedException();

        public IRowStatement BuildCell(string schema, string name, TableRowColumnRead column, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, int cap) => throw new NotSupportedException();

        public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) => throw new NotSupportedException();

        public IRowStatement BuildKeyRead(string schema, string name, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, IReadOnlyList<string> wanted, string? locator = null) => throw new NotSupportedException();

        public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) => throw new NotSupportedException();

        public SqlCellKind KindOf(string? type) => throw new NotSupportedException();

        public bool IsReadFailure(Exception exception) => throw new NotSupportedException();

        public TableRowError Describe(Exception exception, CatalogRelation? relation) => throw new NotSupportedException();

        public bool IsExpected(TableRowError error, Exception exception) => throw new NotSupportedException();

        public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) => throw new NotSupportedException();

        public Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the references run on the session already open: no check opens another");
    }

    private sealed class ScriptedTransaction : IDatabaseRowTransaction
    {
        public List<string> Calls { get; } = [];

        public bool ProbeSays { get; set; }

        public string? FailProbeOf { get; set; }

        /// <summary>Whether every scalar answers that its check was not run for want of the call's time.</summary>
        public bool ScalarsNotRun { get; set; }

        public List<long> Thresholds { get; } = [];

        public Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(IRowStatement statement, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
        {
            Calls.Add("key");
            return Task.FromResult<IReadOnlyDictionary<string, string?>?>(wanted.ToDictionary(static x => x, static x => (string?) "1"));
        }

        public Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
            string schema,
            string name,
            long threshold,
            DatabaseGate gate,
            ReferenceBudget budget,
            CancellationToken cancellationToken)
        {
            Calls.Add("probe " + name);
            Thresholds.Add(threshold);
            return Task.FromResult(name == FailProbeOf
                ? (false, false, (TableRowError?) new TableRowError("SQLITE_BUSY", "probe refused", null))
                : (true, ProbeSays, (TableRowError?) null));
        }

        public Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(IRowStatement statement, DatabaseGate gate, ReferenceBudget budget, CancellationToken cancellationToken)
        {
            Calls.Add(((FakeStatement) statement).Sql);

            if (ScalarsNotRun)
            {
                return Task.FromResult<(bool, T, TableRowError?)>((false, default!, new TableRowError(string.Empty, "Not checked: no time left", null, NotRun: true)));
            }

            return Task.FromResult<(bool, T, TableRowError?)>((true, (T) Convert.ChangeType(3L, typeof(T), System.Globalization.CultureInfo.InvariantCulture), null));
        }

        public Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
