using System.Globalization;
using System.Text;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Database.Services.Query;

namespace DataStudio.Marten.Services.Query;

/// <summary>A predicate and what the advisor thinks of it.</summary>
/// <param name="Predicate">The filter term.</param>
/// <param name="Verdict">The verdict.</param>
internal sealed record PredicateVerdict(DocumentPredicate Predicate, IndexVerdict Verdict);

/// <summary>The advice for a whole search: per term, for the sort, and the worst of them.</summary>
/// <param name="Worst">The worst verdict, which is what the search box shows.</param>
/// <param name="Predicates">One verdict per filter term, in order.</param>
/// <param name="Sort">The verdict on the sort key, when one was asked about.</param>
internal sealed record IndexAdvice(
    IndexVerdictLevel Worst,
    IReadOnlyList<PredicateVerdict> Predicates,
    IndexVerdict? Sort);

/// <summary>What a statement compares, as <see cref="IndexAdvisor.EvaluateOperand" /> judges it.</summary>
/// <param name="Subject">What the verdict is about, for the words that need a name.</param>
/// <param name="Path">The JSON keys of the member, outermost first; empty for the whole document.</param>
/// <param name="Expression">The expression as the statement wrote it (<c>(d.data #&gt;&gt; '{Email}')</c>); it is normalised inside the judge.</param>
/// <param name="Use">What the statement does with it.</param>
/// <param name="Wrapper">The one function the expression is wrapped in (<c>lower</c>), or <see langword="null" />.</param>
internal sealed record JsonOperand(string Subject, IReadOnlyList<string> Path, string Expression, JsonIndexUse Use, string? Wrapper)
{
    /// <summary>The column, when the expression is a duplicated member's own column.</summary>
    public string? Column { get; init; }

    /// <summary>The member as a <c>StoreOptions</c> lambda writes it (<c>Address.City</c>), when the caller knows it better than the JSON path says.</summary>
    public string? Member { get; init; }
}

/// <summary>
/// Says, before a filter runs, whether the database can answer it with an index — and if not, the exact
/// <c>StoreOptions</c> line the host would add to make it so (plan §3.4, differentiator 2).
/// </summary>
/// <remarks>
/// <para>
/// This is the thing a generic SQL UI cannot do. The studio knows the store's <c>DuplicatedFields</c> and
/// declared <c>Indexes</c> <em>and</em> what <c>pg_indexes</c> actually says, so it can tell the
/// difference between "this filter is indexed", "this filter reads the column of every row" and "this
/// filter reads every document's JSON as text".
/// </para>
/// <para>
/// The three levels mean one thing each. <b>Green</b>: an index can serve this — the leading column of a
/// btree, a computed index whose expression matches, or a GIN index for containment. <b>Amber</b>: an
/// index names the column but not in a position this filter can use, so Postgres may or may not take it.
/// <b>Red</b>: nothing serves it and every row is read; the page offers "Run anyway" and prints the
/// suggestion. The worst verdict wins for the search as a whole.
/// </para>
/// <para>
/// It reads index definitions as text rather than asking Postgres to plan the query. That is deliberate:
/// <c>EXPLAIN</c> costs a round trip per keystroke and answers for one set of statistics rather than for
/// the shape of the filter. A text read is approximate, and is allowed to be — the verdict is advice, and
/// the "Run anyway" button is always there.
/// </para>
/// </remarks>
internal static class IndexAdvisor
{
    /// <summary>Evaluates every predicate, and the sort key when one is given.</summary>
    /// <param name="table">The collection.</param>
    /// <param name="indexes">The table's indexes.</param>
    /// <param name="predicates">The search's terms.</param>
    /// <param name="sort">The sort key, or <see langword="null" />.</param>
    /// <param name="tenantInScope">Whether a tenant is in scope, so the statement carries a <c>tenant_id</c> test; a <c>tenant:</c> term in the search is one too.</param>
    /// <param name="members">The search's members the store's mapping declares, which it compares as Marten does (<see cref="DocumentQueryBuilder.SearchOperand" />); or <see langword="null" />.</param>
    /// <param name="sortMember">The member a JSON-path sort orders by, as Marten compares it, or <see langword="null" /> where the sort reads the JSON text.</param>
    /// <param name="direction">The sort's direction, which decides whether an index of the member serves it.</param>
    public static IndexAdvice Evaluate(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        IReadOnlyList<DocumentPredicate> predicates,
        DocumentColumn? sort = null,
        bool tenantInScope = false,
        IReadOnlyDictionary<string, SearchMember>? members = null,
        SortMember? sortMember = null,
        SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(predicates);

        bool testsTenantId = Conjoined(table) && (tenantInScope || predicates.Any(static x => x is DocumentPredicate.Tenant));

        List<PredicateVerdict> verdicts = [];
        var worst = IndexVerdictLevel.Green;

        foreach (var predicate in predicates)
        {
            var verdict = Evaluate(table, indexes, predicate, testsTenantId, members);

            verdicts.Add(new PredicateVerdict(predicate, verdict));

            if (verdict.Level > worst)
            {
                worst = verdict.Level;
            }
        }

        IndexVerdict? sortVerdict = null;

        if (sort is not null)
        {
            sortVerdict = EvaluateSort(table, indexes, sort, testsTenantId, sortMember, direction);

            if (sortVerdict.Level > worst)
            {
                worst = sortVerdict.Level;
            }
        }

        return new IndexAdvice(worst, verdicts, sortVerdict);
    }

