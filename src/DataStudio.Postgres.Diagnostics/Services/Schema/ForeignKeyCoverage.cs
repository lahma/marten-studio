using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Schema;

/// <summary>One index on a foreign key's own table, as <see cref="ForeignKeyCoverage" /> reads it.</summary>
/// <param name="KeyAttributes">
/// Its key columns as the table's attribute numbers, in index order (<c>indkey</c>, never an <c>INCLUDE</c> column) -
/// zero for an expression.
/// </param>
/// <param name="IsValid"><c>indisvalid</c>: a failed concurrent build is maintained and never used.</param>
/// <param name="IsPartial">Whether it has a predicate: a partial index holds only the rows its <c>WHERE</c> admits.</param>
/// <param name="AccessMethod"><c>btree</c>, <c>hash</c>, <c>gin</c>...</param>
/// <param name="NotNullColumns">
/// For a partial index, the columns its predicate tests and nothing else does - each only for <c>IS NOT NULL</c>, alone or
/// joined with <c>AND</c> (<see cref="ForeignKeyCoverage.NotNullColumns" />); <see langword="null" /> without a predicate, or
/// when the predicate says anything else or was not read.
/// </param>
/// <param name="Partition">
/// For an index built on one partition of a partitioned table that none of the table's own valid indexes holds (#178), which partition:
/// <c>schema.name</c> in the sweep, the partition's oid as text in the browser's read - only ever compared, and grouped by;
/// <see langword="null" /> for an index on the table itself. Its <paramref name="KeyAttributes" /> and
/// <paramref name="NotNullColumns" /> are the table's attribute numbers, matched to the partition's columns by name
/// (<see cref="ForeignKeyCoverage.MapAttributes" />).
/// </param>
internal sealed record CoveringIndexCandidate(
    IReadOnlyList<short> KeyAttributes,
    bool IsValid,
    bool IsPartial,
    string AccessMethod,
    IReadOnlyList<short>? NotNullColumns = null,
    string? Partition = null);

/// <summary>What <see cref="ForeignKeyCoverage.JudgeAcrossPartitions" /> found: the weakest partition's cover, and how many are at it.</summary>
/// <param name="Cover">The weakest cover of any partition.</param>
/// <param name="Partitions">How many leaf partitions the table has.</param>
/// <param name="AtCover">How many partitions are at <paramref name="Cover" />.</param>
/// <param name="WithOwnIndexes">How many partitions have an index of their own that no index of the table holds.</param>
/// <param name="WeakestPartition">
/// The first partition (ordinal) with an index of its own that is at <paramref name="Cover" />, or <see langword="null" /> when
/// only partitions with none of their own are.
/// </param>
internal sealed record PartitionedCover(ForeignKeyCover Cover, int Partitions, int AtCover, int WithOwnIndexes, string? WeakestPartition);

