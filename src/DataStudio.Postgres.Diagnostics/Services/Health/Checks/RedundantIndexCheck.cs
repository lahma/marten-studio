using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Schema;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Schema;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Services.Health.Checks;

/// <summary>What T04 reads: every index on the declared tables.</summary>
/// <param name="Indexes">The indexes, with where each comes from.</param>
internal sealed record RedundantIndexFacts(IReadOnlyList<IndexFacts> Indexes)
{
    /// <summary>The tables locked for a schema change, which are not judged this sweep (<see cref="HealthIndexRead.LockedTables" />).</summary>
    public IReadOnlySet<string> LockedTables { get; init; } = HealthIndexRead.Empty.LockedTables;

    /// <summary>
    /// What T05 reads, so the two checks judge together (#192): an index T05 reports as unused is not another's cover. <see langword="null" />
    /// - no joint judgement - in a unit test that states T04's facts alone.
    /// </summary>
    public UnusedIndexFacts? Unused { get; init; }

    /// <summary>
    /// The indexes built on a judged partitioned table's partitions that none of the table's own indexes holds
    /// (<see cref="HealthIndexRead.PartitionIndexes" />, #178): each is judged against the table's own valid indexes and the partition's
    /// others, never the other way round.
    /// </summary>
    public IReadOnlyList<IndexFacts> PartitionIndexes { get; init; } = [];

    /// <summary>
    /// The schemas of the judged tables that sit in the source's own schemas (<see cref="HealthIndexRead.OwnSchemas" />): a partition
    /// in one of them adds nothing to a finding's gate (<see cref="TableText.GatedSchemas" />).
    /// </summary>
    public IReadOnlySet<string> OwnSchemas { get; init; } = HealthIndexRead.Empty.OwnSchemas;
}

/// <summary>
/// T04: an index another valid index on the same table already does the whole job of.
/// </summary>
/// <remarks>
/// <para>
/// The judgement is <see cref="IndexRedundancy" />'s, and it is deliberately narrow: the same access method,
/// predicate, operator classes, collations and order, keys a leading prefix of a b-tree's or an exact
/// duplicate, and never a unique or primary-key index called redundant to one that enforces less. A redundant
/// index costs every write and buys no read.
/// </para>
/// <para>
/// <b>Never one that cannot be dropped.</b> Of two unique duplicates the one a foreign key depends on
/// (<c>conindid</c>) or the table's replica identity is kept and the other reported; when both are held, nothing
/// is reported. A constraint's index is reported only when the other is held, and then the words say
/// <c>ALTER TABLE ... DROP CONSTRAINT</c>, since Postgres refuses <c>DROP INDEX</c> on it (#184).
/// </para>
/// <para>
/// <b>Judged with T05</b> (#192). With <c>(a)</c> scanned and <c>(a, b)</c> never scanned, T04 would call <c>(a)</c> redundant to
/// <c>(a, b)</c> while T05 calls <c>(a, b)</c> unused, and following both leaves no index on <c>a</c>. So an index T05 reports is
/// never another's cover here, and an index whose only cover is one T05 reports is not reported by T04 - the row counts how many.
/// Both checks run <see cref="Redundant" /> and <see cref="UnusedIndexCheck.Select" /> over the same reads, in one sweep, at one gate.
/// </para>
/// <para>
/// <b>Only what a line can remove.</b> An index Marten adds by itself (<c>mt_deleted</c>, <c>mt_doc_type</c>,
/// <c>tenant_id</c>) or the event store declares is Marten's design, not the host's, and is never reported as
/// the redundant one - though it can be the one that covers another.
/// </para>
/// </remarks>
[HealthCheck("T04", HealthArea.Tables, HealthCostTier.Catalog, "Redundant index")]
internal sealed class RedundantIndexCheck : HealthCheck<RedundantIndexFacts>
{
    /// <inheritdoc />
    public override async Task<RedundantIndexFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        HealthIndexRead read = await HealthTables.IndexReadAsync(context).ConfigureAwait(false);

