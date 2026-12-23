using DataStudio.Database.Internal.Sql;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The reads of one call of an engine whose failed statement leaves the transaction usable and has no statement timeout of its own to lean on: each reference check is held to a
/// limit of its own inside the call's, so a slow one fails alone and the checks after it still run.
/// </summary>
/// <typeparam name="TCell">Where one cell's expressions are in the select list.</typeparam>
internal abstract class TimeLimitedRowTransaction<TCell> : DatabaseRowTransaction<TCell>
{
    /// <summary>What the call keeps back from a check's limit, so that the check ends before the call's own limit does.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(100);

    private readonly TimeProvider timeProvider;
    private readonly long started;
    private readonly TimeSpan callBudget;

    /// <summary>
    /// Set once what the call had left stopped a check: the call's time is then gone. The check's timer can fire a few milliseconds before its limit has passed by the
    /// stopwatch <see cref="LimitOf" /> reads (it truncates to whole milliseconds and keeps a coarse clock: one kernel tick on Linux, the system timer on Windows), which
    /// would leave a sliver in which a quick next check starts past the call's time (task 5jk6). A call's checks run one after another, so nothing else reads it meanwhile.
    /// </summary>
    private bool callSpent;

    /// <summary>Creates the reads of one call.</summary>
    /// <param name="timeProvider">The clock of the call's budget.</param>
    /// <param name="started">The <see cref="TimeProvider.GetTimestamp" /> at which the call's budget started.</param>
    /// <param name="callBudget">How long the whole call may take.</param>
    protected TimeLimitedRowTransaction(TimeProvider timeProvider, long started, TimeSpan callBudget)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.timeProvider = timeProvider;
        this.started = started;
        this.callBudget = callBudget;
    }

    /// <summary>Runs <paramref name="run" /> under <paramref name="limit" />.</summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="limit">The longest it may run.</param>
    /// <param name="run">The work; the token it is handed is the one to read with.</param>
    /// <param name="cancellationToken">The call's.</param>
    /// <exception cref="StudioSourceTimeoutException">The limit stopped it.</exception>
    protected abstract Task<T> RunLimitedAsync<T>(TimeSpan limit, Func<CancellationToken, Task<T>> run, CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="exception" /> is a failure of the statement alone, so that the check says so and the next one runs.</summary>
    /// <param name="exception">The failure.</param>
    protected abstract bool IsCheckFailure(Exception exception);

    /// <summary>A failed check as the page's error.</summary>
    /// <param name="exception">The failure.</param>
    protected abstract TableRowError DescribeCheck(Exception exception);

    /// <summary>The bounded probe of whether a relation holds more than <paramref name="threshold" /> rows: it answers a row exactly when it does.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    protected abstract RowSqlStatement<TCell> Probe(string schema, string name, long threshold);

    /// <inheritdoc />
    public override Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(
        IRowStatement statement,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken) =>
        CheckAsync(token => ScalarAsync<T>(statement, token), budget, cancellationToken);

    /// <inheritdoc />
    public override Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken) =>
        HasRowAsync(Probe(schema, name, threshold), cancellationToken);

    /// <inheritdoc />
    public override Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
        string schema,
        string name,
        long threshold,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken) =>
        CheckAsync(token => IsAboveThresholdAsync(schema, name, threshold, token), budget, cancellationToken);

    /// <summary>
    /// The limit of one check: its own, or what is left of the call's less a margin, whichever is less - so a panel that runs slow fails per check, with the budget's sentence,
    /// and the call's own limit never reaches the References panel. Zero or less when there is no time left to start one, and zero once a check was stopped by what the call had
    /// left.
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

    private async Task<(bool Ok, T Value, TableRowError? Error)> CheckAsync<T>(
        Func<CancellationToken, Task<T>> run,
        ReferenceBudget budget,
        CancellationToken cancellationToken)
    {
        TimeSpan limit = LimitOf(budget);

        if (limit <= TimeSpan.Zero)
        {
            return NotStarted<T>(budget);
        }

        try
        {
            T value = await RunLimitedAsync(limit, run, cancellationToken).ConfigureAwait(false);
            return (true, value, null);
        }
        catch (StudioSourceTimeoutException) when (limit < budget.PerStatement)
        {
            // What the call had left stopped it, not the check's own limit: it is not checked for want of time, charged nothing, and says so in the budget's words; and the
            // call's time is gone, so no later check starts.
            callSpent = true;
            return NotStarted<T>(budget);
        }
        catch (StudioSourceTimeoutException exception)
        {
            // The per-check limit fired, not the call's: the sentence names the limit that did, and the check is charged its whole limit.
            budget.ChargeTimeout();
            return (false, default!, DescribeCheck(exception) with { Sentence = budget.TimeoutSentence });
        }
        catch (Exception exception) when (IsCheckFailure(exception))
        {
            return (false, default!, DescribeCheck(exception));
        }
    }
}
