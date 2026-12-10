using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Schema;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Services.Health.Checks;

/// <summary>What T15 reads: the judged tables, their foreign keys, and the indexes on them.</summary>
/// <param name="Tables">The judged tables that exist, with the catalog's row for each - for their size.</param>
/// <param name="Judged">Every table of the judged set, to resolve a referenced table that is one of them.</param>
/// <param name="Keys">The foreign keys of the judged tables, never a partition's clone.</param>
/// <param name="Indexes">The indexes on the judged tables but the locked ones.</param>
internal sealed record UnindexedForeignKeyFacts(
    IReadOnlyList<TableFacts> Tables,
    IReadOnlyList<StudioTable> Judged,
    IReadOnlyList<HealthForeignKeyRow> Keys,
    IReadOnlyList<IndexFacts> Indexes)
{
    /// <summary>The tables locked for a schema change, whose keys are not judged this sweep (<see cref="HealthIndexRead.LockedTables" />).</summary>
    public IReadOnlySet<string> LockedTables { get; init; } = HealthIndexRead.Empty.LockedTables;

    /// <summary>
    /// The statistics window's signals and the counters' oldest recorded moment (<see cref="UsageGuard" />), which say over what
    /// period the referenced tables' delete counts were counted; <see langword="null" /> for none read (#180).
    /// </summary>
    public UsageWindowReading? Usage { get; init; }

    /// <summary>
    /// The indexes built on a judged partitioned table's partitions that none of the table's own indexes holds
    /// (<see cref="HealthIndexRead.PartitionIndexes" />, #178).
    /// </summary>
    public IReadOnlyList<IndexFacts> PartitionIndexes { get; init; } = [];
}

/// <summary>
/// T15: a foreign key on a table of 8 MiB or more that no index covers, so every delete from the table it references - and
/// every update of that table's key - reads the whole referencing table (issue #8 G4).
/// </summary>
/// <remarks>
/// <para>
/// <b>B0 §9's rule</b>, shared with the database browser's Keys badge as one pure function
/// (<see cref="ForeignKeyCoverage.Judge" />): a valid b-tree (or one-column hash) whose leading columns are exactly the key's,
/// in any order, and which is not partial - unless its predicate only tests the key's own columns for <c>IS NOT NULL</c>,
/// which the lookup's strict <c>=</c> implies (#177), and which is built in each column's own collation, since the lookup
/// compares in it and the planner uses no other (#179); on a partitioned table, the columns the partition key prunes on are left
/// to pruning. A key whose lookup casts a column to the referenced column's type (an <c>integer</c> column pointing at
/// <c>numeric</c>) is never covered by an index on the column, and is reported with no remedy: an index on the cast expression,
/// or the referenced column's type, serves it (#179).
/// A partitioned table's foreign key is judged on the table, against its partitioned indexes - never on a partition's clone - and,
/// partition by partition, against any index built on a partition that none of them holds (<see cref="ForeignKeyCoverage.JudgeAcrossPartitions" />,
/// #178): an index built <c>CONCURRENTLY</c> on each partition and never attached serves the lookup on that partition alone.
/// A column the table's source names trailing (<see cref="StudioTable.TrailingKeyColumns" />: a conjoined Marten table's
/// <c>tenant_id</c>) need not lead. A key an index leads with only some of the columns of is <b>Info</b>
/// (<see cref="PartlyCoveredVariant" />): the lookup is narrowed, not a read of the whole table (W5-B1 review F1).
/// </para>
/// <para>
/// <b>A key into a hidden table is not described</b> (D27, W5-B1 review F2): one into a document table the set does not hold -
/// a hidden type's, an orphan's, another store's - is dropped as the database browser drops it, with no name, no delete count
/// and no count of its own.
/// </para>
/// <para>
/// <b>Catalog only, and never a locked table read as unindexed.</b> The keys come from <c>pg_constraint</c> as attribute
/// numbers (<see cref="IndexLintQueries.ForeignKeysSql" />), the indexes from the sweep's one index read
/// (<see cref="HealthTables.IndexReadAsync(HealthCheckContext)" />). A table locked for a schema change is left out for the
/// sweep and counted (<see cref="HealthTables.LockedNote" />), as every index check does.
/// </para>
/// <para>
/// <b>Index design, so a library's table is exempt</b> (issue #8 G1): Quartz.NET's foreign keys are Quartz.NET's to index.
/// A Marten table the store declares is judged - its keys are the host's configuration - and where Marten creates the table
/// itself, the studio says what Marten does about it rather than offer an index its next apply would drop.
/// </para>
/// </remarks>
[HealthCheck("T15", HealthArea.Tables, HealthCostTier.Catalog, "Foreign key without a covering index",
    Variants = [UncoveredVariant, PartlyCoveredVariant], Gate = HealthGate.Database)]
