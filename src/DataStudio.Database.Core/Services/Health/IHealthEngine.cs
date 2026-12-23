using DataStudio.Database.Services.Sources;

using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// The one seam between the health sweep and the database a module reads: which checks there are, and everything a sweep does that
/// only that module knows how to do. A module registers one; <see cref="HealthSweeper" /> does the rest - the order, the budgets, the
/// tiers, the history, the gates and the sweep's rules.
/// </summary>
internal interface IHealthEngine
{
    /// <summary>The module's checks.</summary>
    HealthRegistry Registry { get; }

    /// <summary>
    /// The category the sweeper logs under. The module names it, so that a host's filter on the category it has always seen keeps
    /// holding whichever assembly the sweeper is in.
    /// </summary>
    string SweeperLogCategory { get; }

    /// <summary>Opens one sweep's own state: its connection, and whatever it reads through. Opens nothing by itself.</summary>
    /// <param name="request">The sweep.</param>
    IHealthEngineSweep BeginSweep(HealthEngineRequest request);
}

/// <summary>What one sweep hands the module to open its state with.</summary>
/// <param name="Source">The database, resolved with no tenant - the resolver's own record.</param>
/// <param name="Kind">Which tiers run.</param>
/// <param name="Now">When the sweep began.</param>
/// <param name="StatementTimeout">The longest one statement of the sweep may run.</param>
/// <param name="LockTimeout">A test's shorter lock wait; <see langword="null" />, always in a host, is the module's default.</param>
/// <param name="Services">The sweep's own DI scope, from the root container.</param>
/// <param name="StudioRuntime">The libraries the module's sources run on.</param>
/// <param name="Memo">The sweep's shared reads.</param>
/// <param name="Logger">The sweeper's logger.</param>
/// <param name="SweepToken">The sweep's budget, which also ends when the caller gives the sweep up.</param>
internal sealed record HealthEngineRequest(
    ResolvedSource Source,
    HealthSweepKind Kind,
    DateTimeOffset Now,
    TimeSpan StatementTimeout,
    TimeSpan? LockTimeout,
    IServiceProvider Services,
    IStudioRuntime StudioRuntime,
    HealthSweepMemo Memo,
    ILogger Logger,
    CancellationToken SweepToken);

/// <summary>One sweep's state in a module, disposed with the sweep.</summary>
internal interface IHealthEngineSweep : IAsyncDisposable
{
    /// <summary>
    /// The context of one check, with a statement log of its own: what it ran is
    /// <see cref="HealthCheckContextBase.Statements" />.
    /// </summary>
    HealthCheckContextBase CreateContext();

    /// <summary>
    /// What the module samples of its own once every gatherer of a regular sweep has run and its budget has not: numbers no check
    /// judges. Never throws but for <paramref name="cancellationToken" />.
    /// </summary>
    /// <param name="cancellationToken">Cancels the whole sweep.</param>
    Task<IReadOnlyList<HealthSamplePart>> SampleAfterGatherAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<HealthSamplePart>>([]);

    /// <summary>
    /// What the module samples, and concludes, before this sweep's sample is written: more numbers, and one result of its own
    /// that <see cref="HealthSweep.Engine" /> keeps for a regular sweep.
    /// </summary>
    /// <param name="previous">The history before this sweep's sample, read only if asked for.</param>
    HealthPreHistory SampleBeforeHistory(Func<HealthHistoryView> previous) => HealthPreHistory.None;

    /// <summary>What the evaluators at one gate are handed.</summary>
    /// <param name="gate">The gate: a module hands nothing database-wide to an evaluator below it.</param>
    /// <param name="history">The history as that gate may see it.</param>
    HealthEvaluationBase CreateEvaluation(HealthGate gate, HealthHistoryView history);

    /// <summary>What a capped set of judged things left out, for the area that judges them; or <see langword="null" />.</summary>
    HealthCoverage? Coverage() => null;

    /// <summary>
    /// What an exception of the module's database, or of its driver, means - or <see langword="null" /> for one the module does not
    /// know, which the sweeper words itself.
    /// </summary>
    /// <param name="exception">What a gatherer threw.</param>
    /// <param name="budgetExpired">Whether the check's budget had run out.</param>
    (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired);

    /// <summary>A problem with whatever only the module can add to it, such as which role a refused read ran as. Never throws.</summary>
    /// <param name="context">The check's context.</param>
    /// <param name="info">The check.</param>
    /// <param name="exception">What it threw.</param>
    /// <param name="problem">The problem as <see cref="Classify" /> worded it.</param>
    Task<HealthCheckProblem> CompleteProblemAsync(
        HealthCheckContextBase context,
        HealthCheckInfo info,
        Exception exception,
        HealthCheckProblem problem) => Task.FromResult(problem);

    /// <summary>Whether the database would not take a connection - one problem, logged once rather than once per check.</summary>
    /// <param name="exception">What was thrown.</param>
    bool IsConnectionFailure(Exception exception);
}

/// <summary>What a module adds to a sweep before its sample is written.</summary>
/// <param name="Samples">More numbers for the sample.</param>
/// <param name="Result">What the module concluded, which the sweep carries and never reads.</param>
internal sealed record HealthPreHistory(IReadOnlyList<HealthSamplePart> Samples, object? Result)
{
    /// <summary>Nothing to add.</summary>
    public static HealthPreHistory None { get; } = new([], null);
}

/// <summary>
/// What a capped set of judged things left out, said by every check of its area (design R5): a set's quiet is never read as a clean
/// bill for what it did not judge.
/// </summary>
/// <param name="Area">The area whose checks judge the set.</param>
/// <param name="Whole">What was judged, counted over everything the sweep admitted; <see langword="null" /> when that is everything.</param>
/// <param name="OwnSchemas">The same counted over the source's own schemas alone (G1M F6, H1).</param>
internal sealed record HealthCoverage(HealthAreaInfo Area, string? Whole, string? OwnSchemas)
{
    /// <summary>
    /// <paramref name="verdict" /> with what was left out said in it - every finding's caveat and the status note end with
    /// "Judged: the 2,000 largest of 3,412 ... by estimated size ..." - and unchanged with no <paramref name="coverage" />.
    /// </summary>
    /// <param name="verdict">A check's verdict.</param>
    /// <param name="coverage">What was judged, or <see langword="null" /> for everything.</param>
    public static HealthVerdict Said(HealthVerdict verdict, string? coverage)
    {
        ArgumentNullException.ThrowIfNull(verdict);

        if (string.IsNullOrWhiteSpace(coverage))
        {
            return verdict;
        }

        string sentence = "Judged: " + coverage + ".";

        return new HealthVerdict(
            [.. verdict.Findings.Select(finding => finding with { Caveat = finding.Caveat is { Length: > 0 } caveat ? caveat + " " + sentence : sentence })],
            verdict.Note is { Length: > 0 } note ? note + " " + sentence : sentence);
    }
}