    /// <summary>Evaluates one predicate.</summary>
    /// <param name="table">The collection.</param>
    /// <param name="indexes">The table's indexes.</param>
    /// <param name="predicate">The term.</param>
    /// <param name="testsTenantId">Whether the statement tests <c>tenant_id</c>, so an index that leads with it serves a test on the next key.</param>
    /// <param name="members">The search's members the store's mapping declares, or <see langword="null" />.</param>
    public static IndexVerdict Evaluate(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DocumentPredicate predicate,
        bool testsTenantId = false,
        IReadOnlyDictionary<string, SearchMember>? members = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);

        return predicate switch
        {
            DocumentPredicate.IdEquals => new IndexVerdict(
                IndexVerdictLevel.Green, "id is the primary key.", null),

            DocumentPredicate.Tenant => EvaluateTenant(table, indexes),
            DocumentPredicate.IsDeleted => EvaluateDeleted(table, indexes, testsTenantId),
            DocumentPredicate.SubclassIs => EvaluateSubclass(table, indexes, testsTenantId),
            DocumentPredicate.Contains contains => EvaluateContainment(table, indexes, contains, testsTenantId),

            DocumentPredicate.FreeText => new IndexVerdict(
                IndexVerdictLevel.Red,
                "Free text reads every document's JSON as text; no index can serve a leading-wildcard match.",
                null),

            DocumentPredicate.FieldLike like => EvaluateLike(table, indexes, like, testsTenantId, members),
            DocumentPredicate.FieldCompare compare => EvaluateCompare(table, indexes, compare, testsTenantId, members),

            _ => new IndexVerdict(IndexVerdictLevel.Amber, "The studio has no verdict for this filter.", null),
        };
    }

    /// <summary>
    /// One verdict on one expression a statement compares, for every advisor: the index must start with exactly that expression, with the
    /// access method, operator class and collation that can answer the operator (<see cref="JsonIndexServing" />).
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="indexes">The table's indexes.</param>
    /// <param name="operand">What the statement compares.</param>
    /// <param name="conditions">The scan's conditions, which a partial index's predicate must be among, or <see langword="null" />.</param>
    /// <param name="testsTenantId">Whether the statement tests <c>tenant_id</c>: only then does an index that leads with it serve a test on the key after it.</param>
    public static IndexVerdict EvaluateOperand(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        JsonOperand operand,
        string? conditions,
        bool testsTenantId = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(operand);

        IReadOnlyList<string> path = operand.Path;
        string p = string.Join('.', path);
        string m = operand.Member ?? MemberPath(path);
        JsonIndexUse use = operand.Use;
        bool tenantTested = testsTenantId && Conjoined(table);
        string what = use switch
        {
            JsonIndexUse.Prefix or JsonIndexUse.Pattern or JsonIndexUse.UnknownPattern => "pattern",
            JsonIndexUse.Containment => "containment test",
            JsonIndexUse.KeyExists => "key-existence test",
            _ => "comparison",
        };

        if (use is JsonIndexUse.NotEqual or JsonIndexUse.Negated)
        {
            return new IndexVerdict(IndexVerdictLevel.Red, "A not-equal or NOT LIKE test on " + p + " reads every row, whatever the index.", null);
        }

        List<JsonIndexCandidate> candidates =
            [.. indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, JsonIndexExpression.Predicate(x.Definition)))];
        JsonServing judged = JsonIndexServing.Judge(candidates, JsonIndexExpression.Normalize(operand.Expression), use, tenantTested, conditions);

        if (judged.Serving is { } serving)
        {
            return new IndexVerdict(IndexVerdictLevel.Green, "The index " + serving.Name + " serves this " + what + ".", null);
        }

        if (judged.PartialOnly is { } partial)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Amber,
                "The index " + partial.Name + " serves this " + what + " only where its condition (" + partial.Predicate
                + ") holds, which the studio cannot tell of this statement.",
                null);
        }

        DuplicatedColumnInfo? duplicated = path.Count > 0 && use is not (JsonIndexUse.Containment or JsonIndexUse.KeyExists) ? table.FindDuplicated(path) : null;

        if (duplicated is not null && operand.Column is null)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Red,
                p + " is duplicated into the column " + duplicated.ColumnName + ", but this statement reads it from the JSON, which no index on the column serves: compare "
                + duplicated.ColumnName + " instead.",
                null);
        }

        string? lowerOrUpper = operand.Wrapper is "lower" or "upper" ? operand.Wrapper : null;
        string casing = lowerOrUpper == "lower" ? "Lower" : "Upper";

        switch (use)
        {
            case JsonIndexUse.Equality or JsonIndexUse.Range or JsonIndexUse.Other:
                if (operand.Column is not null && operand.Wrapper is null && duplicated is not null)
                {
                    return DuplicatedColumn(table, indexes, duplicated, path, tenantTested);
                }

                if (operand.Wrapper is { } wrapper)
                {
                    return lowerOrUpper is not null
                        ? new IndexVerdict(
                            IndexVerdictLevel.Red,
                            wrapper + "(" + p + ") is not the expression any index starts with.",
                            StoreOptionsLine(table, "Index(x => x." + m + ", i => i.Casing = ComputedIndex.Casings." + casing + ")"))
                        : new IndexVerdict(
                            IndexVerdictLevel.Red,
                            p + " is compared through " + wrapper + "(), which no index the studio can recommend serves.",
                            null);
                }

                if (path.Count > 0 && indexes.FirstOrDefault(x => JsonIndexExpression.MentionsPath(x.Definition, path)) is { } near)
                {
                    return new IndexVerdict(
                        IndexVerdictLevel.Red,
                        p + " is compared as " + operand.Expression + ", which the index " + near.Name
                        + " does not serve: an index serves a filter on exactly the expression it starts with.",
                        StoreOptionsLine(table, "Duplicate(x => x." + m + ")"));
                }

                return new IndexVerdict(
                    IndexVerdictLevel.Red,
                    HasGinOnData(indexes)
                        ? p + " is only in the JSON. The GIN index on data serves containment (@>), not a comparison on one member, so every document is read."
                        : p + " is only in the JSON, so every document is read.",
                    StoreOptionsLine(table, "Duplicate(x => x." + m + ")"));

            case JsonIndexUse.Prefix or JsonIndexUse.UnknownPattern:
            {
                string reason = use == JsonIndexUse.Prefix
                    ? "A LIKE on " + p + " that starts with fixed text is served by a b-tree only with the text_pattern_ops operator class or the C collation, or by a trigram index."
                    : "The pattern on " + p + " is a parameter, so the studio cannot tell whether it starts with fixed text: a prefix is served by a b-tree with the "
                      + "text_pattern_ops operator class or the C collation, any other pattern only by a trigram index.";
                IndexVerdictLevel level = IndexVerdictLevel.Red;

                if (judged.CollationDependent is { } dependent)
                {
                    reason += " The index " + dependent.Name + " starts with this expression with the default operator class, which serves a LIKE prefix only when the database's collation is C.";
                    level = IndexVerdictLevel.Amber;
                }

                string? line = path.Count == 0
                    ? null
                    : operand.Wrapper is null
                        ? StoreOptionsLine(table, "Index(x => x." + m + ", i => i.Mask = \"? text_pattern_ops\")")
                        : lowerOrUpper is not null
                            ? StoreOptionsLine(table, "Index(x => x." + m + ", i => { i.Casing = ComputedIndex.Casings." + casing + "; i.Mask = \"? text_pattern_ops\"; })")
                            : null;

                return new IndexVerdict(level, reason, line);
            }

            case JsonIndexUse.Pattern:
                return new IndexVerdict(
                    IndexVerdictLevel.Red,
                    "A pattern on " + p + " that does not start with fixed text, or is matched case-insensitively, is served only by a trigram index "
                    + "(the pg_trgm extension's gin_trgm_ops) on exactly this expression.",
                    null);

            case JsonIndexUse.Containment:
                return path.Count == 0
                    ? new IndexVerdict(IndexVerdictLevel.Red, "Containment without a GIN index on data reads every document.", StoreOptionsLine(table, "GinIndexJsonData()"))
                    : new IndexVerdict(
                        IndexVerdictLevel.Red,
                        "Containment on " + p + " is served only by a GIN index on that member.",
                        StoreOptionsLine(table, "GinIndexJsonDataMember(x => x." + m + ")"));

            default:
                return path.Count == 0
                    ? new IndexVerdict(
                        IndexVerdictLevel.Red,
                        "A key-existence test (?, ?|, ?&) on the document is served only by a GIN index on data with the default jsonb_ops operator class, "
                        + "and GinIndexJsonData() declares jsonb_path_ops.",
                        null)
                    : new IndexVerdict(
                        IndexVerdictLevel.Red,
                        "A key-existence test (?, ?|, ?&) on " + p + " is served only by a GIN index with the default jsonb_ops operator class on exactly the "
                        + "expression the filter tests, and GinIndexJsonDataMember() declares a jsonb_path_ops index, which serves @> only: the studio has no line to offer.",
                        null);
        }
    }

    /// <summary>Evaluates a sort key, which is a separate question from any filter.</summary>
    /// <remarks>
    /// The <c>id</c> verdict says more than "this is indexed" because the default order is <c>id desc</c>
    /// and a person reading a list top-down will take it for newest-first. That is true of every identity
    /// <em>Marten</em> assigns and of nothing else: an application that sets its own
    /// <c>Guid.NewGuid()</c> gets version-4 randomness, and a descending sort over it is an arbitrary
    /// order that looks chronological because the newest rows are not at the bottom. Saying so on the
    /// chip is the only place a person finds out.
    /// </remarks>
    /// <param name="table">The collection.</param>
    /// <param name="indexes">The indexes the database actually has.</param>
    /// <param name="sort">The column being sorted on.</param>
    /// <param name="testsTenantId">Whether the statement tests <c>tenant_id</c>, so an index that leads with it serves the sort too.</param>
    /// <param name="sortMember">The member a JSON-path sort orders by, as Marten compares it, or <see langword="null" /> where it orders by the JSON text.</param>
    /// <param name="direction">The sort's direction.</param>
    public static IndexVerdict EvaluateSort(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DocumentColumn sort,
        bool testsTenantId = false,
        SortMember? sortMember = null,
        SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);

        switch (sort)
        {
            case DocumentColumn.Id:
                return new IndexVerdict(
                    IndexVerdictLevel.Green,
                    "id is the primary key. Descending is newest-first only where Marten assigned the id " +
                    "- a Comb Guid, HiLo, Identity or Sequence; an application that writes its own " +
                    "Guid.NewGuid() gets v4 randomness, which orders arbitrarily.",
                    null);

            case DocumentColumn.Metadata metadata:
            {
                var column = table.MetadataColumnName(metadata.Column);

                if (column is null)
                {
                    return new IndexVerdict(
                        IndexVerdictLevel.Red, $"{metadata.Column} is not enabled on this collection.", null);
                }

                var order = (Descending: direction == SortDirection.Descending, NullsFirst: DocumentQueryBuilder.SortsNullsFirst(table, sort, direction));
                var tenantTested = testsTenantId && Conjoined(table);
                var byColumn = ForColumn(indexes, column, tenantTested, order);

                if (byColumn.Level == IndexVerdictLevel.Green)
                {
                    return byColumn with { Reason = $"Sorted by {column}, which an index leads with." };
                }

                if (MisorderedIndex(indexes, column, tenantTested, order) is { } misordered)
                {
                    return Misordered(misordered, column, order);
                }

                // mt_last_modified is the one metadata column a host can index from StoreOptions, and it
                // is the one people reach for, so it gets the fix line the way a filter on a duplicated
                // field does. `Index(x => ...)` is not available for a metadata column - it takes a member
                // expression on the document - and the declared call is better than the hand-rolled DDL
                // anyway: an index the configuration does not ask for is dropped by the next apply, which
                // is what IndexAdvice.UndeclaredSuggestion says at length on the Schema screen.
                if (metadata.Column == DocumentMetadataColumn.LastModified)
                {
                    return new IndexVerdict(
                        byColumn.Level,
                        $"Sorting by {column} reads and sorts the whole collection: Marten declares no " +
                        "index on it unless the store asks for one. Declare it rather than creating it by " +
                        "hand - AutoCreate.CreateOrUpdate is not additive, and an index the configuration " +
                        "does not ask for is dropped by the next apply.",
                        StoreOptionsLine(table, "IndexLastModified()"));
                }

                return new IndexVerdict(
                    byColumn.Level,
                    $"Sorting by {column} with no index behind it means reading and sorting the whole collection.",
                    byColumn.Suggestion);
            }

            case DocumentColumn.Duplicated duplicated:
            {
                var order = (Descending: direction == SortDirection.Descending, NullsFirst: DocumentQueryBuilder.SortsNullsFirst(table, sort, direction));
                var tenantTested = testsTenantId && Conjoined(table);
                var byColumn = ForColumn(indexes, duplicated.ColumnName, tenantTested, order);

                if (byColumn.Level != IndexVerdictLevel.Green
                    && MisorderedIndex(indexes, duplicated.ColumnName, tenantTested, order) is { } misordered)
                {
                    return Misordered(misordered, duplicated.ColumnName, order);
                }

                return byColumn.Level == IndexVerdictLevel.Green
                    ? byColumn with { Reason = $"Sorted by {duplicated.ColumnName}, which an index leads with." }
                    : new IndexVerdict(
                        byColumn.Level,
                        $"Sorting by {duplicated.ColumnName} with no index behind it sorts the whole collection.",
                        Duplicate(table, [duplicated.ColumnName]));
            }

            case DocumentColumn.JsonPath path when sortMember is not null:
                return EvaluateMemberSort(table, indexes, path, sortMember, testsTenantId && Conjoined(table), direction);

            case DocumentColumn.JsonPath path:
            {
                var duplicatedColumn = table.FindDuplicated(path.Path);

                return duplicatedColumn is null
                    ? new IndexVerdict(
                        IndexVerdictLevel.Red,
                        $"Sorting by {Join(path.Path)} reads that property out of every document's JSON.",
                        Duplicate(table, path.Path))
                    : ForColumn(indexes, duplicatedColumn.ColumnName, testsTenantId && Conjoined(table));
            }

            default:
                return new IndexVerdict(IndexVerdictLevel.Amber, "The studio has no verdict for this sort.", null);
        }
    }

    /// <summary>
    /// A sort by a member the store's mapping declares, which the statement orders by as Marten compares it. A computed index Marten declares is
    /// ascending with nulls last, which serves an ascending sort that keeps the documents without the member last; descending, with those still
    /// last, no such index serves it (an <c>ASC NULLS LAST</c> index read backwards is <c>DESC NULLS FIRST</c>).
    /// </summary>
    private static IndexVerdict EvaluateMemberSort(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DocumentColumn.JsonPath path,
        SortMember sortMember,
        bool tenantTested,
        SortDirection direction)
    {
        List<JsonIndexCandidate> candidates =
            [.. indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, JsonIndexExpression.Predicate(x.Definition)))];
        JsonServing judged = JsonIndexServing.Judge(
            candidates, JsonIndexExpression.Normalize(sortMember.Locator.Sql(true)), JsonIndexUse.Range, tenantTested, null);
        var descending = direction == SortDirection.Descending;

        if (judged.Serving is { } serving)
        {
            return descending
                ? new IndexVerdict(
                    IndexVerdictLevel.Amber,
                    "The index " + serving.Name + " serves this order ascending. Descending, with the documents that have no " + Join(path.Path)
                    + " kept last, Postgres reads and sorts the whole collection.",
                    null)
                : new IndexVerdict(IndexVerdictLevel.Green, "The index " + serving.Name + " serves this order.", null);
        }

        if (!descending && judged.PartialOnly is { } partial)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Amber,
                "The index " + partial.Name + " serves this order only where its condition (" + partial.Predicate
                + ") holds, which the studio cannot tell of this statement.",
                null);
        }

        if (descending)
        {
            // No line: Marten's Index(x => x.M) is ASC NULLS LAST and cannot serve DESC NULLS LAST (a full Sort, measured), so offering it would promise what it cannot do.
            return new IndexVerdict(
                IndexVerdictLevel.Red,
                "Sorting by " + Join(path.Path) + " descending, with the documents that have no " + Join(path.Path)
                + " kept last, reads and sorts the whole collection: the index Marten declares for it would serve the ascending order only.",
                null);
        }

        var names = string.Join('.', sortMember.Members.Select(static x => x.Name));

        return new IndexVerdict(
            IndexVerdictLevel.Red,
            "Sorting by " + Join(path.Path) + " reads and sorts the whole collection: no index starts with the expression Marten writes for it.",
            StoreOptionsLine(table, "Index(x => x." + names + ")"));
    }

    private static IndexVerdict EvaluateTenant(DocumentTableInfo table, IReadOnlyList<StoreIndex> indexes)
    {
        if (table.TenancyStyle != JasperFx.MultiTenancy.TenancyStyle.Conjoined)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Red,
                $"'{table.Alias}' is not conjoined-tenanted, so there is no tenant_id to filter on.",
                StoreOptionsLine(table, "MultiTenanted()"));
        }

        var column = table.MetadataColumnName(DocumentMetadataColumn.TenantId) ?? "tenant_id";
        var verdict = ForColumn(indexes, column);

        return verdict.Level switch
        {
            IndexVerdictLevel.Green => verdict with { Reason = "tenant_id leads an index." },
            IndexVerdictLevel.Amber => verdict with
            {
                Reason = "tenant_id is part of the primary key but does not lead it, so Postgres may still scan.",
            },
            _ => new IndexVerdict(IndexVerdictLevel.Red, "No index covers tenant_id.", null),
        };
    }

    /// <summary>
    /// A subclass filter, which on a hierarchy Marten migrated is green.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Marten does index <c>mt_doc_type</c>.</b> <c>Marten.Storage.DocumentTable</c>'s constructor runs
    /// <c>if (mapping.IsHierarchy()) { Indexes.Add(new DocumentIndex(_mapping, SchemaConstants.DocumentTypeColumn)); … }</c>
    /// — verified against the Marten 9.35.0 tag, 2026-09-14, and asserted live by
    /// <c>DocumentSubclassIndexLiveTests</c>. The remark that used to be here predicted amber for every
    /// hierarchy, which was wrong about the common case and would have had somebody chasing an index that
    /// is already there.
    /// </para>
    /// <para>
    /// The amber branch is therefore not the normal answer but the drifted one: the column exists and the
    /// index Marten declares for it does not, which means the migration has not been applied here or the
    /// index was dropped by hand.
    /// </para>
    /// </remarks>
    private static IndexVerdict EvaluateSubclass(DocumentTableInfo table, IReadOnlyList<StoreIndex> indexes, bool testsTenantId)
    {
        var column = table.MetadataColumnName(DocumentMetadataColumn.DocumentType);

        if (column is null)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Red,
                $"'{table.Alias}' is not a hierarchy, so it has no mt_doc_type column.",
                null);
        }

        var verdict = ForColumn(indexes, column, testsTenantId && Conjoined(table));

        return verdict.Level == IndexVerdictLevel.Green
            ? verdict with { Reason = $"{column} leads an index." }
            : new IndexVerdict(
                IndexVerdictLevel.Amber,
                $"A subclass shares its root's table and is found through {column}. Marten declares an " +
                $"index on it for every hierarchy, and this database does not have it - so the migration " +
                "has not been applied here, and the filter scans the table until it is.",
                null);
    }

    private static IndexVerdict EvaluateDeleted(DocumentTableInfo table, IReadOnlyList<StoreIndex> indexes, bool testsTenantId)
    {
        if (!table.SoftDeleteEnabled)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Red,
                $"'{table.Alias}' is not soft-deleted, so it has no mt_deleted column.",
                StoreOptionsLine(table, "SoftDeleted()"));
        }

        var column = table.MetadataColumnName(DocumentMetadataColumn.IsSoftDeleted) ?? "mt_deleted";
        var verdict = ForColumn(indexes, column, testsTenantId && Conjoined(table));

        return verdict.Level == IndexVerdictLevel.Green
            ? verdict with { Reason = $"{column} leads an index." }
            : new IndexVerdict(
                verdict.Level,
                $"No index leads with {column}; on a mostly-live collection Postgres will scan for the deleted rows.",
                StoreOptionsLine(table, "SoftDeletedWithIndex()"));
    }

    /// <summary>Containment (<c>@&gt;</c>) on the document: green for a GIN index on <c>data</c> that serves it, amber for one that is partial, red otherwise.</summary>
    private static IndexVerdict EvaluateContainment(DocumentTableInfo table, IReadOnlyList<StoreIndex> indexes, DocumentPredicate.Contains contains, bool testsTenantId)
    {
        JsonOperand operand = DocumentQueryBuilder.SearchOperand(table, contains)!;
        IndexVerdict verdict = EvaluateOperand(table, indexes, operand, null, testsTenantId);

        return verdict.Level == IndexVerdictLevel.Green
            ? new IndexVerdict(IndexVerdictLevel.Green, "Containment is served by the GIN index " + JudgedName(indexes, operand, table, testsTenantId) + ".", null)
            : verdict;
    }

    /// <summary>The name of the index the judge finds serving <paramref name="operand" />, for a verdict that has already been found green.</summary>
    private static string JudgedName(IReadOnlyList<StoreIndex> indexes, JsonOperand operand, DocumentTableInfo table, bool testsTenantId) =>
        JsonIndexServing.Judge(
            [.. indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, JsonIndexExpression.Predicate(x.Definition)))],
            JsonIndexExpression.Normalize(operand.Expression),
            operand.Use,
            testsTenantId && Conjoined(table),
            null).Serving?.Name ?? string.Empty;

    private static IndexVerdict EvaluateLike(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DocumentPredicate.FieldLike like,
        bool testsTenantId,
        IReadOnlyDictionary<string, SearchMember>? members)
    {
        var path = like.Path;
        var duplicated = table.FindDuplicated(path);
        var column = duplicated?.ColumnName;
        JsonOperand operand = DocumentQueryBuilder.SearchOperand(table, like, members)!;

        // The search matches case-insensitively with a leading wildcard, so only a trigram index on exactly the expression it compares serves it.
        if (EvaluateOperand(table, indexes, operand, null, testsTenantId) is { Level: IndexVerdictLevel.Green } served)
        {
            return new IndexVerdict(IndexVerdictLevel.Green, $"A trigram index ({JudgedName(indexes, operand, table, testsTenantId)}) serves this match.", null);
        }

        if (column is not null)
        {
            return new IndexVerdict(
                IndexVerdictLevel.Amber,
                $"A contains-match on {column} still reads every row, but only that column rather than the JSON. " +
                "Only a pg_trgm index can serve a leading wildcard.",
                null);
        }

        return new IndexVerdict(
            IndexVerdictLevel.Red,
            $"A contains-match on {Join(path)} reads that property out of every document's JSON.",
            Duplicate(table, path));
    }

    private static IndexVerdict EvaluateCompare(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DocumentPredicate.FieldCompare compare,
        bool testsTenantId,
        IReadOnlyDictionary<string, SearchMember>? members)
    {
        JsonOperand operand = DocumentQueryBuilder.SearchOperand(table, compare, members)!;

        // A duplicated column the search compares itself: the column's index serves it, as far as its leading key goes. A not-equal test reads every row.
        if (operand.Column is not null && table.FindDuplicated(compare.Path) is { } duplicated && operand.Use != JsonIndexUse.NotEqual)
        {
            return DuplicatedColumn(table, indexes, duplicated, compare.Path, testsTenantId && Conjoined(table));
        }

        return EvaluateOperand(table, indexes, operand, null, testsTenantId);
    }

    /// <summary>
    /// The verdict on a duplicated column asked about by name, with no value to convert: a statement's filter read as that column, or LINQ's
    /// member. Green when an index leads with it, amber when one merely names it.
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="indexes">The table's indexes.</param>
    /// <param name="column">The duplicated column.</param>
    /// <param name="testsTenantId">Whether the statement tests <c>tenant_id</c>, so an index that leads with it serves the column after it.</param>
    public static IndexVerdict EvaluateDuplicatedColumn(DocumentTableInfo table, IReadOnlyList<StoreIndex> indexes, DuplicatedColumnInfo column, bool testsTenantId = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(column);

        return DuplicatedColumn(table, indexes, column, [.. column.MemberPath.Split('.')], testsTenantId && Conjoined(table));
    }

    /// <summary>The verdict on a comparison of a duplicated column: green when an index leads with it, amber when one merely names it.</summary>
    private static IndexVerdict DuplicatedColumn(
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        DuplicatedColumnInfo duplicated,
        IReadOnlyList<string> path,
        bool testsTenantId)
    {
        var verdict = ForColumn(indexes, duplicated.ColumnName, testsTenantId);

        // "a duplicated field" is only true of half of these. The other half is a metadata column the
        // member is stored in, and telling somebody to Duplicate(x => x.Version) would be advice
        // Marten discards: it re-points that very field at mt_version and marks it search-only.
        var what = duplicated.IsMetadataAlias
            ? $"{duplicated.ColumnName} is where Marten stores {duplicated.MemberPath}"
            : $"{duplicated.ColumnName} is a duplicated field";

        return verdict.Level switch
        {
            IndexVerdictLevel.Green => verdict with { Reason = $"{what} and leads an index." },
            IndexVerdictLevel.Amber => verdict with
            {
                Reason = $"{duplicated.ColumnName} is in an index but does not lead it.",
            },
            _ => new IndexVerdict(
                IndexVerdictLevel.Red,
                $"{what}, but no index covers it, so every row is read.",
                Index(table, path)),
        };
    }

    /// <summary>
    /// The verdict for a plain column: green when an index leads with it, amber when an index merely names
    /// it, red when nothing does. Where the statement tests <c>tenant_id</c>, a column that is the second key of an index whose first key is
    /// <c>tenant_id</c> is green too: Marten 10 leads a conjoined type's indexes with <c>tenant_id</c>. Without that test Postgres before 18 does not use such an
    /// index (measured: a sequential scan), so the column only counts as named.
    /// </summary>
    private static IndexVerdict ForColumn(
        IReadOnlyList<StoreIndex> indexes,
        string column,
        bool testsTenantId = false,
        (bool Descending, bool NullsFirst)? order = null)
    {
        var mentioned = false;

        foreach (var index in indexes)
        {
            var definition = index.Definition.ToLowerInvariant();
            var lowered = column.ToLowerInvariant();

            if (Leads(index, column, testsTenantId) && (order is not { } wanted || Serves(index, column, testsTenantId, wanted)))
            {
                return new IndexVerdict(IndexVerdictLevel.Green, $"{column} leads the index {index.Name}.", null);
            }

            mentioned |= MentionsColumn(definition, lowered);
        }

        return mentioned
            ? new IndexVerdict(IndexVerdictLevel.Amber, $"{column} is in an index, but does not lead one.", null)
            : new IndexVerdict(IndexVerdictLevel.Red, $"No index covers {column}.", null);
    }

    /// <summary>Whether the index leads with <paramref name="column" />: its first key, or its second where the first is <c>tenant_id</c> and the statement tests it.</summary>
    private static bool Leads(StoreIndex index, string column, bool testsTenantId)
    {
        var lowered = column.ToLowerInvariant();

        return string.Equals(LeadingColumn(index.Definition.ToLowerInvariant()), lowered, StringComparison.Ordinal)
            || (testsTenantId && LeadingKey(index.Definition, testsTenantId) is { } key && string.Equals(JsonIndexExpression.Normalize(key), lowered, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether an index that <see cref="Leads" /> with the column gives <paramref name="order" />: a b-tree whose key reads that order forward or
    /// backward (a backward read flips the direction and the NULL placement together). A key the text reader cannot find is given the benefit of the doubt.
    /// </summary>
    private static bool Serves(StoreIndex index, string column, bool testsTenantId, (bool Descending, bool NullsFirst) order)
    {
        if (JsonIndexExpression.Method(index.Definition) is not ("btree" or ""))
        {
            return false;
        }

        var keys = JsonIndexExpression.KeyParts(index.Definition);
        var lowered = column.ToLowerInvariant();
        IndexKeyPart? key = null;

        if (keys.Count > 0 && string.Equals(LeadingColumn(index.Definition.ToLowerInvariant()), lowered, StringComparison.Ordinal))
        {
            key = keys[0];
        }
        else if (testsTenantId && keys.Count > 1 && JsonIndexExpression.Normalize(keys[0].Expression) == "tenant_id"
            && string.Equals(JsonIndexExpression.Normalize(keys[1].Expression), lowered, StringComparison.Ordinal))
        {
            key = keys[1];
        }

        return key is null
            || (key.Descending == order.Descending && key.NullsFirst == order.NullsFirst)
            || (key.Descending != order.Descending && key.NullsFirst != order.NullsFirst);
    }

    /// <summary>The first index that leads with the column without giving <paramref name="order" />, and only when no index gives it.</summary>
    private static StoreIndex? MisorderedIndex(IReadOnlyList<StoreIndex> indexes, string column, bool testsTenantId, (bool Descending, bool NullsFirst) order)
    {
        StoreIndex? first = null;

        foreach (var index in indexes)
        {
            if (!Leads(index, column, testsTenantId))
            {
                continue;
            }

            if (Serves(index, column, testsTenantId, order))
            {
                return null;
            }

            first ??= index;
        }

        return first;
    }

    private static IndexVerdict Misordered(StoreIndex index, string column, (bool Descending, bool NullsFirst) order)
    {
        var wanted = !order.Descending ? "ascending, with NULLs last" : order.NullsFirst ? "descending, with NULLs first" : "descending, with NULLs last";

        return new IndexVerdict(
            IndexVerdictLevel.Amber,
            "The index " + index.Name + " leads with " + column + " but cannot give this order (" + wanted + "), so Postgres reads and sorts the whole collection.",
            null);
    }

    private static string? LeadingKey(string definition, bool skipTenantId) => JsonIndexExpression.LeadingKey(definition, skipTenantId);

    /// <summary>Whether an index is a GIN index on <c>data</c> itself: its leading key is the whole document.</summary>
    private static bool HasGinOnData(IReadOnlyList<StoreIndex> indexes) =>
        indexes.Any(static x => JsonIndexExpression.Method(x.Definition) == "gin"
            && JsonIndexExpression.LeadingKey(x.Definition, false) is { } key
            && JsonIndexExpression.Normalize(key) == DocumentTableInfo.DataColumn);

    /// <summary>The first column or expression inside the index's column list, lower-cased.</summary>
    internal static string? LeadingColumn(string definition)
    {
        var body = JsonIndexExpression.IndexBody(definition);

        if (body is null)
        {
            return null;
        }

        var depth = 0;
        var end = body.Length;

        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];

            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                end = i;
                break;
            }
        }

        var first = body[..end].Trim();

        // Drop an operator class or a sort modifier: "data jsonb_path_ops", "name desc".
        var space = first.IndexOf(' ', StringComparison.Ordinal);

        if (space > 0)
        {
            first = first[..space];
        }

        return first.Trim('"').ToLowerInvariant();
    }

    private static bool MentionsColumn(string definition, string column)
    {
        var body = JsonIndexExpression.IndexBody(definition) ?? definition;
        var from = 0;

        while (true)
        {
            var index = body.IndexOf(column, from, StringComparison.OrdinalIgnoreCase);

            if (index < 0)
            {
                return false;
            }

            var before = index == 0 || !IsIdentifierChar(body[index - 1]);
            var afterIndex = index + column.Length;
            var after = afterIndex >= body.Length || !IsIdentifierChar(body[afterIndex]);

            if (before && after)
            {
                return true;
            }

            from = index + 1;
        }
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool Conjoined(DocumentTableInfo table) => table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined;

    private static string Duplicate(DocumentTableInfo table, IReadOnlyList<string> path) =>
        StoreOptionsLine(table, $"Duplicate(x => x.{MemberPath(path)})");

    private static string Index(DocumentTableInfo table, IReadOnlyList<string> path) =>
        StoreOptionsLine(table, $"Index(x => x.{MemberPath(path)})");

    private static string StoreOptionsLine(DocumentTableInfo table, string call) =>
        $"options.Schema.For<{table.DocumentTypeName ?? table.Alias}>().{call};";

    private static string MemberPath(IReadOnlyList<string> path)
    {
        var builder = new StringBuilder();

        foreach (var segment in path)
        {
            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            builder.Append(segment.Length == 0
                ? segment
                : char.ToUpper(segment[0], CultureInfo.InvariantCulture) + segment[1..]);
        }

        return builder.ToString();
    }

    private static string Join(IReadOnlyList<string> path) => string.Join('.', path);
}
