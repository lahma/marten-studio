using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>F05: forced writes are off on a database that is written, so a crash of the machine can leave it damaged.</summary>
[FirebirdHealthCheck("F05", HealthCostTier.Catalog, "Forced writes are off", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class ForcedWritesCheck : FirebirdHealthCheck<FirebirdActivitySnapshot>
{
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

        if (facts.State is not { ForcedWrites: false, ReadOnly: false })
        {
            return new HealthVerdict([], null);
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F05",
            Severity = HealthSeverity.Warning,
            Title = "Forced writes are off",
            WhyItMatters =
                "Firebird keeps itself consistent by writing its pages in a careful order. With forced writes off the operating system decides when they reach the "
                + "disk, and a crash or a power cut can leave the database damaged, with committed transactions lost.",
            Evidence = [new HealthEvidence("Forced writes", "off")],
            Remedy = HealthRemedy.ForRepair(
                "gfix -write sync <database>",
                "With the -user and -password of the owner or SYSDBA. Writing gets slower; the safety is worth it for data that is not thrown away."),
            Reference = FirebirdReferences.ForcedWrites,
        });
    }
}