internal sealed class UnindexedForeignKeyCheck : HealthCheck<UnindexedForeignKeyFacts>
{
    /// <summary>The variant of a key no index leads with at all: Warning.</summary>
    public const string UncoveredVariant = "uncovered";

    /// <summary>The variant of a key an index leads with only some of the columns of: Info (W5-B1 review F1).</summary>
    public const string PartlyCoveredVariant = "partly-covered";

    /// <summary>The smallest referencing table worth a finding: its heap, from <c>relpages</c> (issue #8 G4).</summary>
    public const long MinTableBytes = 8L * 1024 * 1024;

    /// <summary>What names a referenced table the finding may not name: a document table no store shows the studio.</summary>
    internal const string UnshownDocumentTable = "a document table not shown here";

    /// <inheritdoc />
    public override async Task<UnindexedForeignKeyFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        IStudioTableSet set = await HealthTables.SetAsync(context).ConfigureAwait(false);
        IReadOnlyList<TableFacts> tables = await HealthTables.TablesAsync(context).ConfigureAwait(false);
        HealthIndexRead read = await HealthTables.IndexReadAsync(context).ConfigureAwait(false);
        IReadOnlyList<HealthForeignKeyRow> keys = await HealthTables.ForeignKeysAsync(context).ConfigureAwait(false);

        // The window only dates the delete counts: a read the account may not make, or that the server cut short, leaves the
        // evidence without a period rather than the check without its findings (REVIEW-FK-7 N1).
        UsageWindowReading? usage;

        try
        {
            usage = await UsageGuard.ReadAsync(context).ConfigureAwait(false);
        }
        catch (Exception exception) when (UnusedIndexCheck.IsCautiousFailure(exception))
        {
            usage = null;
        }

