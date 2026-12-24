using System.Globalization;

using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>F02: the automatic sweep is switched off, so nothing moves the oldest transaction on unless somebody sweeps.</summary>
[FirebirdHealthCheck("F02", HealthCostTier.Catalog, "Automatic sweep is off", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class SweepOffCheck : FirebirdHealthCheck<FirebirdActivitySnapshot>
{
    /// <summary>The distance at which a database with no automatic sweep has gone past the interval the server ships with.</summary>
    internal const long DefaultInterval = 20_000;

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

        // Nothing writes to a read-only database, so there is nothing for a sweep to clean up.
        if (facts.State is not { SweepInterval: 0, ReadOnly: false })
        {
            return new HealthVerdict([], null);
        }

        long distance = facts.Gap.OldestSnapshot - facts.Gap.OldestTransaction;

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F02",
            Severity = distance > DefaultInterval ? HealthSeverity.Warning : HealthSeverity.Info,
            Title = "The database is never swept by itself",
            WhyItMatters =
                "A sweep reads the whole database, removes the row versions nobody can see any more and moves the oldest transaction on. With the sweep interval "
                + "at zero that happens only where rows are read again, and the record of old transactions keeps growing until somebody runs a sweep.",
            Evidence =
            [
                new HealthEvidence("Sweep interval", "0 (off)"),
                new HealthEvidence("Oldest snapshot minus oldest transaction", distance.ToString("N0", CultureInfo.InvariantCulture)),
            ],
            Remedy = HealthRemedy.ForRepair(
                "gfix -housekeeping 20000 <database>",
                "With the -user and -password of the owner or SYSDBA. Where the sweep is off on purpose, run gfix -sweep <database> yourself at a quiet time."),
            Reference = FirebirdReferences.SweepInterval,
        });
    }
}
