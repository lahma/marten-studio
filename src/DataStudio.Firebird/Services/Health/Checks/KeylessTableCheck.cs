using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>What F10 reads.</summary>
/// <param name="Tables">The tables with no primary key and no unique constraint.</param>
/// <param name="HasReplication">Whether the server has replication of its own, which 3.0 does not.</param>
internal sealed record FirebirdKeylessFacts(IReadOnlyList<FirebirdKeylessTableRow> Tables, bool HasReplication);

/// <summary>F10: a persistent table with neither a primary key nor a unique constraint, so that no row of it can be named.</summary>
[FirebirdHealthCheck("F10", HealthCostTier.Catalog, "Table with no primary or unique key")]
internal sealed class KeylessTableCheck : FirebirdHealthCheck<FirebirdKeylessFacts>
{
    /// <inheritdoc />
    public override Task<FirebirdKeylessFacts> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Replication is Firebird 4.0's, and its applier finds a row by the primary key or else by a unique index. What it does without was seen on synchronous
        // replicas of 4.0 and 5.0.
        return context.ReadAsync(
            static async (session, token) => new FirebirdKeylessFacts(
                await FirebirdHealthQueries.ReadKeylessTablesAsync(session, token).ConfigureAwait(false),
                session.IsAtLeast(4)),
            cancellationToken);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdKeylessFacts facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new HealthVerdict(
        [
            .. facts.Tables.Select(table => new HealthFinding
            {
                Code = "F10",
                Severity = HealthSeverity.Info,
                Title = "Table " + table.Table + " has no key",
                WhyItMatters = Why(table.UniqueIndex, facts.HasReplication),
                Subject = table.Table,
                Link = FirebirdHealthLinks.Table(table.Table, DatabaseObjectTab.Keys),
                Evidence = [new HealthEvidence("Table", table.Table)],
                Remedy = FirebirdHealthQueries.AddPrimaryKey(table.Table) is { } sql
                    ? HealthRemedy.ForMigration(
                        sql, "Firebird refuses the constraint while the column allows NULL or holds a value twice. " + FirebirdWords.HealthNeedsTheTable)
                    : null,
                Reference = FirebirdReferences.Constraints,
            }),
        ], null);
    }

    private static string Why(FirebirdUniqueIndex index, bool replication) => index switch
    {
        FirebirdUniqueIndex.EveryRow =>
            "With no primary key and no unique constraint, only a unique index keeps its rows apart, and no foreign key can refer to it"
            + (replication ? "; replication finds its rows by the unique index, and stops with an error where two rows hold NULL in it." : "."),
        FirebirdUniqueIndex.SomeRows =>
            "With no primary key and no unique constraint, only a unique index with a condition keeps some of its rows apart, and no foreign key can refer to it"
            + (replication ? "; of a row outside the condition, replication stores an update as a second row and leaves out a delete." : "."),
        _ =>
            "With no key, nothing keeps a row from being stored twice and no statement can name one row alone"
            + (replication ? ", and an update or a delete of it stops replication with an error." : "."),
    };
}