/// <summary>
/// Whether an index lets Postgres find the rows that point at a referenced row without reading the whole referencing table -
/// T15's rule and the database browser's Keys badge, one pure function for both (W5-B1).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it matters.</b> Every delete from the referenced table, and every update of its key, makes Postgres look up the
/// referencing rows (<c>RI_FKey_noaction_del</c> and its kin run <c>SELECT 1 FROM t WHERE fk_cols = $1 ...</c>), and so does
/// a join from the referenced table on the key. Postgres creates an index for a primary key or a unique constraint, never
/// for a foreign key.
/// </para>
/// <para>
/// <b>The rule (B0 §9, as the issue's host B words it).</b> A valid b-tree whose leading key columns are exactly the key's
/// columns, in any order: an index on <c>(b, a)</c> covers a key on <c>(a, b)</c>; one on <c>(a)</c> alone does not, because
/// every row matching <c>a</c> is still read and filtered; an expression in the leading columns is not one of the key's
/// columns, so it never matches. A one-column hash index answers the same equality, and counts. A partial index does not
/// count unless its predicate only tests the key's own columns for <c>IS NOT NULL</c> (#177): the lookup's
/// <c>$1 OPERATOR(pg_catalog.=) parent_id</c> is strict, so the planner proves <c>parent_id IS NOT NULL</c> from it whatever
/// <c>$1</c> holds - a generic plan included - and uses an index <c>WHERE parent_id IS NOT NULL</c>; any other predicate is not
/// counted, because it may leave out rows the lookup must find (as <c>WHERE NOT deleted</c> does). The predicate is read as the stored node tree (<c>indpred::text</c>), never deparsed
/// (<see cref="ForeignKeyCoverage.NotNullColumns" />).
/// </para>
/// <para>
/// <b>A partitioned referencing table prunes before it reads.</b> The check's query names every key column, so where every
/// column of the table's partition key is one of the foreign key's, the planner prunes to one partition on them and needs
/// an index only for the rest: Marten's DCB tag table under archived-stream partitioning references
/// <c>(seq_id, is_archived)</c>, is partitioned on <c>is_archived</c>, and 9.51's index on <c>(seq_id)</c> covers it. A key
/// made only of the partition key's columns still reads its whole partition, and is judged by the full rule.
/// </para>
/// </remarks>
/// <summary>How far an index on a foreign key's own table serves the referential lookup (<see cref="ForeignKeyCoverage.Judge" />).</summary>
internal enum ForeignKeyCover
{
    /// <summary>No usable index leads with any of the key's columns: the lookup reads the whole table.</summary>
    None,

    /// <summary>
    /// A usable index leads with some of the key's columns, not all: the lookup reads the rows matching those and filters
    /// the rest - narrower than the whole table, wider than a covering index.
    /// </summary>
    Partly,

    /// <summary>An index leads with every column the lookup needs (<see cref="ForeignKeyCoverage.Judge" />).</summary>
    Covered,
}

internal static class ForeignKeyCoverage
{
    /// <summary>The one way a health index row becomes a candidate: its key columns (<see cref="LookupKeys" />), validity, predicate and method.</summary>
    /// <param name="row">The row of the sweep's index read (<see cref="HealthTableQueries.IndexesSql" />).</param>
    internal static CoveringIndexCandidate Candidate(HealthIndexRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new CoveringIndexCandidate(
            LookupKeys(row.KeyAttributes, row.Collations, row.KeyColumnCollations),
            row.IsValid,
            row.IsPartial,
            row.AccessMethod,
            row.NotNullColumns,
            row.Partition is null ? null : row.PartitionSchema + "." + row.Partition);
    }

    /// <summary>
    /// A partition's attribute numbers as the table's, by column name: attribute <c>n</c> becomes <c>map[n - 1]</c>, where the
    /// mapping is indexed by the partition's attribute number and holds <c>0</c> for a column the table has no live namesake of
    /// (a dropped one). A zero (an expression), and a number out of range, stay <c>0</c> (#178).
    /// </summary>
    /// <param name="own">The partition's attribute numbers.</param>
    /// <param name="map">The table's attribute number of each of the partition's, in the partition's attribute order.</param>
    internal static short[] MapAttributes(IReadOnlyList<short> own, IReadOnlyList<short> map)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(map);

        short[] mapped = new short[own.Count];

        for (int i = 0; i < mapped.Length; i++)
        {
            mapped[i] = own[i] >= 1 && own[i] <= map.Count ? map[own[i] - 1] : (short) 0;
        }

