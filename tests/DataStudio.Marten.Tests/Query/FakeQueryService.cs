using DataStudio.Database.Services.Query;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// What the Query page is given, said outright by a test.
/// </summary>
/// <remarks>
/// Hand-written rather than a mocking framework (AGENTS.md package budget): the data seam is our own set
/// of interfaces, and a fake that records what it was asked is smaller and far more readable than a
/// call-matching DSL. It can also throw the two refusals the page has to render - a capability denial and
/// a scope denial - which is the whole point of having a seam there. It is the SQL console's fake as well
/// (<see cref="ISqlConsoleService" />), because the Query page's SQL tab is the shared console panel over that seam
/// and a page test drives both modes through one object.
/// </remarks>
internal sealed class FakeQueryService : IQueryService, ISqlConsoleService
{
    /// <summary>The document types the picker is offered.</summary>
    public List<QueryDocumentTypeInfo> DocumentTypes { get; } = [];

    /// <summary>The examples the idle panel shows.</summary>
    public QueryExamples Examples { get; set; } = QueryExamples.None;

    /// <summary>What the Marten mode answers.</summary>
    public MartenQueryResult? MartenResult { get; set; }

    /// <summary>What the SQL console answers.</summary>
    public SqlConsoleResult? SqlResult { get; set; }

    /// <summary>What the Marten mode throws instead of answering.</summary>
    public Exception? MartenFailure { get; set; }

    /// <summary>
    /// When set, the fake runs the <em>real</em> clause guard over whatever the page handed it and answers
    /// its refusal, instead of returning <see cref="MartenResult" />.
    /// </summary>
    /// <remarks>
    /// A fake that always says yes cannot prove anything about text that has to be refused. This is not a
    /// second implementation of the service - it is one call to
    /// <see cref="QuerySqlComposer.CheckClause" />, the same call <c>QueryService</c> makes - and it exists
    /// so a page test can assert end to end that a clause arriving through a URL reaches the guard byte for
    /// byte. A carriage return that the router, the parameter binding or the editor turned into a line feed
    /// somewhere in between would be a clause the guard reads differently from the one Postgres runs, and
    /// no test that stopped at "the page sent something" would notice.
    /// </remarks>
    public bool UseRealClauseGuard { get; set; }

    /// <summary>What the real guard is told about <c>RunSql</c>, when it is running at all.</summary>
    public bool AllowNestedReads { get; set; } = true;

    /// <summary>What the SQL console throws instead of answering.</summary>
    public Exception? SqlFailure { get; set; }

    /// <summary>Every Marten request the page made.</summary>
    public List<MartenQueryRequest> MartenRequests { get; } = [];

    /// <summary>Every statement the page sent to the console.</summary>
    public List<string> Statements { get; } = [];

    /// <summary>Set to block the next run until <see cref="Release" /> is called, so "running" is visible.</summary>
    public TaskCompletionSource? Gate { get; set; }

    /// <summary>Whether the last run saw its token cancelled.</summary>
    public bool Cancelled { get; private set; }

    public FakeQueryService WithType(
        string alias,
        string typeName = "Person",
        bool conjoined = false,
        bool softDeleted = false)
    {
        DocumentTypes.Add(new QueryDocumentTypeInfo(
            alias,
            typeName,
            "DataStudio.Sample.Marten." + typeName,
            "studio",
            "mt_doc_" + alias,
            "\"studio\".\"mt_doc_" + alias + "\"",
            ["Name"],
            conjoined,
            softDeleted));

        return this;
    }