        return new UnindexedForeignKeyFacts(tables, set.Tables, keys, read.Indexes)
        {
            LockedTables = read.LockedTables,
            Usage = usage,
            PartitionIndexes = read.PartitionIndexes,
        };
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(UnindexedForeignKeyFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        // Ordinal, as the set keys its tables: "Orders" and orders are two tables.
        Dictionary<string, TableFacts> tables = new(StringComparer.Ordinal);
        foreach (TableFacts table in facts.Tables)
        {
            tables.TryAdd(table.Key, table);
        }

        Dictionary<string, StudioTable> judged = new(StringComparer.Ordinal);
        foreach (StudioTable table in facts.Judged)
        {
            judged.TryAdd(table.Key, table);
        }

        ILookup<string, IndexFacts> indexes = facts.Indexes.ToLookup(static x => x.Table.Key, StringComparer.Ordinal);
        ILookup<string, IndexFacts> partitionIndexes = facts.PartitionIndexes.ToLookup(static x => x.Table.Key, StringComparer.Ordinal);
        HashSet<string> ownSchemas = new(facts.Judged.Where(static x => x.GatedSchemas.Count == 0).Select(static x => x.Schema), StringComparer.Ordinal);

        // The period the delete counters provably cover, judged once (#180); it narrows what the evidence says, never the verdict.
        UsageWindow? usage = UsageGuard.For(facts.Usage, evaluation);

        List<HealthFinding> findings = [];

        foreach (HealthForeignKeyRow key in facts.Keys)
        {
            if (facts.LockedTables.Contains(key.TableKey)
                || !tables.TryGetValue(key.TableKey, out TableFacts? table)
                || table.Table.ExemptFromIndexDesign
                || table.Row.HeapBytes < MinTableBytes)
            {
                continue;
            }

            IReadOnlyList<IndexFacts> onTable = [.. indexes[key.TableKey]];
            IReadOnlyList<IndexFacts> onPartitions = table.Row.IsPartitioned ? [.. partitionIndexes[key.TableKey]] : [];
            CoveringIndexCandidate[] candidates = [.. onTable.Select(static x => ForeignKeyCoverage.Candidate(x.Row))];

            // A partitioned table with an index of a partition's own is judged partition by partition: the weakest one decides (#178).
            PartitionedCover? across = onPartitions.Count == 0
                ? null
                : ForeignKeyCoverage.JudgeAcrossPartitions(
                    key.Attributes,
                    key.PartitionKey,
                    [.. candidates, .. onPartitions.Select(static x => ForeignKeyCoverage.Candidate(x.Row))],
                    table.Row.PartitionLeaves,
                    Trailing(key, table.Table),
                    key.CastAttributes);

            ForeignKeyCover cover = across?.Cover
                ?? ForeignKeyCoverage.Judge(key.Attributes, key.PartitionKey, candidates, Trailing(key, table.Table), key.CastAttributes);

            if (cover == ForeignKeyCover.Covered)
            {
                continue;
            }

            (string Name, IReadOnlyList<string> GatedSchemas, IReadOnlyList<Type> DocumentTypes) referenced = Referenced(key, table.Table, judged, ownSchemas);

            // D27, as the database browser drops a key into a hidden type's table (DatabaseObjectAssembler.ForeignKeyOut): a
            // key into a document table no store shows the studio is not described at all - not its name, not the table's
            // existence, not its delete count - and is not counted either, since the count would say it exists.
            if (string.Equals(referenced.Name, UnshownDocumentTable, StringComparison.Ordinal))
            {
                continue;
            }

            // The index that narrows the lookup: one of the table's own, or - on the weakest partition - one built on it.
            IReadOnlyList<IndexFacts> narrowing = across?.WeakestPartition is { } weakest
                ? [.. onTable, .. onPartitions.Where(x => string.Equals(x.Row.PartitionSchema + "." + x.Row.Partition, weakest, StringComparison.Ordinal))]
                : onTable;

            findings.Add(Finding(key, table, referenced, cover == ForeignKeyCover.Partly ? NarrowingIndex(key, narrowing) : null, usage, evaluation, across));
        }

        string? note = HealthTables.LockedNote(facts.LockedTables);
        return findings.Count == 0 ? HealthVerdict.Quiet(note) : new HealthVerdict(findings, note);
    }

