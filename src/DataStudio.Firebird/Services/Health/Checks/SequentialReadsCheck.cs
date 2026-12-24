using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>
/// F09: a table that was mostly read one record after another between two checks. The counters are the server's own since it opened the database, of the tables
/// the monitoring page lists, so two checks are compared, and only a server that keeps them for the whole database has them.
/// </summary>
[FirebirdHealthCheck("F09", HealthCostTier.Catalog, "Large sequential reads", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class SequentialReadsCheck : FirebirdHealthCheck<FirebirdActivitySnapshot>
{
    /// <summary>The series of the records read in the whole database, which a restart sets back.</summary>
    internal const string ReadsSeries = "firebird.record-reads";

    /// <summary>The series that says which start of the server the counters are of.</summary>
    internal const string StartSeries = "firebird.server-start";

    /// <summary>The series that says whether the list of tables was cut, so that a table it lacks is not known to have read nothing.</summary>
    internal const string CutSeries = "firebird.tables-cut";

    /// <summary>The family of a table's records read one after another.</summary>
    internal const string SequentialSeries = "firebird.sequential:";

    /// <summary>The family of a table's records read through an index.</summary>
    internal const string IndexedSeries = "firebird.indexed:";

    /// <summary>Fewer records than this between two checks are no load worth an index.</summary>
    internal const long MinimumSequential = 1_000_000;

    /// <summary>A table read mostly one record after another: the share of its records read that way.</summary>
    internal const double MinimumShare = 0.9;

    /// <inheritdoc />
    public override async Task<FirebirdActivitySnapshot> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Who sees only itself is shown no counter of the whole database, so that is asked first.
        FirebirdActivitySnapshot snapshot = await context.EveryConnectionAsync().ConfigureAwait(false);

        return snapshot.KeptDatabaseWide ? snapshot : throw new HealthCheckNotApplicableException(FirebirdWords.HealthReadsKeptPerConnection);
    }

    /// <inheritdoc />
    public override IEnumerable<HealthSamplePart> Sample(FirebirdActivitySnapshot facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        List<HealthSamplePart> parts =
        [
            new(ReadsSeries, facts.RecordReads) { Gate = HealthGate.Database },
            new(StartSeries, Start(facts.ServerStarted)) { Gate = HealthGate.Database },
            new(CutSeries, facts.MoreTables ? 1 : 0) { Gate = HealthGate.Database },
        ];

        foreach (FirebirdTableReads table in facts.Tables)
        {
            parts.Add(new HealthSamplePart(SequentialSeries + table.Name, table.Sequential) { Gate = HealthGate.Database });
            parts.Add(new HealthSamplePart(IndexedSeries + table.Name, table.Indexed) { Gate = HealthGate.Database });
        }

        return parts;
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdActivitySnapshot facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        HealthSample? earlier = evaluation.History.Samples.LastOrDefault(x => x.At < evaluation.Now && x.Values.ContainsKey(ReadsSeries));

        if (earlier is null)
        {
            return HealthVerdict.Quiet("Reads are compared between two checks; the next one judges them.");
        }

        if (FirebirdActivityAnalysis.Growth(Before(earlier, facts), facts) is not { } growth)
        {
            return HealthVerdict.Quiet("The server opened the database again since the check before, so its counters started again; the next check compares them.");
        }

        TimeSpan over = evaluation.Now - earlier.At;
        List<HealthFinding> findings = [];

        foreach ((string table, FirebirdReadGrowth read) in growth.OrderByDescending(static x => x.Value.Sequential).ThenBy(static x => x.Key, StringComparer.Ordinal))
        {
            double share = read.Sequential / (double) Math.Max(1, read.Sequential + read.Indexed);

            if (read.Sequential <= MinimumSequential || share <= MinimumShare)
            {
                continue;
            }

            findings.Add(new HealthFinding
            {
                Code = "F09",
                Severity = HealthSeverity.Info,
                Title = "Table " + table + " is read from end to end",
                WhyItMatters =
                    "Reading a large table from end to end, again and again, costs every page of it each time. A query that wants few of its rows is served by an "
                    + "index on the columns it filters on; one that wants most of them reads it whole on purpose.",
                Subject = table,
                Link = FirebirdHealthLinks.Table(table, DatabaseObjectTab.Keys),
                Evidence =
                [
                    new HealthEvidence("Table", table),
                    new HealthEvidence("Records read one after another", read.Sequential.ToString("N0", CultureInfo.InvariantCulture)),
                    new HealthEvidence("Share of its reads", Math.Floor(share * 100).ToString("0", CultureInfo.InvariantCulture) + " %"),
                    new HealthEvidence("Over", Math.Max(1, Math.Round(over.TotalMinutes)).ToString("0", CultureInfo.InvariantCulture) + " min"),
                ],
                Remedy = FirebirdHealthQueries.CreateIndex(table) is { } sql
                    ? HealthRemedy.ForMigration(
                        sql,
                        "First find the statements that read it: Monitoring lists one only while it runs, and the console shows the plan of one you suspect. Then "
                        + "index what they filter on. "
                        + FirebirdWords.HealthNeedsTheTable)
                    : null,
                Reference = FirebirdReferences.Index,
            });
        }

        return new HealthVerdict(findings, null);
    }

    /// <summary>The earlier sample as the read the shared judgement of growth compares with.</summary>
    private static FirebirdActivitySnapshot Before(HealthSample sample, FirebirdActivitySnapshot now) => new()
    {
        ReadAt = sample.At,
        Gap = now.Gap,
        SeesEveryConnection = true,
        KeptDatabaseWide = true,
        RecordReads = (long) sample.Values[ReadsSeries],
        MoreTables = sample.Values.GetValueOrDefault(CutSeries) != 0,
        ServerStarted = sample.Values.GetValueOrDefault(StartSeries) == Start(now.ServerStarted) ? now.ServerStarted : "started before",
        Tables =
        [
            .. now.Tables
                .Where(x => sample.Values.ContainsKey(SequentialSeries + x.Name) && sample.Values.ContainsKey(IndexedSeries + x.Name))
                .Select(x => new FirebirdTableReads(x.Name, (long) sample.Values[SequentialSeries + x.Name], (long) sample.Values[IndexedSeries + x.Name])),
        ],
    };

    /// <summary>A number for when the server started, which the history can keep: two starts are told apart, and nothing else is asked of it.</summary>
    private static double Start(string? started)
    {
        uint hash = 2166136261;

        foreach (char c in started ?? string.Empty)
        {
            hash = unchecked((hash ^ c) * 16777619);
        }

        return hash;
    }
}