    public Task<IReadOnlyList<QueryDocumentTypeInfo>> ListDocumentTypesAsync(
        StudioScope scope,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<QueryDocumentTypeInfo>>(DocumentTypes);

    public Task<QueryExamples> BuildExamplesAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(Examples);

    public async Task<MartenQueryResult> RunMartenQueryAsync(
        StudioScope scope,
        MartenQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        MartenRequests.Add(request);

        await WaitAsync(cancellationToken);

        if (MartenFailure is not null)
        {
            throw MartenFailure;
        }

        if (UseRealClauseGuard)
        {
            SqlGuardResult guard = QuerySqlComposer.CheckClause(request.WhereClause, AllowNestedReads);

            if (!guard.Allowed)
            {
                return new MartenQueryResult(
                    request.Alias, [], string.Empty, [], TimeSpan.Zero, 50, true, null,
                    ExplainResult.Unavailable("The clause was never sent."), null, string.Empty,
                    SqlRejection.FromGuard(guard));
            }
        }

        return MartenResult ?? new MartenQueryResult(
            request.Alias, [],
            "select d.\"id\", d.\"data\"::text\nfrom \"studio\".\"mt_doc_person\" as d\nwhere 1 = 1\nlimit @limit",
            ["@limit = 50"], TimeSpan.FromMilliseconds(3), 50, true, null, null);
    }

    public async Task<SqlConsoleResult> RunSqlAsync(
        StudioScope scope,
        SqlConsoleRequest request,
        CancellationToken cancellationToken = default)
    {
        Statements.Add(request.Statement);

        await WaitAsync(cancellationToken);

        if (SqlFailure is not null)
        {
            throw SqlFailure;
        }

        return SqlResult ?? new SqlConsoleResult(
            [], [], false, 500, TimeSpan.FromMilliseconds(2), [], null, null);
    }

    /// <summary>X2: what a what-if answers, on either seam; hypopg not installed when a test says nothing.</summary>
    public Func<HypotheticalIndex, WhatIfResult>? WhatIf { get; set; }

    /// <summary>Every what-if asked of the console seam, with the statement it was for.</summary>
    public List<(string Statement, HypotheticalIndex Index)> ConsoleWhatIfs { get; } = [];

    /// <summary>Every what-if asked of Mode A, with the request it was for.</summary>
    public List<(MartenQueryRequest Request, HypotheticalIndex Index)> MartenWhatIfs { get; } = [];

    public Task<WhatIfResult> WhatIfAsync(StudioScope scope, string statement, HypotheticalIndex index, CancellationToken cancellationToken = default)
    {
        ConsoleWhatIfs.Add((statement, index));
        return Task.FromResult(AnswerWhatIf(index));
    }

    /// <summary>What the console answers a plan from the Plan page (X3); a refusal that says so when a test says nothing.</summary>
    public PlanRunResult? PlanResult { get; set; }

    public Task<PlanRunResult> PlanAsync(StudioScope scope, PlanRunRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(PlanResult ?? PlanRunResult.Refused(new SqlRejection("Fake", "The fake console was not told what to answer.", null, -1), 0));

    public Task<WhatIfResult> PlanWhatIfAsync(StudioScope scope, PlanRunRequest request, HypotheticalIndex index, CancellationToken cancellationToken = default) =>
        Task.FromResult(AnswerWhatIf(index));

    public Task<WhatIfResult> WhatIfAsync(StudioScope scope, MartenQueryRequest request, HypotheticalIndex index, CancellationToken cancellationToken = default)
    {
        MartenWhatIfs.Add((request, index));
        return Task.FromResult(AnswerWhatIf(index));
    }

    private WhatIfResult AnswerWhatIf(HypotheticalIndex index) =>
        WhatIf?.Invoke(index) ?? WhatIfResult.NotCompared(index, HypotheticalIndexAvailability.NotInstalledSentence, HypotheticalIndexState.NotInstalled);

    /// <summary>Lets a gated run finish.</summary>
    public void Release() => Gate?.TrySetResult();

    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        if (Gate is null)
        {
            return;
        }

        try
        {
            await Gate.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Cancelled = true;
            throw;
        }
    }

    /// <summary>A result with one row of two columns, one of them JSON and one of them NULL.</summary>
    public static SqlConsoleResult OneRow() =>
        new(
            [new SqlResultColumn("id", "uuid"), new SqlResultColumn("doc", "jsonb"), new SqlResultColumn("note", "text")],
            [
                [
                    new SqlCell("6f1b8b1e-0000-0000-0000-000000000001", SqlCellKind.Uuid, false, 36),
                    new SqlCell("""{"name":"Alice"}""", SqlCellKind.Json, false, 16),
                    SqlCell.Null,
                ],
            ],
            Truncated: false,
            RowLimit: 500,
            Duration: TimeSpan.FromMilliseconds(7),
            Notices: ["NOTICE: something happened"],
            Error: null,
            Rejection: null);
}
