using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>What L06 reads.</summary>
/// <param name="ForeignKeys">How many foreign keys the database declares.</param>
/// <param name="Enforced">Whether a connection opened with the application's own keywords enforces them.</param>
internal sealed record SqliteForeignKeyEnforcementFacts(int ForeignKeys, bool Enforced);

/// <summary>L06: foreign keys that a connection like the application's does not enforce.</summary>
[SqliteHealthCheck("L06", HealthCostTier.Catalog, "Foreign keys are declared but not enforced")]
internal sealed class ForeignKeysNotEnforcedCheck : SqliteHealthCheck<SqliteForeignKeyEnforcementFacts>
{
    /// <inheritdoc />
    public override async Task<SqliteForeignKeyEnforcementFacts> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<CatalogForeignKey> keys = await context.ForeignKeysAsync().ConfigureAwait(false);
        bool enforced = await context.ReadAsync(SqliteHealthQueries.ForeignKeysEnforced, cancellationToken).ConfigureAwait(false);

        return new SqliteForeignKeyEnforcementFacts(keys.Count, enforced);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(SqliteForeignKeyEnforcementFacts facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (facts.ForeignKeys == 0 || facts.Enforced)
        {
            return new HealthVerdict([], null);
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "L06",
            Severity = HealthSeverity.Warning,
            Title = "Foreign keys are declared and not enforced",
            WhyItMatters = "SQLite then accepts rows that point at nothing and runs no ON DELETE or ON UPDATE action, and says nothing.",
            Evidence = [new HealthEvidence("Declared foreign keys", facts.ForeignKeys.ToString(CultureInfo.InvariantCulture))],
            Caveat =
                "Read on a connection opened with the application's own connection string keywords. A PRAGMA foreign_keys the application runs on its "
                + "connections afterwards is not visible to the studio.",
            Remedy = new HealthRemedy(
                "Foreign Keys=True",
                "Add it to the connection string. Rows that already break a key are not found by this: run PRAGMA foreign_key_check first, since a later write to "
                + "such a row fails."),
        });
    }
}