    /// <summary>
    /// How the finding may name the referenced table, the schemas that naming gates it on, and the document types it adds:
    /// a judged table as the set describes it; an unjudged one in a schema of the set's own by name; one named like a
    /// document table that the set does not hold not at all - it may be a hidden type's - and any other by name, gated on
    /// its schema (D29).
    /// </summary>
    internal static (string Name, IReadOnlyList<string> GatedSchemas, IReadOnlyList<Type> DocumentTypes) Referenced(
        HealthForeignKeyRow key,
        StudioTable referencing,
        IReadOnlyDictionary<string, StudioTable> judged,
        IReadOnlySet<string> ownSchemas)
    {
        string referencedKey = key.ReferencedSchema + "." + key.ReferencedTable;

        if (judged.TryGetValue(referencedKey, out StudioTable? known))
        {
            return (known.Key, known.GatedSchemas, known.DocumentTypes);
        }

        if (key.ReferencedTable.StartsWith(HealthTableQueries.DocumentTablePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return (UnshownDocumentTable, [], []);
        }

        return ownSchemas.Contains(key.ReferencedSchema) || string.Equals(key.ReferencedSchema, referencing.Schema, StringComparison.Ordinal)
            ? (referencedKey, referencing.GatedSchemas, [])
            : (referencedKey, [key.ReferencedSchema], []);
    }

    /// <summary>
    /// The key's attribute numbers its table's source says an index need not lead with (<see cref="StudioTable.TrailingKeyColumns" />),
    /// matched by name to the key's columns.
    /// </summary>
    internal static short[] Trailing(HealthForeignKeyRow key, StudioTable table)
    {
        if (table.TrailingKeyColumns.Count == 0)
        {
            return [];
        }

        List<short> trailing = [];

        for (int i = 0; i < key.Columns.Count && i < key.Attributes.Count; i++)
        {
            if (table.TrailingKeyColumns.Contains(key.Columns[i], StringComparer.Ordinal))
            {
                trailing.Add(key.Attributes[i]);
            }
        }

        return [.. trailing];
    }

    /// <summary>The index that leads with one of the key's columns, for a key it partly covers: the one the rule counted.</summary>
    private static IndexFacts? NarrowingIndex(HealthForeignKeyRow key, IReadOnlyList<IndexFacts> indexes)
    {
        HashSet<short> whole = [.. key.Attributes];

        // The candidate's keys are the ones the rule counted: a column in another collation than the table's is not one.
        return indexes
            .Select(static x => (Index: x, Candidate: ForeignKeyCoverage.Candidate(x.Row)))
            .FirstOrDefault(x => ForeignKeyCoverage.Usable(x.Candidate, whole)
                && x.Candidate.KeyAttributes.Count > 0
                && whole.Contains(x.Candidate.KeyAttributes[0])
                && !key.CastAttributes.Contains(x.Candidate.KeyAttributes[0])).Index;
    }

    /// <summary>
    /// The key's columns its lookup casts, each as <c>column as type</c>, joined as a sentence lists them ("a", "a and b",
    /// "a, b and c"); empty when it casts none.
    /// </summary>
    private static string Casts(HealthForeignKeyRow key) => Sentence(CastParts(key, static (column, type) => column + " as " + type));

    /// <summary>One string per cast column of <paramref name="key" />, in key order.</summary>
    private static List<string> CastParts(HealthForeignKeyRow key, Func<string, string, string> part)
    {
        List<string> parts = [];

        for (int i = 0; i < key.CastAttributes.Count; i++)
        {
            int at = -1;

            for (int j = 0; j < key.Attributes.Count; j++)
            {
                if (key.Attributes[j] == key.CastAttributes[i])
                {
                    at = j;
                    break;
                }
            }

            if (at >= 0 && at < key.Columns.Count)
            {
                parts.Add(part(key.Columns[at], i < key.CastTypes.Count ? key.CastTypes[i] : string.Empty));
            }
        }

        return parts;
    }

    /// <summary>What serves a cast key: an index on the expression the lookup compares, or the referenced column's type for the column.</summary>
    private static string CastRemedyWords(HealthForeignKeyRow key)
    {
        List<string> expressions = CastParts(key, static (column, type) => "(" + column + "::" + type + ")");
        List<string> columns = CastParts(key, static (column, _) => column);

        return " An index on what the lookup compares serves it - " + string.Join(", ", expressions) + " for each cast column - and so does giving "
            + Sentence(columns) + " the referenced column's type, after which an index on the column serves it.";
    }

    private static string Sentence(List<string> parts) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
    };

