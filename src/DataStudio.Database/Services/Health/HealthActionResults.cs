using DataStudio.Services;

namespace DataStudio.Database.Services.Health;

/// <summary>How a press ended.</summary>
internal enum HealthActionOutcome
{
    /// <summary>It ran and has a result to draw.</summary>
    Done = 0,

    /// <summary>It was not run, for a reason the visitor can act on or at least read.</summary>
    Refused = 1,

    /// <summary>It was cut by <c>statement_timeout</c> or a lock that would not come.</summary>
    TimedOut = 2,

    /// <summary>It failed for a reason nobody chose; the server log has the details.</summary>
    Failed = 3,
}

/// <summary>
/// What a press answered: a summary and a bounded table, or a sentence. Held by the page and nowhere else.
/// </summary>
internal sealed record HealthActionResult
{
    /// <summary>The most rows a result carries; the runner cuts the rest.</summary>
    public const int MaxRows = 100;

    /// <summary>How it ended.</summary>
    public required HealthActionOutcome Outcome { get; init; }

    /// <summary>When it was read.</summary>
    public required DateTimeOffset RanAt { get; init; }

    /// <summary>How long it took, as the runner measured it; <see langword="null" /> for a press that never ran.</summary>
    public TimeSpan? Took { get; init; }

    /// <summary>For a refusal, a timeout or a failure: why, in words that name no value read.</summary>
    public string? Reason { get; init; }

    /// <summary>For a result: what it found, in a sentence.</summary>
    public string? Summary { get; init; }

    /// <summary>For a result: what its table is, for the scroll region's label.</summary>
    public string? TableLabel { get; init; }

    /// <summary>The table's headings.</summary>
    public IReadOnlyList<string> Columns { get; init; } = [];

    /// <summary>The table's rows, at most <see cref="MaxRows" />.</summary>
    public IReadOnlyList<HealthActionRow> Rows { get; init; } = [];

    /// <summary>What the result leaves out, or cannot say.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Remedies, held to the rules every finding's are (never DDL, never a privilege change).</summary>
    public IReadOnlyList<HealthRemedy> Remedies { get; init; } = [];

    /// <summary>What it ran, for "Show SQL": text and parameter names, never values.</summary>
    public IReadOnlyList<HealthStatement> Statements { get; init; } = [];

    /// <summary>What the audit entry says: counts only, never a value read. <see langword="null" /> to use <see cref="Reason" />.</summary>
    public string? AuditMessage { get; init; }

    /// <summary>The capability the audit entry is filed under, when it differs from the action's own.</summary>
    public StudioCapability? AuditCapability { get; init; }

    /// <summary>
    /// For a refusal because a capability is off, that capability; <see langword="null" /> when none was. The entry names it and is not filed under it: the Activity page shows nobody what is filed under
    /// a capability that is off (authorization.md, #288).
    /// </summary>
    public StudioCapability? CapabilityOff { get; init; }

    /// <summary>For a refusal, the policy that made it, which the audit names (event 9203); <see langword="null" /> when none did.</summary>
    public StudioPolicyKind? RefusedBy { get; init; }

    /// <summary>
    /// How the audit tells the press, when it differs from what <see cref="Outcome" /> says about the screen: <see langword="null" /> to use <see cref="AuditOutcome" />'s default
    /// (a done press succeeded, a press the studio did not run is refused, a timeout or a failure failed). An action sets it when the database was called and still answered a
    /// refusal to the screen - a role that may not read, a plan that could not be drawn - which is a failure, never a refusal, or when a plan ran and was only withheld, which succeeded.
    /// </summary>
    public StudioActionOutcome? AuditedAs { get; init; }

    /// <summary>How the audit tells this press: <see cref="AuditedAs" />, else by <see cref="Outcome" />.</summary>
    public StudioActionOutcome AuditOutcome => AuditedAs ?? Outcome switch
    {
        HealthActionOutcome.Done => StudioActionOutcome.Succeeded,
        HealthActionOutcome.Refused => StudioActionOutcome.Refused,
        _ => StudioActionOutcome.Failed,
    };

    /// <summary>A refusal.</summary>
    /// <param name="reason">Why, in words.</param>
    /// <param name="at">When.</param>
    public static HealthActionResult Refused(string reason, DateTimeOffset at) =>
        new() { Outcome = HealthActionOutcome.Refused, RanAt = at, Reason = reason };

    /// <summary>A statement that ran out of time, or of patience for a lock.</summary>
    /// <param name="reason">Why, in words.</param>
    /// <param name="at">When.</param>
    public static HealthActionResult TimedOut(string reason, DateTimeOffset at) =>
        new() { Outcome = HealthActionOutcome.TimedOut, RanAt = at, Reason = reason };

    /// <summary>A failure nobody chose.</summary>
    /// <param name="reason">Why, in words that carry no message from the server.</param>
    /// <param name="at">When.</param>
    public static HealthActionResult Failed(string reason, DateTimeOffset at) =>
        new() { Outcome = HealthActionOutcome.Failed, RanAt = at, Reason = reason };
}

/// <summary>One row of a result's table.</summary>
/// <param name="Cells">Its cells, one per column.</param>
internal sealed record HealthActionRow(IReadOnlyList<HealthActionCell> Cells);

/// <summary>One cell of a result's table, drawn as text (Blazor encodes it).</summary>
/// <param name="Text">What it says.</param>
internal sealed record HealthActionCell(string Text)
{
    /// <summary>A link to a studio screen, which carries the active scope as every finding's link does.</summary>
    public HealthLink? Link { get; init; }

    /// <summary>Drawn in the monospace face.</summary>
    public bool Mono { get; init; }

    /// <summary>Offers a copy button for the text.</summary>
    public bool Copy { get; init; }

    /// <summary>Right-aligned, as a number.</summary>
    public bool Number { get; init; }

    /// <summary>A time, drawn in the visitor's selected zone instead of <see cref="Text" />.</summary>
    public DateTimeOffset? Time { get; init; }
}

/// <summary>What a finding offers, for its card: the button, and what pressing it does.</summary>
/// <param name="Id">The action's id.</param>
/// <param name="Label">The button.</param>
/// <param name="Description">What it reads and costs.</param>
internal sealed record HealthActionOffer(string Id, string Label, string Description)
{
    /// <summary>
    /// The least gate a press runs under (the gate of the module's action): what lets the page leave out an offer whose
    /// gate its own report already says the visitor does not pass. The runner asks it again on every press all the same.
    /// </summary>
    public HealthGate Gate { get; init; }
}