        return mapped;
    }

    /// <summary>
    /// The key columns of an index as the referential lookup can use them: each column whose index collation is not the table
    /// column's own is set to <c>0</c>, an expression, which no key column matches.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lookup <c>$1 OPERATOR(pg_catalog.=) "code"</c> compares in the referencing column's own collation
    /// (<c>attcollation</c>), and the planner uses an index column only when its <c>indcollation</c> is that same one: an index
    /// <c>(code COLLATE "C")</c> on a column of the database's collation is not used, nor is the database's own collation
    /// named explicitly, while <c>COLLATE "default"</c>, an operator class such as <c>text_pattern_ops</c> and a plain index on a
    /// column declared <c>COLLATE "C"</c> are.
    /// </para>
    /// <para>
    /// When either list is shorter than <paramref name="keyAttributes" /> (it was not read), the missing positions stay as
    /// they are: the judgement without a collation test.
    /// </para>
    /// </remarks>
    /// <param name="keyAttributes">The index's key columns as attribute numbers, in index order (<c>indkey</c>).</param>
    /// <param name="indexCollations">The index's own collation per key column (<c>indcollation</c>).</param>
    /// <param name="columnCollations">The table column's collation per key column (<c>attcollation</c>), <c>0</c> for an expression.</param>
    internal static short[] LookupKeys(
        IReadOnlyList<short> keyAttributes,
        IReadOnlyList<uint> indexCollations,
        IReadOnlyList<uint> columnCollations)
    {
        ArgumentNullException.ThrowIfNull(keyAttributes);
        ArgumentNullException.ThrowIfNull(indexCollations);
        ArgumentNullException.ThrowIfNull(columnCollations);

        short[] keys = [.. keyAttributes];

        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i] > 0 && i < indexCollations.Count && i < columnCollations.Count && indexCollations[i] != columnCollations[i])
            {
                keys[i] = 0;
            }
        }

        return keys;
    }

    /// <summary>
    /// What a partial index's predicate tests, read from <c>pg_index.indpred::text</c> - the stored node tree, never a deparse,
    /// so it takes no lock: the attribute numbers it tests for <c>IS NOT NULL</c> (<c>x IS NOT NULL</c> or
    /// <c>NOT (x IS NULL)</c>), distinct, in order of appearance, when the predicate is nothing else than such tests, alone
    /// or joined with <c>AND</c>; <see langword="null" /> for no predicate, for any other predicate and for anything it cannot
    /// read.
    /// </summary>
    /// <remarks>
    /// Fields are read by name and the ones not needed are ignored, because <c>VAR</c> gained <c>:varnullingrels</c> in 16
    /// and <c>:varreturningtype</c> in 18. A node other than <c>NULLTEST</c>, <c>BOOLEXPR</c> or <c>VAR</c> ends the read at
    /// its name. A <c>VAR</c> counts only for the table itself (<c>:varno 1</c>, <c>:varlevelsup 0</c>) and a real column
    /// (<c>:varattno</c> above zero). It never throws: input that is malformed, truncated, nested too deep or longer than
    /// 16 KiB is <see langword="null" />, which means not usable - at worst a key stays reported.
    /// </remarks>
    /// <param name="predicateTree"><c>indpred::text</c>, or <see langword="null" /> for an index without a predicate.</param>
    internal static IReadOnlyList<short>? NotNullColumns(string? predicateTree) => PredicateTreeReader.NotNullColumns(predicateTree);

    /// <summary>
    /// The indexes the foreign-key read aggregates as <c>jsonb</c>: <c>k</c> keys, <c>v</c> valid, <c>p</c> partial,
    /// <c>q</c> the predicate's stored node tree (<c>indpred::text</c>, null without one), <c>m</c> method, <c>c</c> the
    /// index's key collations (<c>indcollation</c>) and <c>t</c> the table column's collation for each key column
    /// (<c>attcollation</c>, <c>0</c> for an expression); a key's columns are then judged by <see cref="LookupKeys" />. An index
    /// built on a partition has <c>l</c>, the partition's oid, and <c>a</c>, the mapping of the partition's attribute numbers to the
    /// table's (<see cref="MapAttributes" />), which <c>k</c> and the predicate's columns pass through; a predicate that tests a column
    /// the table has no namesake of is not readable.
    /// </summary>
    /// <param name="json">The aggregate.</param>
    internal static IReadOnlyList<CoveringIndexCandidate> ParseIndexes(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
        List<CoveringIndexCandidate> indexes = [];

        foreach (System.Text.Json.JsonElement index in document.RootElement.EnumerateArray())
        {
            List<short> keys = [];

            if (index.TryGetProperty("k", out System.Text.Json.JsonElement k) && k.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (System.Text.Json.JsonElement key in k.EnumerateArray())
                {
                    keys.Add(key.GetInt16());
                }
            }

            IReadOnlyList<short>? notNull = index.TryGetProperty("q", out System.Text.Json.JsonElement predicate) && predicate.ValueKind == System.Text.Json.JsonValueKind.String
                ? NotNullColumns(predicate.GetString())
                : null;

            string? partition = null;

            if (index.TryGetProperty("l", out System.Text.Json.JsonElement leaf) && leaf.ValueKind != System.Text.Json.JsonValueKind.Null)
            {
                partition = leaf.ValueKind == System.Text.Json.JsonValueKind.String ? leaf.GetString() : leaf.GetRawText();

                short[] map = [.. Unsigned(index, "a").Select(static x => (short) x)];
                keys = [.. MapAttributes(keys, map)];

                if (notNull is not null)
                {
                    short[] mapped = MapAttributes(notNull, map);
                    notNull = mapped.Contains((short) 0) ? null : mapped;
                }
            }

            indexes.Add(new CoveringIndexCandidate(
                LookupKeys(keys, Unsigned(index, "c"), Unsigned(index, "t")),
                index.TryGetProperty("v", out System.Text.Json.JsonElement valid) && valid.ValueKind == System.Text.Json.JsonValueKind.True,
                !index.TryGetProperty("p", out System.Text.Json.JsonElement partial) || partial.ValueKind != System.Text.Json.JsonValueKind.False,
                index.TryGetProperty("m", out System.Text.Json.JsonElement method) ? method.GetString() ?? string.Empty : string.Empty,
                notNull,
                partition));
        }

        return indexes;
    }

    /// <summary>An array of unsigned numbers (as JSON numbers or the strings <c>jsonb</c> prints an <c>oid</c> as) under <paramref name="name" />; empty when the key is missing or is not an array of them.</summary>
    private static List<uint> Unsigned(System.Text.Json.JsonElement index, string name)
    {
        List<uint> values = [];

        if (!index.TryGetProperty(name, out System.Text.Json.JsonElement array) || array.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            return values;
        }

        foreach (System.Text.Json.JsonElement item in array.EnumerateArray())
        {
            // jsonb prints an oid as a string ("950"), and an int as a number: both are read.
            uint value = 0;

            bool read = item.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Number => item.TryGetUInt32(out value),
                System.Text.Json.JsonValueKind.String => uint.TryParse(item.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value),
                _ => false,
            };

            if (!read)
            {
                return [];
            }

            values.Add(value);
        }

        return values;
    }

    /// <summary>
    /// How far <paramref name="indexes" /> serve a foreign key on <paramref name="keyAttributes" />: covered, partly, or not
    /// at all.
    /// </summary>
    /// <param name="keyAttributes">The foreign key's columns (<c>conkey</c>).</param>
    /// <param name="partitionKey">The table's partition key columns, as <see cref="IsCovered" /> takes them.</param>
    /// <param name="indexes">The indexes on the table itself.</param>
    /// <param name="trailing">
    /// Key columns the table's source says an index need not lead with (W5-B1 review F1): the <c>tenant_id</c> a conjoined
    /// Marten table's <c>ForeignKey&lt;TRef&gt;</c> adds to the key (<c>DocumentForeignKey</c>, V9.39.0) while indexing only
    /// the member's column (<c>MartenRegistry.ForeignKey</c>: <c>AddIndex(ColumnNames[0])</c>, <c>TenancyScope.Global</c> by
    /// default). An index on the rest covers the key: one tenant's share of a member value's rows is what it filters.
    /// </param>
    /// <param name="cast">
    /// The key's columns the lookup compares through a cast to the referenced column's type, which no plain index on the column
    /// serves (<c>IndexLintQueries.ForeignKeysSql</c>); <see langword="null" /> or empty when it casts none. A key with any is
    /// never <see cref="ForeignKeyCover.Covered" />, whatever the indexes: the lookup filters a cast column row by row. It is
    /// <see cref="ForeignKeyCover.Partly" /> when a usable index leads with one of the key's columns that is not cast, else
    /// <see cref="ForeignKeyCover.None" />; pruning and the trailing columns are not consulted.
    /// </param>
    public static ForeignKeyCover Judge(
        IReadOnlyList<short> keyAttributes,
        IReadOnlyList<short> partitionKey,
        IEnumerable<CoveringIndexCandidate> indexes,
        IReadOnlyCollection<short>? trailing = null,
        IReadOnlyCollection<short>? cast = null)
    {
        ArgumentNullException.ThrowIfNull(keyAttributes);
        ArgumentNullException.ThrowIfNull(partitionKey);
        ArgumentNullException.ThrowIfNull(indexes);

        IReadOnlyList<CoveringIndexCandidate> candidates = [.. indexes];
        HashSet<short> key = [.. keyAttributes];

        if (cast is { Count: > 0 })
        {
            return candidates.Any(x => Usable(x, key) && x.KeyAttributes.Count > 0 && key.Contains(x.KeyAttributes[0]) && !cast.Contains(x.KeyAttributes[0]))
                ? ForeignKeyCover.Partly
                : ForeignKeyCover.None;
        }

        if (IsCoveredOn(keyAttributes, partitionKey, key, candidates))
        {
            return ForeignKeyCover.Covered;
        }

        if (trailing is { Count: > 0 })
        {
            short[] leading = [.. keyAttributes.Where(x => !trailing.Contains(x))];

            if (leading.Length > 0 && leading.Length < keyAttributes.Count && IsCoveredOn(leading, [], key, candidates))
            {
                return ForeignKeyCover.Covered;
            }
        }

        return candidates.Any(x => Usable(x, key) && x.KeyAttributes.Count > 0 && key.Contains(x.KeyAttributes[0]))
            ? ForeignKeyCover.Partly
            : ForeignKeyCover.None;
    }

    /// <summary>
    /// <see cref="Judge" /> for a partitioned table, partition by partition (#178): an index built on one partition serves the
    /// lookup on that partition only, so each partition is judged against the table's own indexes (<see cref="CoveringIndexCandidate.Partition" />
    /// <see langword="null" />) and the ones built on it, and the table is as covered as its weakest partition. T15 and the database
    /// browser's Keys badge share it.
    /// </summary>
    /// <remarks>
    /// A partition with no index of its own is judged by the table's alone, and counted once per such partition
    /// (<paramref name="partitions" /> less the partitions that have one). With no index on any partition it is exactly
    /// <see cref="Judge" /> over the table's own, with every partition at its cover.
    /// </remarks>
    /// <param name="keyAttributes">The foreign key's columns (<c>conkey</c>).</param>
    /// <param name="partitionKey">The table's partition key columns, as <see cref="Judge" /> takes them.</param>
    /// <param name="indexes">The table's own indexes and the indexes built on its partitions.</param>
    /// <param name="partitions">How many leaf partitions the table has - at least as many as there are partitions with an index of their own.</param>
    /// <param name="trailing">As <see cref="Judge" />.</param>
    /// <param name="cast">As <see cref="Judge" />.</param>
    public static PartitionedCover JudgeAcrossPartitions(
        IReadOnlyList<short> keyAttributes,
        IReadOnlyList<short> partitionKey,
        IReadOnlyList<CoveringIndexCandidate> indexes,
        int partitions,
        IReadOnlyCollection<short>? trailing = null,
        IReadOnlyCollection<short>? cast = null)
    {
        ArgumentNullException.ThrowIfNull(keyAttributes);
        ArgumentNullException.ThrowIfNull(partitionKey);
        ArgumentNullException.ThrowIfNull(indexes);

        CoveringIndexCandidate[] own = [.. indexes.Where(static x => x.Partition is null)];
        ForeignKeyCover ownCover = Judge(keyAttributes, partitionKey, own, trailing, cast);

        (string Partition, ForeignKeyCover Cover)[] groups =
        [
            .. indexes
                .Where(static x => x.Partition is not null)
                .GroupBy(static x => x.Partition!, StringComparer.Ordinal)
                .OrderBy(static x => x.Key, StringComparer.Ordinal)
                .Select(x => (x.Key, Judge(keyAttributes, partitionKey, [.. own, .. x], trailing, cast))),
        ];

        // The count comes from the table read, the groups from the index read, which may be a moment later: a partition attached in
        // between must not make the words say "3 of its 2 partitions".
        int leaves = Math.Max(partitions, groups.Length);
        int ungrouped = leaves - groups.Length;

        if (groups.Length == 0)
        {
            return new PartitionedCover(ownCover, leaves, leaves, 0, null);
        }

        ForeignKeyCover weakest = groups.Min(static x => x.Cover);

        if (ungrouped > 0 && ownCover < weakest)
        {
            weakest = ownCover;
        }

        int atCover = groups.Count(x => x.Cover == weakest) + (ungrouped > 0 && ownCover == weakest ? ungrouped : 0);
        string? first = groups.Where(x => x.Cover == weakest).Select(static x => x.Partition).FirstOrDefault();

        return new PartitionedCover(weakest, leaves, atCover, groups.Length, first);
    }

    /// <summary>Whether <paramref name="indexes" /> holds one that covers a foreign key on <paramref name="keyAttributes" />.</summary>
    /// <param name="keyAttributes">The foreign key's columns (<c>conkey</c>), as attribute numbers of its table.</param>
    /// <param name="partitionKey">
    /// The table's partition key columns (<c>partattrs</c>) when it is a partitioned table, zero for an expression; empty
    /// otherwise.
    /// </param>
    /// <param name="indexes">The indexes on the table itself - a partitioned table's partitioned indexes.</param>
    public static bool IsCovered(IReadOnlyList<short> keyAttributes, IReadOnlyList<short> partitionKey, IEnumerable<CoveringIndexCandidate> indexes)
    {
        ArgumentNullException.ThrowIfNull(keyAttributes);
        ArgumentNullException.ThrowIfNull(partitionKey);
        ArgumentNullException.ThrowIfNull(indexes);

        HashSet<short> key = [.. keyAttributes];
        return IsCoveredOn(keyAttributes, partitionKey, key, indexes);
    }

    /// <summary>
    /// <see cref="IsCovered" /> for the columns
    /// the index must lead with, <paramref name="lookup" />, which may be fewer than the key's own (without a conjoined table's
    /// trailing <c>tenant_id</c>): a partial index's predicate is judged against <paramref name="wholeKey" /> always, since the
    /// referential lookup's <c>WHERE</c> names every column of the key.
    /// </summary>
    private static bool IsCoveredOn(
        IReadOnlyList<short> lookup,
        IReadOnlyList<short> partitionKey,
        IReadOnlySet<short> wholeKey,
        IEnumerable<CoveringIndexCandidate> indexes)
    {
        if (lookup.Count == 0)
        {
            return true;
        }

        HashSet<short> all = [.. lookup];
        HashSet<short>? pruned = PrunedRemainder(all, partitionKey);

        foreach (CoveringIndexCandidate index in indexes)
        {
            if (!Usable(index, wholeKey))
            {
                continue;
            }

            if (Leads(index.KeyAttributes, all) || (pruned is not null && Leads(index.KeyAttributes, pruned)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The key's columns the partition key leaves to an index - or <see langword="null" /> when pruning does not apply: the
    /// table is not partitioned, its partition key has an expression or a column outside the key, or the key is all
    /// partition key.
    /// </summary>
    internal static HashSet<short>? PrunedRemainder(HashSet<short> key, IReadOnlyList<short> partitionKey)
    {
        if (partitionKey.Count == 0 || partitionKey.Any(x => x <= 0 || !key.Contains(x)))
        {
            return null;
        }

        HashSet<short> remainder = [.. key.Except(partitionKey)];
        return remainder.Count == 0 ? null : remainder;
    }

    /// <summary>
    /// Whether an index can serve the check's lookup at all: valid; not partial, or partial on <c>IS NOT NULL</c> of the key's
    /// own columns only (<see cref="CoveringIndexCandidate.NotNullColumns" />); and an equality-answering method.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <param name="wholeKey">
    /// The foreign key's whole <c>conkey</c>, also where the caller tries a narrower set: the lookup's <c>WHERE</c> names every
    /// key column, so the planner may prove the predicate from any of them.
    /// </param>
    internal static bool Usable(CoveringIndexCandidate index, IReadOnlySet<short> wholeKey)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(wholeKey);

        return index.IsValid
            && (!index.IsPartial || (index.NotNullColumns is { Count: > 0 } tested && tested.All(wholeKey.Contains)))
            && (string.Equals(index.AccessMethod, "btree", StringComparison.Ordinal)
                || (string.Equals(index.AccessMethod, "hash", StringComparison.Ordinal) && index.KeyAttributes.Count == 1));
    }

    /// <summary>Whether the index's first <c>set.Count</c> key columns are exactly <paramref name="set" />, in any order.</summary>
    private static bool Leads(IReadOnlyList<short> keyColumns, HashSet<short> set) =>
        keyColumns.Count >= set.Count && set.SetEquals(keyColumns.Take(set.Count)) && keyColumns.Take(set.Count).Distinct().Count() == set.Count;
}

/// <summary>
/// Reads the one family of partial-index predicates the foreign-key rule accepts out of <c>pg_index.indpred::text</c> - the
/// stored node tree (<see cref="ForeignKeyCoverage.NotNullColumns" />). A small tokenizer of the node syntax - <c>{</c>,
/// <c>}</c>, <c>(</c>, <c>)</c>, <c>:field</c> and bare words - and a reader of three node kinds; every other node name ends the
/// read where it is named, unparsed. It has no regular expression and never throws.
/// </summary>
internal static class PredicateTreeReader
{
    /// <summary>The longest tree it reads: a predicate this long is not one of the accepted shapes.</summary>
    private const int MaxLength = 16 * 1024;

    /// <summary>How deep nodes may nest: the accepted shapes nest five deep, and the bound keeps the stack's use fixed.</summary>
    private const int MaxDepth = 24;

    /// <summary>See <see cref="ForeignKeyCoverage.NotNullColumns" />.</summary>
    /// <param name="tree"><c>indpred::text</c>.</param>
    internal static IReadOnlyList<short>? NotNullColumns(string? tree)
    {
        if (string.IsNullOrWhiteSpace(tree) || tree.Length > MaxLength)
        {
            return null;
        }

        Cursor cursor = new(tree);
        Node? root = cursor.ReadNode(0);

        if (root is null)
        {
            return null;
        }

        cursor.SkipWhitespace();

        if (!cursor.AtEnd)
        {
            return null;
        }

        List<short> columns = [];
        return Term(root, columns) && columns.Count > 0 ? [.. columns.Distinct()] : null;
    }

    /// <summary>One of the accepted terms: an <c>IS NOT NULL</c> test, a <c>NOT</c> of an <c>IS NULL</c> test, or an <c>AND</c> of terms.</summary>
    private static bool Term(Node node, List<short> columns)
    {
        if (node.Name == "NULLTEST")
        {
            return NullTest(node, "1", columns);
        }

        if (node.Name != "BOOLEXPR" || !node.Fields.TryGetValue(":boolop", out object? op) || op is not string boolOp
            || !node.Fields.TryGetValue(":args", out object? args) || args is not List<object> list || list.Count == 0)
        {
            return false;
        }

        switch (boolOp)
        {
            case "and":
                foreach (object item in list)
                {
                    if (item is not Node term || !Term(term, columns))
                    {
                        return false;
                    }
                }

                return true;

            case "not":
                return list.Count == 1 && list[0] is Node { Name: "NULLTEST" } test && NullTest(test, "0", columns);

            default:
                return false;
        }
    }

    /// <summary>A <c>NULLTEST</c> of the given kind (<c>0</c> is <c>IS NULL</c>, <c>1</c> is <c>IS NOT NULL</c>) over one column of the table itself.</summary>
    private static bool NullTest(Node node, string kind, List<short> columns)
    {
        if (!node.Fields.TryGetValue(":nulltesttype", out object? type) || type is not string testType || testType != kind
            || !node.Fields.TryGetValue(":argisrow", out object? isRow) || isRow is not string row || row != "false"
            || !node.Fields.TryGetValue(":arg", out object? arg) || arg is not Node { Name: "VAR" } variable
            || !Text(variable, ":varno", out string? varno) || varno != "1"
            || !Text(variable, ":varlevelsup", out string? levelsUp) || levelsUp != "0"
            || !Text(variable, ":varattno", out string? attributeText)
            || !short.TryParse(attributeText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out short attribute)
            || attribute <= 0)
        {
            return false;
        }

        columns.Add(attribute);
        return true;
    }

    private static bool Text(Node node, string field, out string? value)
    {
        if (node.Fields.TryGetValue(field, out object? raw) && raw is string text)
        {
            value = text;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>A node: its name and its fields, a value being a bare word, a node or a list of values.</summary>
    private sealed record Node(string Name, Dictionary<string, object> Fields);

    /// <summary>The position in the text, and the reads that move it. A read that fails returns <see langword="null" /> and the caller stops.</summary>
    private sealed class Cursor(string text)
    {
        private int _position;

        public bool AtEnd => _position >= text.Length;

        public void SkipWhitespace()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position]))
            {
                _position++;
            }
        }

        public Node? ReadNode(int depth)
        {
            SkipWhitespace();

            if (depth > MaxDepth || AtEnd || text[_position] != '{')
            {
                return null;
            }

            _position++;
            SkipWhitespace();

            string name = ReadWord();

            // Only these three are read, and no other is parsed further.
            if (name is not ("NULLTEST" or "BOOLEXPR" or "VAR"))
            {
                return null;
            }

            Dictionary<string, object> fields = new(StringComparer.Ordinal);

            while (true)
            {
                SkipWhitespace();

                if (AtEnd)
                {
                    return null;
                }

                if (text[_position] == '}')
                {
                    _position++;
                    return new Node(name, fields);
                }

                string field = ReadWord();

                if (field.Length < 2 || field[0] != ':' || fields.ContainsKey(field))
                {
                    return null;
                }

                object? value = ReadValue(depth + 1);

                if (value is null)
                {
                    return null;
                }

                fields.Add(field, value);
            }
        }

        private object? ReadValue(int depth)
        {
            SkipWhitespace();

            if (depth > MaxDepth || AtEnd)
            {
                return null;
            }

            switch (text[_position])
            {
                case '{':
                    return ReadNode(depth);

                case '(':
                    _position++;
                    List<object> items = [];

                    while (true)
                    {
                        SkipWhitespace();

                        if (AtEnd)
                        {
                            return null;
                        }

                        if (text[_position] == ')')
                        {
                            _position++;
                            return items;
                        }

                        object? item = ReadValue(depth + 1);

                        if (item is null)
                        {
                            return null;
                        }

                        items.Add(item);
                    }

                default:
                    string word = ReadWord();
                    return word.Length == 0 || word[0] == ':' ? null : word;
            }
        }

        /// <summary>A run of characters up to whitespace or a delimiter - empty at a delimiter.</summary>
        private string ReadWord()
        {
            int start = _position;

            while (_position < text.Length && !char.IsWhiteSpace(text[_position]) && text[_position] is not ('{' or '}' or '(' or ')'))
            {
                _position++;
            }

            return text[start.._position];
        }
    }
}