    /// <summary>
    /// What the "Deletes from the referenced table" evidence says (#180): how many, and over what period the counters provably
    /// count - or that they look reset - and, for none, that the lookup has not run and when it will. The severity is never
    /// lowered by it: the cost lands at the first purge, retention job or cascade, which no counter sees coming.
    /// </summary>
    private static string DeletesText(long? deletes, string referenced, UsageWindow? usage)
    {
        if (deletes is not { } count)
        {
            return "not counted: the statistics collector has nothing for it";
        }

        if (usage is null)
        {
            return TableText.Count(count) + " since the counters began - each one ran this lookup";
        }

        if (usage.Window.LooksReset)
        {
            return TableText.Count(count) + " since the counters were reset (" + (usage.Window.Signal ?? usage.Window.ReasonText)
                + ") - too recently to say how often " + referenced + " deletes";
        }

        string period = usage.SinceText + ", " + UsageWindow.Age(usage.Length);

        return count > 0
            ? TableText.Count(count) + " " + period + " - each one ran this lookup"
            : "none " + period + ": the lookup has not run in that time. It runs once for every row deleted, the first time something deletes from "
                + referenced + " or changes its key - a purge, a retention job, a cascade.";
    }

    private static HealthFinding Finding(
        HealthForeignKeyRow key,
        TableFacts table,
        (string Name, IReadOnlyList<string> GatedSchemas, IReadOnlyList<Type> DocumentTypes) referenced,
        IndexFacts? narrowing,
        UsageWindow? usage,
        HealthEvaluation evaluation,
        PartitionedCover? across)
    {
        StudioTable referencing = table.Table;
        string columns = string.Join(", ", key.Columns);
        string target = referenced.Name + " (" + string.Join(", ", key.ReferencedColumns) + ")";
        bool partly = narrowing is not null;

        // A key whose lookup casts a column is served by no index on the column, so no source's remedy (a Marten line declares
        // exactly such an index) is offered, nor its note.
        bool casts = key.CastAttributes.Count > 0;
        HealthRemedy? remedy = casts ? null : evaluation.TableRemedies?.IndexTheForeignKey(referencing, key.Columns, table.Row.IsPartitioned);
        string? note = remedy is null && !casts ? evaluation.TableRemedies?.ForeignKeyIndexNote(referencing, key.Columns) : null;
        string castList = Casts(key);

        string partitionsText = across is { } counted
            ? TableText.Count(counted.AtCover) + " of its " + TableText.Count(counted.Partitions) + " partitions"
            : string.Empty;
        string partitionsTail = ". An index built on one partition serves the lookup on that partition only.";

        string lookup = across is not null && !casts
            ? partly
                ? "and on " + partitionsText + " the best index leads with only some of (" + columns + "), so on each of those the "
                  + "lookup reads the rows that match those and filters them on the rest, once per row deleted" + partitionsTail
                : "and on " + partitionsText + " no index leads with any of (" + columns + "), so on each of those the lookup reads "
                  + "the whole partition, once per row deleted" + partitionsTail
            : partly
            ? "and the index " + narrowing!.Row.Name + " leads with only some of (" + columns + "), so that lookup reads every "
              + "row of " + referencing.Key + " that matches those and filters it on the rest - narrower than the whole table, "
              + "wider than an index on all of the key's columns, once per row deleted."
              + (casts ? " It compares " + castList + ", as the referenced column's type, which no index on the column serves." : string.Empty)
            : casts
                ? "and the lookup compares " + castList + " - "
                  + (key.CastAttributes.Count == 1 ? "the type of the column it references" : "the types of the columns they reference")
                  + " - so no index on " + (key.CastAttributes.Count == 1 ? CastParts(key, static (column, _) => column)[0] : "those columns")
                  + " serves it: that lookup reads the whole table, "
                  + TableText.Bytes(table.Row.HeapBytes) + " of it, once per row deleted. A join from the referenced table on the key "
                  + "reads it whole too."
                : "and with no index leading with any of (" + columns + ") that lookup reads the whole table, "
                  + TableText.Bytes(table.Row.HeapBytes) + " of it, once per row deleted. A join from the referenced table on the key "
                  + "reads it whole too.";

        List<HealthEvidence> evidence =
        [
            new HealthEvidence("Foreign key", key.Name + (key.Validated ? string.Empty : " (NOT VALID: still checked on every delete)")),
            new HealthEvidence("Columns", columns),
        ];

        if (casts)
        {
            evidence.Add(new HealthEvidence("Compared as", castList + " (the lookup casts it to the referenced column's type)"));
        }

        evidence.Add(new HealthEvidence("References", target));
        evidence.Add(new HealthEvidence("Table", referencing.Describe()));
        evidence.Add(new HealthEvidence("Table size", TableText.Bytes(table.Row.HeapBytes) + " (heap, from relpages)"));

        if (across is not null && !casts)
        {
            evidence.Add(new HealthEvidence(
                "Partitions",
                TableText.Count(across.AtCover) + " of " + TableText.Count(across.Partitions) + " "
                + (across.Cover == ForeignKeyCover.None ? "with no index leading with the key's columns" : "with an index leading with only some of them")
                + "; " + TableText.Count(across.WithOwnIndexes) + " with indexes of their own, not attached to an index of the table"));
        }

        if (partly)
        {
            evidence.Add(new HealthEvidence("Narrowed by", narrowing!.Row.Name + " (" + string.Join(", ", narrowing.Row.Columns) + ")"));
        }

        evidence.Add(new HealthEvidence("Deletes from the referenced table", DeletesText(key.ReferencedDeletes, referenced.Name, usage)));

        return new HealthFinding
        {
            Code = "T15",
            Severity = partly ? HealthSeverity.Info : HealthSeverity.Warning,
            Variant = partly ? PartlyCoveredVariant : UncoveredVariant,
            Subject = key.Key,
            DocumentTypes = [.. referencing.DocumentTypes.Concat(referenced.DocumentTypes).Distinct()],
            GatedSchemas = [.. referencing.GatedSchemas.Concat(referenced.GatedSchemas).Distinct(StringComparer.Ordinal)],
            Title = "Foreign key " + key.Name + " on " + referencing.Key + " (" + columns + ") "
                + (partly ? "is only partly covered by an index" : "has no index that covers it"),
            WhyItMatters =
                "Postgres indexes a primary key and a unique constraint by itself, never a foreign key. So every delete from "
                + referenced.Name + ", and every update of its key, looks up the rows of " + referencing.Key + " that point at "
                + "the row - " + lookup
                + (note is { Length: > 0 } words ? " " + words : string.Empty)
                + (casts ? CastRemedyWords(key) : string.Empty)
                + (across is not null && !casts && remedy is not null && table.Row.IsPartitioned
                    ? " CREATE INDEX on the partitioned table attaches each partition's own matching index instead of building a second one."
                    : string.Empty),
            Evidence = evidence,
            Caveat =
                "Covered means an index - valid, a b-tree or a one-column hash, and not partial unless its predicate only tests the "
                + "key's own columns for IS NOT NULL, which the lookup's equality implies - whose leading columns are exactly the "
                + "key's, in any order, built in each column's own collation (an index in another collation is not used), on columns "
                + "the lookup compares as they are (one it casts, such as an integer column pointing at numeric, can use no index on "
                + "the column); on a partitioned table the columns its partition key prunes on are left to pruning"
                + evaluation.Text.ConfiguredKeyColumnClause + ". "
                + "An index that leads with some of them narrows the lookup, and is Info. The size is relpages', as of the last "
                + "VACUUM or ANALYZE. Deletes are counted over the period the evidence names: a reset of one table's counters alone "
                + "(pg_stat_reset_single_table_counters) does not show in it, and key updates are not counted apart from other updates.",
            Remedy = remedy,
        };
    }
}