        // T05's reads, from the sweep's shared ones. A read the role may not make, or that is unavailable, leaves T04 judging alone,
        // as before: the cautious failures T05 itself takes (#192).
        UnusedIndexFacts? unused = null;
        try
        {
            unused = await UnusedIndexCheck.GatherSelectionAsync(context).ConfigureAwait(false);
        }
        catch (Exception exception) when (UnusedIndexCheck.IsCautiousFailure(exception))
        {
        }

        return new RedundantIndexFacts(read.Indexes) { LockedTables = read.LockedTables, Unused = unused, PartitionIndexes = read.PartitionIndexes, OwnSchemas = read.OwnSchemas };
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(RedundantIndexFacts facts, HealthEvaluation evaluation)
    {
        IndexFacts[] judged = [.. facts.Indexes.Concat(facts.PartitionIndexes).Where(x => !facts.LockedTables.Contains(x.Table.Key))];

        Dictionary<HealthIndexRow, IndexFacts> byRow = ByRow(judged);
        IReadOnlySet<HealthIndexRow> unused = facts.Unused is { } selected
            ? RowsOf(UnusedIndexCheck.Select(selected, evaluation).Reported)
            : NoRows;

        List<HealthFinding> findings = [];

        foreach (RedundantIndex found in Redundant(judged, unused))
        {
            findings.Add(Finding(byRow[found.Index], byRow[found.CoveredBy], found.Kind, facts.OwnSchemas, evaluation.TableRemedies));
        }

        string? note = HealthTables.WithLockedNote(KeptNote(KeptForUnused(judged, unused).Count), facts.LockedTables);
        return findings.Count == 0 ? HealthVerdict.Quiet(note) : new HealthVerdict(findings, note);
    }

    /// <summary>The indexes T04 reports: every one another index covers, but one that cannot be dropped or is not the host's to drop.</summary>
    /// <param name="judged">The indexes of the tables judged this sweep.</param>
    /// <param name="unused">
    /// The indexes T05 reports, which are no one's cover (<see cref="IndexRedundancy.Find" />'s <c>mayCover</c>); compared by
    /// reference, since the rows are the sweep's shared read (<see cref="RowsOf" />).
    /// </param>
    internal static IReadOnlyList<RedundantIndex> Redundant(IReadOnlyList<IndexFacts> judged, IReadOnlySet<HealthIndexRow> unused)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ArgumentNullException.ThrowIfNull(unused);

        Dictionary<HealthIndexRow, IndexFacts> byRow = ByRow(judged);

        IReadOnlyList<RedundantIndex> redundant = IndexRedundancy.Find(
            [.. judged.Select(static x => x.Row)],
            row => KeepRank(byRow[row]),
            unused.Count == 0 ? null : row => !unused.Contains(row));

        List<RedundantIndex> reported = [];

        foreach (RedundantIndex found in redundant)
        {
            IndexFacts index = byRow[found.Index];

            // A library's table is exempt from the index-design rules (issue #8, G1): its indexes are the library's design.
            if (index.Origin is IndexOrigin.PrimaryKey or IndexOrigin.Structural or IndexOrigin.EventStore || index.Table.ExemptFromIndexDesign)
            {
                continue;
            }

            // Never one that cannot go: a foreign key depends on it, or it is the table's replica identity (#184).
            if (index.Row.ReferencingKeys > 0 || index.Row.IsReplicaIdentity)
            {
                continue;
            }

            reported.Add(found);
        }

