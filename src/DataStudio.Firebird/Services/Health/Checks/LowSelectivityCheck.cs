using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>
/// F08: an index on one column that has so few different values that reading through it filters little. A selectivity says nothing of a table's size, and in a
/// small table few different values are what there is, so the statistics themselves have to show a table of some size.
/// </summary>
[FirebirdHealthCheck("F08", HealthCostTier.Catalog, "Index of low selectivity")]
internal sealed class LowSelectivityCheck : FirebirdHealthCheck<IReadOnlyList<FirebirdHealthIndexRow>>
{
    /// <summary>A selectivity above this is fewer than ten different values: the index then reads more than a tenth of the table for each one.</summary>
    internal const double MaximumSelectivity = 0.1;

    /// <summary>The fewest rows the table is shown to have: below it, reading through an index or past it costs next to nothing.</summary>
    internal const double MinimumRows = 1_000;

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

        // A table has at least as many rows as an index of all of them has different keys: one divided by the smallest selectivity of its active indexes with no
        // condition that have a statistic. A partial index holds some rows only, so its statistic bounds nothing, and nothing is asked of one itself.
        ILookup<string, double> statistics = facts
            .Where(static x => !x.Inactive && x.Condition is null && x.Selectivity > 0)
            .ToLookup(static x => x.Table, static x => x.Selectivity!.Value, StringComparer.Ordinal);

        // One that F07 says to drop is not asked for its statistics too.
        HashSet<string> redundant = [.. RedundantIndexCheck.Redundant(facts).Select(static x => x.Index.Name)];

        // A unique index is selective by what it is, a foreign key's is Firebird's own, and an expression's value is not a column's. A selectivity of zero is one
        // that was never calculated.
        IEnumerable<FirebirdHealthIndexRow> low = facts.Where(x =>
            !x.Unique && !x.Inactive && x.Constraint != "FOREIGN KEY" && x.Condition is null && x.Columns.Count == 1 && x.Selectivity > MaximumSelectivity
            && 1 / statistics[x.Table].Min() >= MinimumRows && !redundant.Contains(x.Name));

        return new HealthVerdict(
        [
            .. low.Select(static index => new HealthFinding
            {
                Code = "F08",
                Severity = HealthSeverity.Info,
                Title = "Index " + index.Name + " filters little",
                WhyItMatters =
                    "An index on a column of few values leads to a large part of the table for each of them, which reads more pages than the table itself, and "
                    + "every write of the column keeps it up to date.",
                Subject = index.Name,
                Link = FirebirdHealthLinks.Table(index.Table, DatabaseObjectTab.Keys),
                Evidence =
                [
                    new HealthEvidence("Table", index.Table),
                    new HealthEvidence("Index", index.Name + " (" + index.Columns[0] + ")"),
                    new HealthEvidence("Selectivity last calculated", index.Selectivity!.Value.ToString("0.###", CultureInfo.InvariantCulture)),
                    new HealthEvidence(
                        "Different values then, about", Math.Round(1 / index.Selectivity.Value).ToString("0", CultureInfo.InvariantCulture)),
                ],
                Remedy = FirebirdHealthQueries.SetStatistics(index.Name) is { } sql
                    ? HealthRemedy.ForRepair(
                        sql,
                        "The number is from when it was last calculated, and the table's size is taken from the numbers of its other indexes, so calculate all of "
                        + "them again first. If this one stays high, drop the index in a migration, unless a query looks up one of its rare values.")
                    : null,
                Reference = FirebirdReferences.Statistics,
            }),
        ], null);
    }
}
