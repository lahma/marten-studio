using DataStudio.Database.Services.Health;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>What L03 reads.</summary>
/// <param name="Indexes">How many indexes the schema holds.</param>
/// <param name="HasStatistics">Whether <c>sqlite_stat1</c> exists.</param>
internal sealed record SqliteStatisticsFacts(long Indexes, bool HasStatistics);

/// <summary>L03: a database with indexes that <c>ANALYZE</c> has never described to the planner.</summary>
[SqliteHealthCheck("L03", HealthCostTier.Catalog, "Planner statistics never collected")]
internal sealed class StatisticsNeverCollectedCheck : SqliteHealthCheck<SqliteStatisticsFacts>
{
    /// <inheritdoc />
    public override Task<SqliteStatisticsFacts> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.ReadAsync(
            static connection => new SqliteStatisticsFacts(SqliteHealthQueries.CountIndexes(connection), SqliteHealthQueries.HasStatisticsTable(connection)),
            cancellationToken);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(SqliteStatisticsFacts facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (facts.Indexes == 0 || facts.HasStatistics)
        {
            return new HealthVerdict([], null);
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "L03",
            Severity = HealthSeverity.Info,
            Title = "The planner has no statistics",
            WhyItMatters =
                "Without sqlite_stat1 the planner guesses how many rows an index lookup returns, and can choose the wrong index, or scan a table it could "
                + "have searched.",
            Evidence = [new HealthEvidence("Indexes, those of constraints included", facts.Indexes.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            Remedy = HealthRemedy.ForRepair(
                SqliteHealthQueries.CollectStatisticsStatements,
                "Run the two in this order, and again each time the data has changed a lot. The first has SQLite read at most about 400 rows of an index, so that "
                + "ANALYZE stays quick on a large one; ANALYZE holds the write lock while it runs."),
        });
    }
}
