using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Schema;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>
/// F07: an index another index of the same table already does the job of, judged by the core's <see cref="IndexRedundancyRule{TIndex}" />: the same columns in
/// the same order and direction, or a leading part of them. An index of a unique, primary or foreign key is never reported.
/// </summary>
[FirebirdHealthCheck("F07", HealthCostTier.Catalog, "Redundant index")]
internal sealed class RedundantIndexCheck : FirebirdHealthCheck<IReadOnlyList<FirebirdHealthIndexRow>>
{
    private static readonly Rule Shared = new();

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

        return new HealthVerdict([.. Redundant(facts).Select(Finding)], null);
    }

    /// <summary>The indexes of <paramref name="indexes" /> another one already does the job of.</summary>
    /// <param name="indexes">The indexes.</param>
    public static IReadOnlyList<CoveredIndex<FirebirdHealthIndexRow>> Redundant(IReadOnlyList<FirebirdHealthIndexRow> indexes) => Shared.Find(indexes);

    private static HealthFinding Finding(CoveredIndex<FirebirdHealthIndexRow> covered)
    {
        bool duplicate = covered.Kind == RedundancyKind.Duplicate;
        FirebirdHealthIndexRow index = covered.Index;

        return new HealthFinding
        {
            Code = "F07",
            Severity = duplicate ? HealthSeverity.Warning : HealthSeverity.Info,
            Title = IndexRedundancyTitle.Of(index.Name, covered.CoveredBy.Name),
            WhyItMatters =
                "Every insert, delete and update of its columns writes both, and both take pages; dropping the one that adds nothing leaves every lookup answered "
                + "by the other.",
            Subject = index.Name,
            Link = FirebirdHealthLinks.Table(index.Table, DatabaseObjectTab.Keys),
            Evidence =
            [
                new HealthEvidence("Table", index.Table),
                new HealthEvidence("Index", index.Name + " (" + Describe(index) + ")"),
                new HealthEvidence("Covered by", covered.CoveredBy.Name + " (" + Describe(covered.CoveredBy) + ")"),
            ],
            Remedy = FirebirdHealthQueries.DropIndex(index.Name) is { } sql
                ? HealthRemedy.ForMigration(sql, "Dropping it frees its pages for reuse; the database file does not shrink by itself.")
                : null,
            Reference = FirebirdReferences.Index,
        };

        static string Describe(FirebirdHealthIndexRow index) =>
            (index.Descending ? "descending " : string.Empty)
            + (index.Expression is { } expression ? "computed by " + expression : string.Join(", ", index.Columns))
            + (index.Condition is { } condition ? " " + condition : string.Empty);
    }

    private sealed class Rule : IndexRedundancyRule<FirebirdHealthIndexRow>
    {
        public override string TableKey(FirebirdHealthIndexRow index) => index.Table;

        public override string Name(FirebirdHealthIndexRow index) => index.Name;

        // An expression index has no columns of its own: what it indexes is its source, compared as the predicate is.
        public override IReadOnlyList<string> Columns(FirebirdHealthIndexRow index) => index.Expression is null ? index.Columns : ["(expression)"];

        public override string? Predicate(FirebirdHealthIndexRow index) =>
            index.Expression is null && index.Condition is null ? null : index.Expression + "\u001f" + index.Condition;

        public override bool IsUnique(FirebirdHealthIndexRow index) => index.Unique;

        public override bool IsValid(FirebirdHealthIndexRow index) => !index.Inactive;

        // A unique index refuses rows and a constraint's index goes with its constraint: neither is the studio's to call redundant.
        public override bool IsKept(FirebirdHealthIndexRow index) => index.Unique || index.Constraint is not null;

        // A Firebird index is ascending or descending as a whole, and one direction cannot answer the other's order.
        public override bool SameKey(FirebirdHealthIndexRow index, FirebirdHealthIndexRow cover, int key) =>
            index.Descending == cover.Descending && base.SameKey(index, cover, key);
    }
}
