using System.Globalization;

namespace DataStudio.Database.Services.Health;

/// <summary>How the Health page, its cards and the Overview's tile word and colour what the advisor found.</summary>
internal static class HealthPresentation
{
    /// <summary>How many findings an Overview lists before it points at the Health page.</summary>
    private const int GlanceCount = 3;

    /// <summary>The findings an Overview lists (<c>HealthFindingsList</c>): the first that count, in the report's own order; none of a refused report.</summary>
    /// <param name="report">The report, or <see langword="null" /> while there is none.</param>
    /// <param name="isMuted">Whether this browser muted the finding with that key.</param>
    public static IReadOnlyList<HealthReportFinding> Glance(HealthReport? report, Func<string, bool> isMuted) =>
        report is null || report.Refusal != HealthRefusal.None
            ? []
            : [.. report.Findings.Where(x => x.Counts(isMuted)).Take(GlanceCount)];

    /// <summary>A severity as the page says it.</summary>
    public static string Label(HealthSeverity severity) => severity switch
    {
        HealthSeverity.Critical => "Critical",
        HealthSeverity.Warning => "Warning",
        _ => "Info",
    };

    /// <summary>What a count of one severity counts, in the header's status: "critical", "warning" or "warnings", "info".</summary>
    /// <param name="severity">The severity.</param>
    /// <param name="count">How many findings of it.</param>
    public static string SeverityNoun(HealthSeverity severity, int count) => severity switch
    {
        HealthSeverity.Critical => "critical",
        HealthSeverity.Warning => count == 1 ? "warning" : "warnings",
        _ => "info",
    };

    /// <summary>The chip class for a severity.</summary>
    public static string ChipClass(HealthSeverity severity) => severity switch
    {
        HealthSeverity.Critical => "ms-health-severity ms-health-severity-critical",
        HealthSeverity.Warning => "ms-health-severity ms-health-severity-warning",
        _ => "ms-health-severity ms-health-severity-info",
    };

    /// <summary>The tile colour for the worst severity, or for none.</summary>
    public static string TileColor(HealthSeverity? worst) => worst switch
    {
        HealthSeverity.Critical => "danger",
        HealthSeverity.Warning => "warning",
        HealthSeverity.Info => "info",
        _ => "success",
    };

    /// <summary>A status row's outcome, in words.</summary>
    /// <param name="outcome">How the check's last run ended.</param>
    /// <param name="findings">How many of its findings this visitor is shown.</param>
    /// <param name="withheld">
    /// Whether the count leaves findings out (<see cref="HealthCheckStatus.FindingsWithheld" />). Such a row never
    /// reads "nothing found": short of the check's gate it reads "findings not shown to you" whether or not there are
    /// any, and through the gate it says how many are shown and that others are not.
    /// </param>
    public static string OutcomeLabel(HealthCheckOutcome outcome, int findings, bool withheld = false) => outcome switch
    {
        HealthCheckOutcome.Checked when withheld && findings == 0 => "checked, findings not shown to you",
        HealthCheckOutcome.Checked when withheld => "checked, " + findings.ToString(CultureInfo.InvariantCulture) + " shown, others not shown to you",
        HealthCheckOutcome.Checked when findings == 0 => "checked, nothing found",
        HealthCheckOutcome.Checked when findings == 1 => "checked, 1 finding",
        HealthCheckOutcome.Checked => "checked, " + findings.ToString(CultureInfo.InvariantCulture) + " findings",
        HealthCheckOutcome.NotApplicable => "not applicable on this host",
        HealthCheckOutcome.Unavailable => "not checked",
        _ => "could not check",
    };

    /// <summary>
    /// ": the host's reason" after the "Accepted" label of a check's row, or nothing for a reason the host did not give.
    /// </summary>
    /// <param name="reason">The host's reason, as configured.</param>
    public static string AcceptedReasonText(string? reason) => string.IsNullOrWhiteSpace(reason) ? string.Empty : ": " + reason;

    /// <summary>
    /// Whether a check that could not run leaves the page's findings possibly short: it failed, or it ran out of time (a statement timeout, a lock
    /// wait, its own budget) or of the sweep's. What the host chose (no extension, a missing privilege) and the studio's own pool share are not
    /// this: they are stable states the status table lists, and a row the visitor is short of the gate of is not theirs to be told about.
    /// </summary>
    /// <param name="check">The check's status row.</param>
    public static bool CouldNotRun(HealthCheckStatus check)
    {
        ArgumentNullException.ThrowIfNull(check);

        return check.BelowGate is null
            && (check.Outcome == HealthCheckOutcome.Failed
                || (check.Outcome == HealthCheckOutcome.Unavailable
                    && check.UnavailableReason is HealthUnavailableReason.TimedOut or HealthUnavailableReason.SweepBudget));
    }

    /// <summary>The title of a report's empty state when no check ran, and what an Overview says of one in place of an all-clear.</summary>
    public const string NothingCheckedTitle = "Nothing could be checked";

    /// <summary>
    /// Whether a report has checks and none of them ran: nothing it does not say is good news, so nothing of it may read as an all-clear. A report with no
    /// check at all says nothing either way and keeps its words.
    /// </summary>
    /// <param name="report">The report.</param>
    public static bool NothingChecked(HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return report.Checks.Count > 0 && report.Checks.All(static x => x.Outcome != HealthCheckOutcome.Checked);
    }

    /// <summary>
    /// The text under <see cref="NothingCheckedTitle" />: the one reason every check gave, when they gave the same one, and otherwise where each says why.
    /// </summary>
    /// <param name="report">A report none of whose checks ran.</param>
    public static string NothingCheckedText(HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        List<string?> reasons = [.. report.Checks.Select(static x => x.Problem ?? x.Note).Distinct(StringComparer.Ordinal)];

        return "No check could run in this database, so this says nothing about its health. "
            + (reasons is [{ Length: > 0 } reason] ? reason : "The list below says why.");
    }

    /// <summary>A cost tier, in words.</summary>
    public static string TierLabel(HealthCostTier tier) => tier switch
    {
        HealthCostTier.InProcess => "configuration",
        HealthCostTier.Catalog => "catalog",
        HealthCostTier.BoundedData => "deeper",
        _ => "statements",
    };

    /// <summary>A findings count with its noun.</summary>
    public static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

    /// <summary>
    /// "3 findings not shown to you: needs the store policy ...": what the Overview says where it would otherwise say
    /// "nothing to report" - the Health page's notice, in the same words.
    /// </summary>
    /// <param name="count">How many findings this visitor is not shown.</param>
    /// <param name="reason">What it would take to see them, or <see langword="null" />.</param>
    public static string Withheld(int count, string? reason) =>
        Count(count, "finding") + " not shown to you" + (reason is { Length: > 0 } why ? ": " + why : string.Empty) + ".";
}
