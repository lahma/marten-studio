using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Schema;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>L04: a large share of the file is pages nothing uses.</summary>
[SqliteHealthCheck("L04", HealthCostTier.InProcess, "Much of the file is free pages", Reads = "file")]
internal sealed class FreePagesCheck : SqliteHealthCheck<SqliteStorageFacts>
{
    /// <summary>The free bytes above which a finding is worth making, however large the share.</summary>
    internal const long MinimumFreeBytes = 10L * 1024 * 1024;

    /// <inheritdoc />
    public override Task<SqliteStorageFacts> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Database.IsInMemory)
        {
            throw new HealthCheckNotApplicableException("An in-memory database has no file to give space back from.");
        }

        return context.ReadAsync(SqlitePageQueries.ReadStorageFacts, cancellationToken);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(SqliteStorageFacts facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        // Over a quarter of the file, and over the floor: a small file with half of it free is not worth a rewrite.
        if (facts.FreeBytes <= MinimumFreeBytes || facts.FreeBytes * 4 <= facts.PageBytes)
        {
            return new HealthVerdict([], null);
        }

        bool incremental = string.Equals(facts.AutoVacuum, "incremental", StringComparison.Ordinal);

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "L04",
            Severity = HealthSeverity.Info,
            Title = "Much of the database file is free pages",
            WhyItMatters =
                "Deleted rows leave their pages in the file, which keeps its size, is copied whole by every backup, and is read past. Later inserts reuse the "
                + "pages, so a file that will grow again needs nothing done.",
            Evidence =
            [
                new HealthEvidence("Free pages", SchemaFormat.Bytes(facts.FreeBytes)),
                new HealthEvidence("Of the file", SchemaFormat.Bytes(facts.PageBytes)),
                new HealthEvidence("Auto-vacuum", facts.AutoVacuum),
            ],
            Remedy = incremental
                ? new HealthRemedy(
                    "PRAGMA incremental_vacuum;",
                    "Run it from your application when the space is wanted back: it returns free pages without rewriting the file, and holds the write lock while it does.")
                : new HealthRemedy(
                    "PRAGMA auto_vacuum = INCREMENTAL;\nVACUUM;",
                    "Run the two in this order: the pragma changes nothing until a VACUUM has rewritten the whole file. VACUUM needs free disk space of about the file's "
                    + "size (up to twice that at worst) and no other connection writing, and it blocks every writer while it runs. After it, PRAGMA incremental_vacuum "
                    + "returns free pages without a rewrite."),
        });
    }
}