        return reported;
    }

    /// <summary>
    /// The pairs T04 does not report because the index that covers one is one T05 reports: each is a pair
    /// <see cref="Redundant" /> would give with no index excluded, whose cover is in <paramref name="unused" />, whose index is
    /// not, and which <see cref="Redundant" /> does not report once <paramref name="unused" /> covers no one (#192).
    /// </summary>
    internal static IReadOnlyList<RedundantIndex> KeptForUnused(IReadOnlyList<IndexFacts> judged, IReadOnlySet<HealthIndexRow> unused)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ArgumentNullException.ThrowIfNull(unused);

        if (unused.Count == 0)
        {
            return [];
        }

        HashSet<HealthIndexRow> reported = new(Redundant(judged, unused).Select(static x => x.Index), ReferenceEqualityComparer.Instance);

        return [.. Redundant(judged, NoRows).Where(x => unused.Contains(x.CoveredBy) && !unused.Contains(x.Index) && !reported.Contains(x.Index))];
    }

    /// <summary>The rows of the indexes T05 reports, as the set <see cref="Redundant" /> takes: compared by reference.</summary>
    internal static IReadOnlySet<HealthIndexRow> RowsOf(IEnumerable<UnusedIndexCandidate> reported)
    {
        ArgumentNullException.ThrowIfNull(reported);
        return new HashSet<HealthIndexRow>(reported.Select(static x => x.Index.Row), ReferenceEqualityComparer.Instance);
    }

    /// <summary>What the status row says of the indexes another covers that are not reported: a count, never a name.</summary>
    internal static string? KeptNote(int count) => count switch
    {
        0 => null,
        1 => "1 index another covers is not reported: the one that covers it is unused, and T05 reports that one instead - drop one of the two, never both.",
        _ => TableText.Count(count) + " indexes another covers are not reported: the one that covers each is unused, and T05 reports that one instead - drop one of each pair, never both.",
    };

    private static readonly IReadOnlySet<HealthIndexRow> NoRows = new HashSet<HealthIndexRow>(ReferenceEqualityComparer.Instance);

    private static Dictionary<HealthIndexRow, IndexFacts> ByRow(IEnumerable<IndexFacts> judged)
    {
        Dictionary<HealthIndexRow, IndexFacts> byRow = new(ReferenceEqualityComparer.Instance);
        foreach (IndexFacts index in judged)
        {
            byRow[index.Row] = index;
        }

        return byRow;
    }

    /// <summary>
    /// Which of two exact duplicates to keep: one a foreign key depends on, then the replica identity, then
    /// Marten's own over a declaration over a hand-made one, and among equals a constraint's index over a plain one.
    /// </summary>
    internal static int KeepRank(IndexFacts index)
    {
        ArgumentNullException.ThrowIfNull(index);

        return (index.Row.ReferencingKeys > 0 ? 100_000 : 0)
            + (index.Row.IsReplicaIdentity ? 10_000 : 0)
            + (KeepRank(index.Origin) * 10)
            + (index.Row.ConstraintName is not null ? 1 : 0);
    }

    /// <summary>Which of two exact duplicates to keep: Marten's own over a declaration over a hand-made one.</summary>
    internal static int KeepRank(IndexOrigin origin) => origin switch
    {
        IndexOrigin.PrimaryKey => 6,
        IndexOrigin.Structural => 5,
        IndexOrigin.EventStore => 4,
        IndexOrigin.Declared or IndexOrigin.Managed or IndexOrigin.Host => 3,
        IndexOrigin.Ignored => 2,
        _ => 1,
    };

    private static HealthFinding Finding(IndexFacts index, IndexFacts cover, RedundancyKind kind, IReadOnlySet<string> ownSchemas, IHealthTableRemedies? remedies)
    {
        StudioTable table = index.Table;
        IReadOnlyList<string> included = IndexRedundancy.IncludedBeyond(index.Row, cover.Row);
        string beyond = string.Join(", ", included);
        bool manyBeyond = included.Count > 1;
        string cover0 = cover.Row.Name;

        // The table's own index covers a partition's by the copy Postgres keeps on each partition: said once, after the name.
        string coverFirst = index.Row.Partition is not null && cover.Row.Partition is null ? cover0 + " (its copy on this partition)" : cover0;

        // The constraint, if any, is the partition's own table's.
        string tableName = index.Row.Partition is { } partition ? index.Row.PartitionSchema + "." + partition : table.Key;

        string first = kind switch
        {
            RedundancyKind.Duplicate =>
                "The index is an exact duplicate of " + coverFirst + ", with the same predicate, operator classes, collations and "
                + "order, so every query that could use it can use " + cover0 + " instead.",
            RedundancyKind.Prefix =>
                "The index is a leading prefix of " + coverFirst + "'s keys, with the same predicate, operator classes, collations and "
                + "order, so every query that could use it can use " + cover0 + " instead.",
            _ =>
                "The index has the same keys as " + coverFirst + ", which carries " + beyond + " besides as "
                + (manyBeyond ? "INCLUDE columns" : "an INCLUDE column")
                + ", with the same predicate, operator classes, collations and order, so every query that could use it - an "
                + "index-only scan too - can use " + cover0 + " instead.",
        };

        string removal = string.Empty;
        if (index.Row.ConstraintName is { } con)
        {
            removal = " It backs the constraint " + con + ", so Postgres refuses DROP INDEX: ALTER TABLE " + tableName
                + " DROP CONSTRAINT " + con + " removes the constraint and its index, and " + cover0
                + " goes on refusing the same duplicates.";
        }
        else if (index.Row.IsUnique)
        {
            string? reason = cover.Row.ReferencingKeys > 0
                ? "a foreign key depends on it, and Postgres refuses to drop an index a foreign key depends on"
                : cover.Row.IsReplicaIdentity
                    ? "it is the table's replica identity"
                    : cover.Row.ConstraintName is { } coverCon
                        ? "it backs the constraint " + coverCon
                        : null;

            if (reason is not null)
            {
                removal = " Keep " + cover0 + ": " + reason + ". This one is a plain unique index, which DROP INDEX removes while "
                    + cover0 + " goes on refusing the same duplicates.";
            }
        }

        string how = kind switch
        {
            RedundancyKind.Duplicate => "an exact duplicate",
            RedundancyKind.Prefix => "a leading prefix of a b-tree index",
            _ => "the same keys, and the other carries INCLUDE (" + beyond + ") besides",
        };

        return new HealthFinding
        {
            Code = "T04",
            Severity = HealthSeverity.Warning,
            Subject = index.Key,
            DocumentTypes = table.DocumentTypes,
            GatedSchemas = TableText.GatedSchemas(index, ownSchemas),
            Title = "Index " + index.Row.Name + " on " + TableText.Place(index) + " is redundant: " + cover.Row.Name + " already answers every lookup it answers",
            WhyItMatters =
                first
                + " Meanwhile every insert, every update that is not HOT and "
                + "every delete maintains both, and both take space in the buffer cache."
                + removal
                + (index.Origin == IndexOrigin.Undeclared
                    ? " Nothing declares it, so the next apply drops it anyway (AutoCreate.CreateOrUpdate is not additive)."
                    : string.Empty),
            Evidence =
            [
                new HealthEvidence("Index", index.Row.Name),
                new HealthEvidence("Covered by", cover.Row.Name),
                new HealthEvidence("Table", table.Describe()),
                .. TableText.PartitionEvidence(index),
                new HealthEvidence("How", how),
                new HealthEvidence("Size", TableText.Bytes(index.Row.Bytes)),
                new HealthEvidence("Scans of it", index.Row.Scans is { } scans ? TableText.Count(scans) : "n/a"),
            ],
            Caveat =
                "Compared as Postgres prints each index, column by column. A planner can still prefer the smaller index for a "
                + "query that reads only its columns, so drop it on purpose; a scan count above zero says some query chose it.",
            Remedy = remedies?.RemoveRedundantIndex(table, index.Row, index.Origin, cover.Row),
        };
    }
}
