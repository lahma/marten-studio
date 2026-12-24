using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Schema;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Health.Checks;

/// <summary>What L05 reads.</summary>
/// <param name="WalBytes">The size of the <c>-wal</c> file; zero when there is none.</param>
internal sealed record SqliteWalFacts(long WalBytes);

/// <summary>
/// L05: a write-ahead log that stays large. A checkpoint held back by a long reader leaves one behind, and so does one large transaction: SQLite reuses the file
/// and does not shrink it, so the size alone does not say which.
/// </summary>
[SqliteHealthCheck("L05", HealthCostTier.InProcess, "Large write-ahead log", Reads = "file")]
internal sealed class LargeWalCheck : SqliteHealthCheck<SqliteWalFacts>
{
    /// <summary>The series the history keeps the log's size in.</summary>
    internal const string Series = "sqlite.wal-bytes";

    /// <summary>The size above which the log is large.</summary>
    internal const long MaximumBytes = 64L * 1024 * 1024;

    /// <inheritdoc />
    public override Task<SqliteWalFacts> GatherAsync(SqliteHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Database.IsInMemory)
        {
            throw new HealthCheckNotApplicableException("An in-memory database has no write-ahead log.");
        }

        // The path SQLite itself reports for main; the file system answers, and no byte of the file is read.
        return context.ReadAsync(
            static connection => new SqliteWalFacts(SqlitePageSource.FileSize(SqliteOverviewQueries.MainFile(connection), inMemory: false, "-wal") ?? 0),
            cancellationToken);
    }

    /// <inheritdoc />
    public override IEnumerable<HealthSamplePart> Sample(SqliteWalFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return [new HealthSamplePart(Series, facts.WalBytes) { Gate = HealthGate.Database }];
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(SqliteWalFacts facts, SqliteHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (facts.WalBytes <= MaximumBytes)
        {
            return new HealthVerdict([], null);
        }

        // Once is a burst of writes: two sweeps in a row is a checkpoint that does not happen.
        IReadOnlyList<(DateTimeOffset At, double Value)> points = evaluation.History.Trend(Series).Points;

        if (points.Count < 2 || points[^2].Value <= MaximumBytes)
        {
            return HealthVerdict.Quiet("The write-ahead log is large now; it is reported if it still is at the next check.");
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "L05",
            Severity = HealthSeverity.Warning,
            Title = "The write-ahead log stays large",
            WhyItMatters =
                "Either of two things leaves it large. A reader holds the checkpoint back: a checkpoint moves the log's pages into the database file and cannot "
                + "pass the oldest read transaction still open, so the log grows and reads get slower as they search it. Or one large transaction grew it: after "
                + "the checkpoint SQLite reuses the file and does not shrink it, so it keeps its size with nothing wrong but the space it takes.",
            Evidence = [new HealthEvidence("Write-ahead log", SchemaFormat.Bytes(facts.WalBytes))],
            Remedy = HealthRemedy.ForRepair(
                "PRAGMA wal_checkpoint(TRUNCATE);",
                "It also tells the two apart. It answers busy = 1 when a reader or writer is in the way: find and end that one, then run it again. Otherwise it "
                + "answers busy = 0 and the file is small again. PRAGMA journal_size_limit keeps the log from staying large afterwards."),
        });
    }
}
