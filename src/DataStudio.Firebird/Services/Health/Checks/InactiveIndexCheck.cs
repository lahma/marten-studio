using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>F06: an index that is switched off, which no query uses and nothing keeps up to date.</summary>
[FirebirdHealthCheck("F06", HealthCostTier.Catalog, "Inactive index")]
internal sealed class InactiveIndexCheck : FirebirdHealthCheck<IReadOnlyList<FirebirdHealthIndexRow>>
{
    /// <inheritdoc />
    public override Task<IReadOnlyList<FirebirdHealthIndexRow>> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.IndexesAsync();
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(IReadOnlyList<FirebirdHealthIndexRow> facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new HealthVerdict([.. facts.Where(static x => x.Inactive).Select(Finding)], null);
    }

    // An inactive index of a constraint leaves the constraint unenforced, which is more than a slower query: the index is then no one's to drop.
    private static HealthFinding Finding(FirebirdHealthIndexRow index)
    {
        List<HealthEvidence> evidence = [new("Table", index.Table), new("Index", index.Name)];
        string? constraint = index.Constraint is null ? null : index.ConstraintName ?? index.Name;

        if (constraint is not null)
        {
            evidence.Add(new HealthEvidence("Constraint", constraint + " (" + index.Constraint + ")"));
        }

        return new HealthFinding
        {
            Code = "F06",
            Severity = constraint is null ? HealthSeverity.Info : HealthSeverity.Warning,
            Title = constraint is null
                ? "Index " + index.Name + " is switched off"
                : "Constraint " + constraint + " is not enforced: index " + index.Name + " is switched off",
            WhyItMatters = constraint is null
                ? "An inactive index is used by no query and checks nothing. It stays inactive until it is switched on again, which a restore with indexes "
                    + "deactivated, or a bulk load that switched it off, can leave undone."
                : "The constraint " + constraint + " is not enforced while its index is inactive: rows that break it may be in the table already, and no query "
                    + "uses the index. A restore with indexes deactivated, or a bulk load that switched it off, can leave it so.",
            Subject = index.Name,
            Link = FirebirdHealthLinks.Table(index.Table, DatabaseObjectTab.Keys),
            Evidence = evidence,
            Remedy = FirebirdHealthQueries.ActivateIndex(index.Name) is { } sql
                ? HealthRemedy.ForMigration(
                    sql,
                    (constraint is null
                        ? "Switching it on builds it from the table's rows. Drop it instead where nothing wants it. "
                        : (index.Constraint == "FOREIGN KEY" ? "Switch on the index of the key it refers to first, where that is off, too. " : string.Empty)
                            + "Switching it on builds it from the table's rows, and fails until the rows that break the constraint are gone, so find and correct "
                            + "those first. ")
                    + FirebirdWords.HealthNeedsTheTable)
                : null,
            Reference = FirebirdReferences.AlterIndex,
        };
    }
}
