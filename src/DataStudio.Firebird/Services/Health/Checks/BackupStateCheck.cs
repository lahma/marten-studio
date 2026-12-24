using System.Globalization;

using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>
/// F04: a database left locked for a file backup. While it is, changes go to a delta file beside it. A backup takes the lock for a moment, so it is a finding
/// only once sweeps at least an hour apart have seen it, with no sweep that saw it unlocked between them (<see cref="FirebirdHealthWatch" />).
/// </summary>
[FirebirdHealthCheck("F04", HealthCostTier.Catalog, "Database left in backup state", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class BackupStateCheck : FirebirdHealthCheck<FirebirdActivitySnapshot>
{
    /// <summary>Longer than a copy of a large database file takes, and short against the days a forgotten lock lasts.</summary>
    internal static readonly TimeSpan LeftAfter = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public override Task<FirebirdActivitySnapshot> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ActivityAsync();
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdActivitySnapshot facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (facts.State is not { } state || state.BackupState == 0)
        {
            return new HealthVerdict([], null);
        }

        TimeSpan locked = evaluation.Now - FirebirdHealthWatch.LockedSince(evaluation.History, evaluation.Now);

        if (locked < LeftAfter)
        {
            return HealthVerdict.Quiet("The database is locked for a backup now; it is reported if it still is after an hour.");
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F04",
            Severity = HealthSeverity.Warning,
            Title = "The database stays locked for a backup",
            WhyItMatters =
                "While a database is locked, its file is frozen for a copy and every change goes to a delta file beside it. Left that way, the delta grows without "
                + "limit, reads get slower, and a copy of the database file alone misses everything written since the lock.",
            Evidence =
            [
                new HealthEvidence("Backup state", state.BackupState == 1 ? "locked (changes go to the delta file)" : "merging the delta file back"),
                new HealthEvidence(
                    "Locked at every check since", Math.Floor(locked.TotalHours).ToString("0", CultureInfo.InvariantCulture) + " h ago"),
            ],
            Remedy = HealthRemedy.ForRepair(
                "nbackup -N <database>",
                "Only when no copy of the database file is running: this merges the delta file back and unlocks. A lock taken with ALTER DATABASE BEGIN BACKUP is "
                + "ended by ALTER DATABASE END BACKUP."),
            Reference = FirebirdReferences.BackupState,
        });
    }
}
