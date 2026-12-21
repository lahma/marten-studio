namespace DataStudio.Services;

/// <summary>
/// One thing a visitor changed, as the Activity page shows it.
/// </summary>
/// <param name="Timestamp">When it happened, in UTC.</param>
/// <param name="User">Who the circuit belonged to, or <c>anonymous</c>.</param>
/// <param name="Scope">What the action was aimed at, in the words of the module that recorded it.</param>
/// <param name="Action">What was done, named the way the page names it (for example <c>DeleteDocument</c>).</param>
/// <param name="Target">What it was done to - an alias and an id, a stream, a projection.</param>
/// <param name="Outcome">How it ended: it worked, it ran and failed, or the studio's own guard refused it. Failures and refusals are recorded too, which is the point.</param>
/// <param name="Message">The outcome, or the reason it failed or was refused.</param>
/// <param name="Capability">The capability it required, which the entry is filed under and which each module's gate judges it by, or <see langword="null" /> for something that needed none. A refusal's own naming is <see cref="RefusedBy" />.</param>
internal sealed record StudioActionLogEntry(
    DateTimeOffset Timestamp,
    string User,
    StudioAuditScope Scope,
    string Action,
    string Target,
    StudioActionOutcome Outcome,
    string? Message,
    string? Capability)
{
    /// <summary>
    /// Where this entry sits in the ring, counting from one. Assigned by
    /// <see cref="StudioActionLogService.Record" />; zero on an entry that was never recorded.
    /// </summary>
    /// <remarks>
    /// A record has value equality, so two identical actions - the same user deleting the same document
    /// twice, or a retried failure - are the same object as far as any dictionary or Blazor <c>@key</c>
    /// is concerned. The Activity page keys its rows on this instead, because a duplicate key makes the
    /// renderer reuse the wrong row. A monotonic counter rather than a timestamp: two entries can share
    /// a timestamp, and the ring is already ordered by insertion.
    /// </remarks>
    public long Sequence { get; init; }

    /// <summary>
    /// The capability a refusal names, for the Activity page's Capability column and 9232 only, when the refusing guard knew one the entry was not filed under (the Marten where-clause guard
    /// names <c>RunSql</c> though the clause is a read that needs no capability).
    /// </summary>
    /// <remarks>
    /// It names, and never gates. Who may see an entry is judged by each module's gate on <see cref="Capability" /> alone, as it always was: filing a refusal under the capability that
    /// refused it would hide the refusal from exactly the visitor it refused, when that capability is off.
    /// </remarks>
    public string? RefusedBy { get; init; }

    /// <summary>The outcome as the Activity page and the filter's text say it: <c>succeeded</c>, <c>failed</c> or <c>refused</c>.</summary>
    public string OutcomeText => Outcome switch
    {
        StudioActionOutcome.Succeeded => "succeeded",
        StudioActionOutcome.Refused => "refused",
        _ => "failed",
    };

    /// <summary>The state-dot class a one-line list draws for the outcome: success, the warning tone for a refusal, error for a failure.</summary>
    public string StateClass => Outcome switch
    {
        StudioActionOutcome.Succeeded => "ms-state-success",
        StudioActionOutcome.Refused => "ms-state-paused",
        _ => "ms-state-error",
    };
}

/// <summary>A module's scope as the audit records it (D34).</summary>
/// <param name="Kind">The module's key, which names the <see cref="IStudioAuditScopeGate" /> that judges the entry.</param>
/// <param name="Label">What the Activity page's Scope cell shows, in parts; the page joins them with a separator.</param>
/// <param name="Title">The Scope cell's <c>title</c>: the same scope spelled out.</param>
/// <param name="Value">The module's own immutable scope value, read only by its gate.</param>
internal sealed record StudioAuditScope(string Kind, IReadOnlyList<string> Label, string Title, object Value);

/// <summary>
/// The process's ring of recent actions, newest first.
/// </summary>
/// <remarks>
/// Singleton and bounded: this is a convenience the Activity page reads, not the record of what
/// happened - that is <c>StudioLog</c>, on the way to the application's own logging. Five
/// hundred entries is enough to answer "what did I just do" across a few circuits and small enough that
/// an idle process never notices it.
/// </remarks>
internal sealed class StudioActionLogService
{
    /// <summary>How many entries the ring keeps before the oldest falls out.</summary>
    public const int MaxEntries = 500;

    private readonly List<StudioActionLogEntry> entries = [];
    private readonly Lock gate = new();
    private long sequence;

    /// <summary>
    /// Keeps one action, dropping the oldest once the bound is reached, and stamps it with the next
    /// <see cref="StudioActionLogEntry.Sequence" />.
    /// </summary>
    /// <remarks>
    /// The sequence is assigned here rather than by the caller so that it is the ring's own count and
    /// nothing else can forge an ordering. Under the same lock as the insert, so the order of the
    /// sequence numbers is the order of the list.
    /// </remarks>
    public void Record(StudioActionLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (gate)
        {
            entries.Insert(0, entry with { Sequence = ++sequence });
            if (entries.Count > MaxEntries)
            {
                entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            }
        }
    }

    /// <summary>The most recent <paramref name="maxCount" /> entries, newest first.</summary>
    public IReadOnlyList<StudioActionLogEntry> GetLatest(int maxCount = MaxEntries)
    {
        int safeMaxCount = Math.Clamp(maxCount, 1, MaxEntries);
        lock (gate)
        {
            return entries.Take(safeMaxCount).ToList();
        }
    }
}
