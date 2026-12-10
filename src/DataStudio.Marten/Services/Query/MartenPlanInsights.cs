using System.Globalization;
using System.Text.RegularExpressions;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Query;
using DataStudio.Database.Services.Query;

namespace DataStudio.Marten.Services.Query;

/// <summary>
/// 1.0-P3C (issue #28 phase 3): Data Studio's plan insights P26 to P28 - what a plan says about a document table that only a
/// studio that knows the store's configuration can say - pure evaluators over the plan, the facts beside it, the tables the
/// store declares (<see cref="MartenPlanTable" />) and, for a plain plan the studio planned itself, their row estimates the contributor
/// read (<see cref="MartenTableEstimate" />). They read no database and run no Marten LINQ terminal: what the store declares comes
/// from <c>StoreOptions</c> alone (hard rule 14), and a remedy is a <c>StoreOptions</c> line, never DDL and never run.
/// </summary>
/// <remarks>
/// <para>
/// <b>Judged against the declarations, not the database.</b> An index counts when the store declares it; an index somebody made by
/// hand counts for nothing here, because the next schema apply drops it (<c>AutoCreate.CreateOrUpdate</c> is not additive). So the
/// remedy is always a line to declare, and says so.
/// </para>
/// <para>
/// <b>Only a visible document type's table, only schema-qualified.</b> A relation matches a declared table by the schema and name the
/// plan printed (a plan run without <c>VERBOSE</c> names none, and a pasted one may not), and a hidden type has no
/// <see cref="MartenPlanTable" />, so its table is any table: never judged, never named. A relation the facts say is withheld is
/// skipped too. A plan none of this fits is listed as not judged, with no word about the store.
/// </para>
/// </remarks>
internal static partial class MartenPlanInsights
{
    /// <summary>P26.</summary>
    public static readonly PlanInsightInfo JsonFilterWithoutIndex =
        new("P26", "JSON filter on a document table with no usable index", HealthSeverity.Warning, false);

    /// <summary>P27.</summary>
    public static readonly PlanInsightInfo GinNotUsed =
        new("P27", "GIN index on data not used for a containment filter", HealthSeverity.Info, false);

    /// <summary>P28.</summary>
    public static readonly PlanInsightInfo FilteredAfterIndex =
        new("P28", "Tenant or soft-delete predicate filtered after the index", HealthSeverity.Warning, true);

    /// <summary>Every Data Studio plan insight, by code.</summary>
    public static IReadOnlyList<PlanInsightInfo> All { get; } = [JsonFilterWithoutIndex, GinNotUsed, FilteredAfterIndex];

    /// <summary>The prefix of every Marten document table's name.</summary>
    internal const string DocumentTablePrefix = "mt_doc_";

    /// <summary>Whether <paramref name="plan" /> reads anything that is named like a Marten document table.</summary>
    public static bool ReadsDocumentTables(QueryPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Nodes.Any(static x => x.RelationName?.StartsWith(DocumentTablePrefix, StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// The findings on <paramref name="plan" />, and the insights that could not be judged on it.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="facts">What the Plan page read beside it, or <see langword="null" />.</param>
    /// <param name="tables">The store's visible document tables, or <see langword="null" /> when they could not be learned.</param>
    /// <param name="estimates">The row estimates of <see cref="EstimatesWanted" />'s tables the contributor read, or <see langword="null" /> for none.</param>
    public static PlanContribution Evaluate(QueryPlan plan, PlanFacts? facts, IReadOnlyList<MartenPlanTable>? tables, IReadOnlyList<MartenTableEstimate>? estimates = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (!ReadsDocumentTables(plan))
        {
            return PlanContribution.None;
        }

        List<PlanInsightFinding> findings =
        [
            .. JsonFilters(plan, facts, tables, estimates),
            .. GinSkipped(plan, facts, tables),
            .. FilteredAfterIndexes(plan, facts, tables),
        ];

        // A plan none of whose document-table scans is a declared, visible type's is not judged. P28 on a plain plan is already
        // listed with the others that need ANALYZE, so it is not listed twice.
        bool judged = tables is not null && plan.Nodes.Any(x => TableOf(x, facts, tables) is not null);
        IReadOnlyList<PlanInsightInfo> unjudged = judged
            ? []
            : [.. All.Where(x => plan.Analyzed || !x.NeedsAnalyze)];

        return new PlanContribution(findings, unjudged);
    }

    /// <summary>
    /// P26: a sequential scan P04 would judge selective (on a plain plan with the table's row estimate - the facts' or the contributor's
    /// <paramref name="estimates" />: the planner expects it to keep a tenth or less of a table it estimates at P04's large table or
    /// more; on one without, any such scan), or an indexed scan P10 would judge to discard most of what it read, of a document
    /// table, filtering on a member of the JSON that no index the store declares serves. The remedy is the <c>StoreOptions</c> line
    /// that declares one.
    /// </summary>
    internal static IEnumerable<PlanInsightFinding> JsonFilters(
        QueryPlan plan,
        PlanFacts? facts,
        IReadOnlyList<MartenPlanTable>? tables,
        IReadOnlyList<MartenTableEstimate>? estimates = null)
    {
        List<(PlanNode Node, MartenPlanTable Table, IReadOnlyList<Unserved> Unserved, double Weight, double? PerScan, double? Estimated)> found = [];

        foreach (PlanNode node in plan.Nodes)
        {
            if (TableOf(node, facts, tables) is not { } table || node.Filter is not { Length: > 0 } filter
                || !ReadsMuch(plan, node, facts, table, estimates, out double weight, out double? perScan, out double? estimated))
            {
                continue;
            }

            List<Unserved> unserved = Unserve(table, JsonUses.Read(filter), node);

            if (unserved.Count > 0)
            {
                found.Add((node, table, unserved, weight, perScan, estimated));
            }
        }

        return found
            .OrderByDescending(static x => x.Weight)
            .ThenBy(static x => x.Node.Id)
            .Take(PlanInsights.MaxPerInsight)
            .Select(x => Finding(
                JsonFilterWithoutIndex,
                x.Node,
                x.Node.Description + " filters the " + x.Table.TypeName + " documents on " + Subjects(x.Unserved) + " in the JSON"
                + Read(plan, x.Node, x.PerScan, x.Estimated) + ", and no index or duplicated field the store declares serves it, so every document is read and parsed.",
                RemedyFor(x.Table, x.Unserved)));
    }

    /// <summary>
    /// P27: a sequential scan of a document table whose filter tests containment (<c>data @&gt; …</c>) although the type declares a
    /// GIN index on <c>data</c> (or the facts list one). Text only: why the planner may have skipped it.
    /// </summary>
    internal static IEnumerable<PlanInsightFinding> GinSkipped(QueryPlan plan, PlanFacts? facts, IReadOnlyList<MartenPlanTable>? tables)
    {
        List<(PlanNode Node, MartenPlanTable Table, JsonUse Use, string? Gin)> found = [];

        foreach (PlanNode node in plan.Nodes)
        {
            if (node.NodeType != "Seq Scan" || node.Filter is not { Length: > 0 } filter || TableOf(node, facts, tables) is not { } table)
            {
                continue;
            }

            IReadOnlyList<JsonIndexCandidate> candidates = Candidates(table);
            string? conditions = JsonIndexExpression.ConditionsOf(node);
            bool testsTenantId = table.Info.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined && JsonIndexExpression.TestsTenantId(conditions);

            foreach (JsonUse use in JsonUses.Read(filter).Where(static x => x.Kind == JsonUseKind.Containment))
            {
                JsonIndexCandidate? serving = use.Operand.Length == 0
                    ? null
                    : JsonIndexServing.Judge(candidates, use.Operand, JsonIndexUse.Containment, testsTenantId, conditions).Serving;

                if (use.Path.Count == 0)
                {
                    // The whole document: the index on data itself, never a member's.
                    if (serving is not null || FactsHaveGin(facts, node))
                    {
                        found.Add((node, table, use, serving?.Name));
                        break;
                    }
                }
                else if (serving is not null)
                {
                    found.Add((node, table, use, serving.Name));
                    break;
                }
            }
        }

        return found
            .OrderBy(static x => x.Node.Id)
            .Take(PlanInsights.MaxPerInsight)
            .Select(x =>
            {
                bool member = x.Use.Path.Count > 0;
                string expecting = x.Node.PlanRows is { } rows ? " (expecting " + Rows(rows) + " rows to match)" : string.Empty;

                return Finding(
                    GinNotUsed,
                    x.Node,
                    member
                        ? x.Node.Description + " tests containment (@>) on " + (x.Table.MemberOf(x.Use.Path) ?? string.Join('.', x.Use.Path)) + " in the " + x.Table.TypeName
                          + " documents' JSON, and the type declares a GIN index on it (" + x.Gin + "), yet Postgres read the whole table" + expecting + "."
                        : x.Node.Description + " tests containment (@>) on the " + x.Table.TypeName + " documents' JSON, and the type declares a GIN index on data"
                          + (x.Gin is { } gin ? " (" + gin + ")" : string.Empty) + ", yet Postgres read the whole table" + expecting + ".",
                    "The planner chooses a sequential scan when it expects the containment to match a large share of the table, or when the table is "
                    + "small enough that reading it costs less than the index - then nothing is wrong. Otherwise: the index declared as "
                    + (member ? "GinIndexJsonDataMember()" : "GinIndexJsonData()")
                    + " uses the jsonb_path_ops operator class, which serves @> and not the key-existence tests (?, ?|, ?&), "
                    + "so a filter that also tests those is not served by it; a containment value passed as a parameter is planned without "
                    + "knowing the value (a generic plan, P21); and the statistics may be stale or the index not yet applied (P15, and Schema › "
                    + "Apply in this studio). Planning the statement again after ANALYZE on the table shows whether the index is used.");
            });
    }

    /// <summary>
    /// P28: an index scan of a conjoined-tenant or soft-deleted document table whose <i>filter</i> - not its index condition - tests
    /// <c>tenant_id</c> or <c>mt_deleted</c>, and discarded most of what the index found (P10's threshold, judged as P10 judges it, at
    /// the bounds the per-loop counts' rounding allows): the index could not narrow by the predicate Marten adds to every query.
    /// </summary>
    internal static IEnumerable<PlanInsightFinding> FilteredAfterIndexes(QueryPlan plan, PlanFacts? facts, IReadOnlyList<MartenPlanTable>? tables)
    {
        if (!plan.Analyzed)
        {
            return [];
        }

        List<(PlanNode Node, MartenPlanTable Table, bool Tenant, bool Deleted, double Removed, double Kept, PlanInsights.PlanFilterCounts Counts)> found = [];

        foreach (PlanNode node in plan.Nodes)
        {
            if (node.NodeType is not ("Index Scan" or "Index Only Scan" or "Bitmap Heap Scan")
                || node is not { RowsRemovedByFilter: not null, Filter: { Length: > 0 } filter }
                || TableOf(node, facts, tables) is not { } table
                || PlanInsights.FilterCountsOf(node) is not { Discards: true } counts)
            {
                continue;
            }

            double removed = counts.Removed;
            double kept = counts.Kept;

            string bare = QuotedText().Replace(filter, "''");
            bool tenant = table.Info.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined && TenantIdWord().IsMatch(bare);
            bool deleted = table.Info.SoftDeleteEnabled && DeletedWord().IsMatch(bare);

            if (tenant || deleted)
            {
                found.Add((node, table, tenant, deleted, removed, kept, counts));
            }
        }

        return found
            .OrderByDescending(static x => x.Removed - x.Kept)
            .ThenBy(static x => x.Node.Id)
            .Take(PlanInsights.MaxPerInsight)
            .Select(x =>
            {
                string what = x.Tenant && x.Deleted ? "tenant_id and mt_deleted" : x.Tenant ? "tenant_id" : "mt_deleted";
                List<string> lines = [];

                if (x.Tenant)
                {
                    lines.Add(TenantLine(x.Table, x.Node));
                }

                if (x.Deleted)
                {
                    lines.Add(DeletedLine(x.Table, x.Node));
                }

                return Finding(
                    FilteredAfterIndex,
                    x.Node,
                    x.Node.Description + " returned " + PlanInsights.KeptText(x.Counts, x.Node) + " rows and threw away " + PlanInsights.RemovedText(x.Counts, x.Node) + " more with its filter, which tests "
                    + what + " - the " + (x.Tenant && x.Deleted ? "predicates" : "predicate") + " Marten adds to every query on the " + x.Table.TypeName
                    + " documents. The index found rows the filter then rejected (the filter's other tests, if it has any, are in that count too).",
                    DeclareNote + " " + string.Join(" ", lines));
            });
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The remedies. Every API named here exists at Marten 9.39.0 and 9.56.0 (MartenRegistry's DocumentMappingExpression<T>:
    // Duplicate, Index, GinIndexJsonData, IndexTenantId, StartIndexesByTenantId; Weasel's IndexDefinition.Predicate).
    // ---------------------------------------------------------------------------------------------------------------

    private const string DeclareNote =
        "Declare it in StoreOptions rather than creating it by hand: Marten's next schema apply (AutoCreate.CreateOrUpdate is not additive) "
        + "drops an index its configuration does not declare.";

    private static string RemedyFor(MartenPlanTable table, IReadOnlyList<Unserved> unserved)
    {
        List<string> lines = [];

        foreach (Unserved one in unserved.Take(3))
        {
            string line = one.Use.Kind switch
            {
                JsonUseKind.Containment when one.Use.Path.Count == 0 =>
                    "For the containment test, a GIN index on data serves @>: " + Line(table, "GinIndexJsonData()") + ".",
                JsonUseKind.Containment => MemberContainmentLine(table, one),
                JsonUseKind.KeyExists when one.Use.Path.Count == 0 =>
                    "A key-existence test (?, ?|, ?&) is not served by the GIN index Marten declares, GinIndexJsonData(), whose "
                    + "jsonb_path_ops operator class serves @> only; duplicate the member and compare its column, or test for it by containment.",
                JsonUseKind.KeyExists =>
                    "A key-existence test (?, ?|, ?&) on " + (one.Member ?? string.Join('.', one.Use.Path)) + " is served only by a GIN index with the default "
                    + "jsonb_ops operator class on exactly the expression the filter tests, and GinIndexJsonDataMember() declares a jsonb_path_ops index, "
                    + "which serves @> only: the studio has no line to offer.",
                _ when one.Verdict is { } verdict && one.Member is not null =>
                    verdict.Reason + (verdict.Suggestion is { } suggestion ? " " + suggestion : string.Empty),
                _ => MemberLine(table, one),
            };

            lines.Add(one.Note is { Length: > 0 } note ? line + " " + note : line);
        }

        return DeclareNote + " " + string.Join(" ", lines);
    }

    private static string MemberContainmentLine(MartenPlanTable table, Unserved one)
    {
        if (one.Member is { } member)
        {
            return "For the containment test on " + member + ", a GIN index on that member serves @>: "
                + Line(table, "GinIndexJsonDataMember(x => x." + member + ")") + ".";
        }

        string path = string.Join('.', one.Use.Path);

        return "The containment test is on the JSON path " + path + ", which is not exactly one member of " + table.TypeName
            + " under the store's serializer settings, so the studio cannot write the line for you: GinIndexJsonDataMember() on the member that is written as "
            + path + " declares the GIN index that serves it.";
    }

    private static string MemberLine(MartenPlanTable table, Unserved one)
    {
        string path = string.Join('.', one.Use.Path);

        if (one.Member is not { } member)
        {
            return "The JSON path " + path + " is not exactly one member of " + table.TypeName
                + " under the store's serializer settings, so the studio cannot write the line for you: duplicate or index the member that is written as "
                + path + ".";
        }

        if (one.Use.Wrapper is { } wrapper
            && (string.Equals(wrapper, "lower", StringComparison.OrdinalIgnoreCase) || string.Equals(wrapper, "upper", StringComparison.OrdinalIgnoreCase)))
        {
            string casing = string.Equals(wrapper, "lower", StringComparison.OrdinalIgnoreCase) ? "Lower" : "Upper";

            return "A computed index on " + wrapper.ToLowerInvariant() + "(" + member + ") serves this comparison: "
                + Line(table, "Index(x => x." + member + ", i => i.Casing = ComputedIndex.Casings." + casing + ")") + ".";
        }

        string call = one.Use.Operator == JsonOperator.Comparison ? "Duplicate(x => x." + member + ")" : "Index(x => x." + member + ")";

        return (one.Use.Operator == JsonOperator.Comparison
            ? "Duplicating " + member + " copies it into a column of its own, which a comparison on it can use: "
            : "A computed index on " + member + " serves this test: ") + Line(table, call) + ".";
    }

    private static string TenantLine(MartenPlanTable table, PlanNode node)
    {
        bool computed = node.IndexName is { } name && table.Indexes.Any(x => x.Computed && string.Equals(x.Name, name, StringComparison.Ordinal));

        return computed
            ? "To lead the type's computed indexes with tenant_id, so the index narrows by tenant: " + Line(table, "StartIndexesByTenantId()") + "."
            : "To index tenant_id itself: " + Line(table, "IndexTenantId()") + ".";
    }

    private static string DeletedLine(MartenPlanTable table, PlanNode node)
    {
        string? member = null;

        if (node.IndexName is { } name && table.Indexes.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal)) is { Computed: true } index)
        {
            JsonUse? first = JsonUses.Read(index.Definition).FirstOrDefault(static x => x.Kind == JsonUseKind.Member);
            member = first is null ? null : table.MemberOf(first.Path);
        }

        return member is null
            ? "To keep deleted documents out of the index, declare it partial: Index(x => x.<the member it is on>, i => i.Predicate = \"mt_deleted = false\") "
              + "on options.Schema.For<" + table.TypeName + ">()."
            : "To keep deleted documents out of the index, declare it partial: "
              + Line(table, "Index(x => x." + member + ", i => i.Predicate = \"mt_deleted = false\")") + ".";
    }

    private static string Line(MartenPlanTable table, string call) =>
        "options.Schema.For<" + table.TypeName + ">()." + call + ";";

    // ---------------------------------------------------------------------------------------------------------------
    // Judging.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>One JSON use of a filter that no declared index serves, the member it maps to, and a note on an index that nearly does.</summary>
    internal sealed record Unserved(JsonUse Use, string? Member)
    {
        /// <summary>A sentence on a declared index that does not serve the use, or <see langword="null" />.</summary>
        public string? Note { get; init; }

        /// <summary>The index advisor's verdict, for a pattern and for a duplicated member read from the JSON - the uses whose remedy it words - or <see langword="null" />.</summary>
        public IndexVerdict? Verdict { get; init; }
    }

    private static List<Unserved> Unserve(MartenPlanTable table, IReadOnlyList<JsonUse> uses, PlanNode node)
    {
        List<Unserved> unserved = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        IReadOnlyList<JsonIndexCandidate> candidates = Candidates(table);
        string? conditions = JsonIndexExpression.ConditionsOf(node);
        bool testsTenantId = table.Info.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined && JsonIndexExpression.TestsTenantId(conditions);

        foreach (JsonUse use in uses)
        {
            // A use whose operand the studio could not read is not judged, and no index serves a not-equal or NOT LIKE test, so no line helps.
            if (use.Operand.Length == 0
                || use.IndexUse is JsonIndexUse.NotEqual or JsonIndexUse.Negated
                || !seen.Add(use.Kind + "\u001f" + use.Operand + "\u001f" + use.IndexUse))
            {
                continue;
            }

            JsonServing judged = JsonIndexServing.Judge(candidates, use.Operand, use.IndexUse, testsTenantId, conditions);

            if (judged.Serving is not null)
            {
                continue;
            }

            IndexVerdict? verdict = null;
            bool pattern = use.IndexUse is JsonIndexUse.Prefix or JsonIndexUse.Pattern or JsonIndexUse.UnknownPattern;
            bool duplicated = use.IndexUse is not (JsonIndexUse.Containment or JsonIndexUse.KeyExists) && use.Path.Count > 0 && table.Info.FindDuplicated(use.Path) is not null;
            string? member = use.Path.Count > 0 ? table.MemberOf(use.Path) : null;

            if (pattern || duplicated)
            {
                verdict = IndexAdvisor.EvaluateOperand(
                    table.Info,
                    table.AdvisorIndexes,
                    new JsonOperand(string.Join('.', use.Path), use.Path, use.OperandText, use.IndexUse, use.Wrapper) { Member = member },
                    conditions,
                    testsTenantId);
            }

            unserved.Add(new Unserved(use, member) { Note = NoteFor(table, use, judged), Verdict = verdict });
        }

        return unserved;
    }

    private static List<JsonIndexCandidate> Candidates(MartenPlanTable table) =>
        [.. table.Indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, x.Predicate))];

    private static string? NoteFor(MartenPlanTable table, JsonUse use, JsonServing judged)
    {
        if (judged.PartialOnly is { } partial)
        {
            return "The store declares " + partial.Name + " on this expression, partial (WHERE " + partial.Predicate
                + "), and this scan's conditions do not include that predicate, so it cannot be used here.";
        }

        if (use.Path.Count > 0 && table.Indexes.FirstOrDefault(x => JsonIndexExpression.MentionsPath(x.Definition, use.Path)) is { } near)
        {
            return "The store declares " + near.Name + " (" + string.Join(", ", JsonIndexExpression.Keys(near.Definition))
                + "), which does not serve this filter: an index serves a filter on exactly the expression it starts with.";
        }

        return null;
    }

    /// <summary>
    /// The declared, visible document table <paramref name="node" /> scans - by the schema and name the plan printed - or
    /// <see langword="null" />: not a scan, no schema, not a declared type's table, or a relation the facts say is withheld.
    /// </summary>
    internal static MartenPlanTable? TableOf(PlanNode node, PlanFacts? facts, IReadOnlyList<MartenPlanTable>? tables)
    {
        if (tables is null || node.Schema is not { Length: > 0 } schema || node.RelationName is not { Length: > 0 } name
            || !name.StartsWith(DocumentTablePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        if (facts?.Find(schema, name) is { State: PlanRelationState.Withheld })
        {
            return null;
        }

        return tables.FirstOrDefault(x => string.Equals(x.Schema, schema, StringComparison.Ordinal) && string.Equals(x.Table, name, StringComparison.Ordinal));
    }

    private static bool FactsHaveGin(PlanFacts? facts, PlanNode node) =>
        facts?.Find(node.Schema, node.RelationName) is { State: PlanRelationState.Read } relation
        && relation.Indexes.Any(static x => string.Equals(x.AccessMethod, "gin", StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.LeadingColumn, "data", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The document tables whose row estimate P26 would use and nothing else supplies: the distinct tables of a plain plan's sequential
    /// scans that filter on JSON no declared index serves and that the facts do not cover - at most
    /// <see cref="PlanTableEstimateQueries.MaxTables" />, in plan order. Empty for an analyzed plan, which judges by what it read, and
    /// where <paramref name="tables" /> is <see langword="null" />.
    /// </summary>
    internal static IReadOnlyList<MartenPlanTable> EstimatesWanted(QueryPlan plan, PlanFacts? facts, IReadOnlyList<MartenPlanTable>? tables)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Analyzed || tables is null)
        {
            return [];
        }

        List<MartenPlanTable> wanted = [];

        foreach (PlanNode node in plan.Nodes)
        {
            if (wanted.Count >= PlanTableEstimateQueries.MaxTables)
            {
                break;
            }

            if (node.NodeType == "Seq Scan"
                && TableOf(node, facts, tables) is { } table
                && node.Filter is { Length: > 0 } filter
                && facts?.Of(node) is null
                && !wanted.Contains(table)
                && Unserve(table, JsonUses.Read(filter), node).Count > 0)
            {
                wanted.Add(table);
            }
        }

        return wanted;
    }

    /// <summary>
    /// Whether a scan of a document table is one to judge, and how much it read and threw away. A sequential scan is judged as P04
    /// judges one: under <c>ANALYZE</c>, by what it read and kept (the per-loop counts at the bounds their rounding allows). On a
    /// plain plan it is judged by the planner's estimate for the scan against the table's own (<c>reltuples</c>: the Query › Plan page's
    /// facts hold it, and for the other plans the studio planned itself the contributor reads it, <paramref name="estimates" />) where that
    /// is known: a small table, or a scan expected to keep most of it, is not reported. Where it is not known - a pasted plan, or the table
    /// was never analyzed - the scan is reported as it always was, so no surface loses its advice, and the message says it had no estimate. An index scan
    /// is judged, under <c>ANALYZE</c>, as P10 judges one.
    /// </summary>
    private static bool ReadsMuch(
        QueryPlan plan,
        PlanNode node,
        PlanFacts? facts,
        MartenPlanTable table,
        IReadOnlyList<MartenTableEstimate>? estimates,
        out double weight,
        out double? perScan,
        out double? estimated)
    {
        weight = 0;
        perScan = null;
        estimated = null;

        if (node.NodeType == "Seq Scan")
        {
            if (plan.Analyzed)
            {
                if (PlanInsights.FilterCountsOf(node) is not { Selective: true } counts)
                {
                    return false;
                }

                weight = counts.Removed;
                return true;
            }

            // The estimate: the Plan page's facts where they cover the scan, and only where they do not, the one the contributor read.
            estimated = facts?.Of(node) is { } covered
                ? covered.EstimatedRows
                : estimates?.FirstOrDefault(x => string.Equals(x.Schema, table.Schema, StringComparison.Ordinal)
                    && string.Equals(x.Table, table.Table, StringComparison.Ordinal))?.Rows;

            if (estimated is { } known && node.PlanRows is { } expected)
            {
                // A parallel-aware scan's rows are per process (cost_seqscan divides them by the parallel divisor, at most the workers
                // and the leader): scale them by the processes the nearest Gather plans, an upper bound on that divisor.
                double scaled = node.ParallelAware ? expected * ProcessesAbove(plan, node) : expected;
                perScan = scaled;

                if (known < PlanInsights.LargeScanRows || scaled > known * PlanInsights.SelectiveShare)
                {
                    return false;
                }

                weight = known - scaled;
                return true;
            }

            estimated = null;

            weight = node.RowsRemovedByFilter is { } removed ? removed * (node.ActualLoops ?? 1) : node.PlanRows ?? 0;
            return true;
        }

        if (plan.Analyzed
            && node.NodeType is "Index Scan" or "Index Only Scan" or "Bitmap Heap Scan"
            && node.RowsRemovedByFilter is not null
            && PlanInsights.FilterCountsOf(node) is { Discards: true } discards)
        {
            weight = discards.Removed;
            return true;
        }

        return false;
    }

    /// <summary>The processes the nearest <c>Gather</c> or <c>Gather Merge</c> above <paramref name="target" /> plans - its workers and the leader - or 1 for none.</summary>
    private static double ProcessesAbove(QueryPlan plan, PlanNode target)
    {
        return Walk(plan.Root, 1) ?? 1;

        double? Walk(PlanNode node, double processes)
        {
            if (ReferenceEquals(node, target))
            {
                return processes;
            }

            double next = node.NodeType is "Gather" or "Gather Merge" ? (node.WorkersPlanned ?? 0) + 1 : processes;

            foreach (PlanNode child in node.Children)
            {
                if (Walk(child, next) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// P26's parenthesis: under <c>ANALYZE</c> what the scan read and kept; on a plain plan what it was judged by - the planner's rows
    /// against the table's estimate - or that there was no estimate to judge it by.
    /// </summary>
    private static string Read(QueryPlan plan, PlanNode node, double? perScan, double? estimated)
    {
        if (plan.Analyzed)
        {
            return PlanInsights.FilterCountsOf(node) is { } counts
                ? " (it read " + PlanInsights.ReadText(counts, node) + " rows to keep " + PlanInsights.KeptText(counts, node) + ")"
                : string.Empty;
        }

        if (node.NodeType != "Seq Scan")
        {
            return string.Empty;
        }

        return perScan is { } expected && estimated is { } rows
            ? " (the planner expects " + Rows(expected) + " of the table's ~" + Rows(rows) + " rows to match)"
            : " (the studio has no row estimate for this table here, so it cannot tell whether the table is small enough that reading it whole is the right plan)";
    }

    private static string Subjects(IReadOnlyList<Unserved> unserved)
    {
        string[] all =
        [
            .. unserved.Select(static x => x.Use.Kind switch
            {
                JsonUseKind.Containment => "a containment test (@>)" + OnMember(x),
                JsonUseKind.KeyExists => "a key-existence test (?)" + OnMember(x),
                _ => x.Member ?? string.Join('.', x.Use.Path),
            }).Distinct(StringComparer.Ordinal),
        ];

        return string.Join(", ", all.Take(3)) + (all.Length > 3 ? " and " + (all.Length - 3).ToString(CultureInfo.InvariantCulture) + " more" : string.Empty);
    }

    private static string OnMember(Unserved one) =>
        one.Use.Path.Count > 0 ? " on " + (one.Member ?? string.Join('.', one.Use.Path)) : string.Empty;

    private static string Rows(double rows) => Math.Round(rows).ToString("N0", CultureInfo.InvariantCulture);

    private static PlanInsightFinding Finding(PlanInsightInfo insight, PlanNode node, string message, string remedy) =>
        new(insight, node.Id, node.Description, message, remedy);

    /// <summary>The column <c>tenant_id</c>, as a word.</summary>
    [GeneratedRegex("(?<![A-Za-z0-9_])tenant_id(?![A-Za-z0-9_])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TenantIdWord();

    /// <summary>The column <c>mt_deleted</c>, as a word.</summary>
    [GeneratedRegex("(?<![A-Za-z0-9_])mt_deleted(?![A-Za-z0-9_])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DeletedWord();

    /// <summary>A string literal.</summary>
    [GeneratedRegex("'(?:[^']|'')*'", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex QuotedText();
}

/// <summary>What a filter does with the JSON of a document.</summary>
internal enum JsonUseKind
{
    /// <summary>It reads a member: <c>data -&gt;&gt; 'Color'</c>, <c>data -&gt; 'A' -&gt;&gt; 'B'</c> or <c>data #&gt;&gt; '{A,B}'</c>.</summary>
    Member,

    /// <summary>It tests containment: <c>data @&gt; …</c>.</summary>
    Containment,

    /// <summary>It tests that a key exists: <c>data ? 'Color'</c>.</summary>
    KeyExists,
}

/// <summary>What a filter does with the member it reads.</summary>
internal enum JsonOperator
{
    /// <summary>An equality or a range: <c>=</c>, <c>&lt;</c>, <c>&gt;=</c>, <c>= ANY</c>.</summary>
    Comparison,

    /// <summary>A pattern match: <c>LIKE</c>, <c>ILIKE</c>, a regular expression.</summary>
    Pattern,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>One use of a document's JSON in a filter.</summary>
/// <param name="Kind">What it does.</param>
/// <param name="Path">The JSON keys of a <see cref="JsonUseKind.Member" />, outermost first; empty otherwise.</param>
/// <param name="Operator">What it does with the member.</param>
internal sealed record JsonUse(JsonUseKind Kind, IReadOnlyList<string> Path, JsonOperator Operator)
{
    /// <summary>
    /// The expression the filter tests, normalised (<see cref="JsonIndexExpression.Normalize" />): the member chain with the function, casts
    /// and parentheses around it - <c>data-&gt;&gt;'Email'</c>, <c>lowerdata-&gt;&gt;'Email'</c> - or <c>data</c> for the whole document.
    /// </summary>
    public string Operand { get; init; } = string.Empty;

    /// <summary>The one function the operand is wrapped in (<c>lower</c>), lower-cased and without its schema; <see langword="null" /> for none or several.</summary>
    public string? Wrapper { get; init; }

    /// <summary>The operand as the condition wrote it (<c>lower((d.data -&gt;&gt; 'Email'::text))</c>), or <c>data</c> for the whole document.</summary>
    public string OperandText { get; init; } = string.Empty;

    /// <summary>What the filter does with the operand, as the index judge tells uses apart.</summary>
    public JsonIndexUse IndexUse { get; init; } = JsonIndexUse.Other;
}

/// <summary>
/// Reads the uses of <c>data</c> out of a plan's deparsed condition - a bounded scan with timeouts, returning the JSON keys only. A key
/// that is a placeholder (<c>data -&gt;&gt; $1</c>) names nothing and is left out, as the Statements advisor leaves it.
/// </summary>
internal static partial class JsonUses
{
    /// <summary>The most uses read from one condition.</summary>
    private const int MaxUses = 32;

    /// <summary>
    /// The longest condition read at all: a plan's JSON is bounded, a node's filter inside it is not, and any visitor may paste a plan. A
    /// condition past it is not judged (its plan still draws).
    /// </summary>
    internal const int MaxConditionCharacters = 1_000_000;

    /// <summary>How much text after a member is read to tell what tests it: casts, then an operator and the first token after it.</summary>
    private const int OperatorWindow = 256;

    /// <summary>The uses in <paramref name="condition" />, in order of appearance.</summary>
    public static IReadOnlyList<JsonUse> Read(string condition)
    {
        ArgumentNullException.ThrowIfNull(condition);

        if (condition.Length > MaxConditionCharacters)
        {
            return [];
        }

        // Postgres parenthesises every operator it deparses; none of the shapes below needs them.
        string flat = condition.Replace('(', ' ').Replace(')', ' ');
        List<(int Index, JsonUse Use)> uses = [];

        try
        {
            // Each loop stops at MaxUses of its own kind, as they are read: the first MaxUses of all four, in order of appearance, are among them.
            int read = 0;

            foreach (Match match in Chain().Matches(flat))
            {
                List<string> path = [];
                bool placeholder = false;

                foreach (Match step in Step().Matches(match.Groups["chain"].Value))
                {
                    string key = step.Groups["key"].Value;

                    if (key.StartsWith('$'))
                    {
                        placeholder = true;
                        break;
                    }

                    path.Add(key[1..^1].Replace("''", "'", StringComparison.Ordinal));
                }

                if (!placeholder && path.Count > 0)
                {
                    uses.Add((match.Index, MemberUse(condition, flat, match, path)));

                    if (++read >= MaxUses)
                    {
                        break;
                    }
                }
            }

            read = 0;

            foreach (Match match in PathOperator().Matches(flat))
            {
                if (!match.Groups["path"].Success)
                {
                    continue;
                }

                string[] path = match.Groups["path"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

                if (path.Length > 0)
                {
                    uses.Add((match.Index, MemberUse(condition, flat, match, path)));

                    if (++read >= MaxUses)
                    {
                        break;
                    }
                }
            }

            read = 0;

            foreach (Match match in Containment().Matches(flat))
            {
                uses.Add((match.Index, new JsonUse(JsonUseKind.Containment, [], JsonOperator.Other) { Operand = WholeDocument, OperandText = WholeDocument, IndexUse = JsonIndexUse.Containment }));

                if (++read >= MaxUses)
                {
                    break;
                }
            }

            read = 0;

            foreach (Match match in KeyExists().Matches(flat))
            {
                uses.Add((match.Index, new JsonUse(JsonUseKind.KeyExists, [], JsonOperator.Other) { Operand = WholeDocument, OperandText = WholeDocument, IndexUse = JsonIndexUse.KeyExists }));

                if (++read >= MaxUses)
                {
                    break;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // A condition no pattern could be read through in its time (a busy server, or a hostile one) is judged by the uses read before it: what is not read is left out.
        }

        return [.. uses.OrderBy(static x => x.Index).Select(static x => x.Use).Take(MaxUses)];
    }

    private const string WholeDocument = "data";

    /// <summary>A member chain, what it is wrapped in, and what tests it: a comparison, a pattern, containment or key existence.</summary>
    private static JsonUse MemberUse(string condition, string flat, Match match, IReadOnlyList<string> path)
    {
        // The parentheses are spaces in flat, never moved: a span of flat is the same span of condition.
        (string operand, string? wrapper, string text) = JsonIndexExpression.OperandAround(condition, match.Index, match.Index + match.Length);
        // What tests the member is read through a window after it, never a copy of the rest of the condition: a copy per match is quadratic.
        int after = match.Index + match.Length;
        int length = Math.Min(OperatorWindow, flat.Length - after);
        (JsonUseKind kind, JsonOperator op) = Following(flat, after, length);

        return new JsonUse(kind, path, op) { Operand = operand, Wrapper = wrapper, OperandText = text, IndexUse = IndexUseOf(flat.AsSpan(after, length)) };
    }

    /// <summary>The operators a filter tests a member with, longest first, so that <c>~~*</c> is read before <c>~~</c> and <c>&lt;=</c> before <c>&lt;</c>.</summary>
    private static readonly string[] Operators =
    [
        "!~~*", "!~~", "~~*", "!~*", "~~", "!~", "~*", "<>", "!=", "<=", ">=", "@>", "?|", "?&", "=", "<", ">", "~", "?",
    ];

    /// <summary>What the text after a member does with it - the operator, and for a pattern the first token after it - in <see cref="JsonIndexUse" />'s terms.</summary>
    /// <param name="tail">The window of the condition after the member's chain, its parentheses spaces.</param>
    private static JsonIndexUse IndexUseOf(ReadOnlySpan<char> tail)
    {
        int i = 0;

        foreach (ValueMatch casts in Casts().EnumerateMatches(tail))
        {
            i = casts.Length;
            break;
        }

        while (i < tail.Length && char.IsWhiteSpace(tail[i]))
        {
            i++;
        }

        string? op = null;

        foreach (string candidate in Operators)
        {
            if (tail[i..].StartsWith(candidate, StringComparison.Ordinal))
            {
                op = candidate;
                break;
            }
        }

        if (op is null)
        {
            return JsonIndexUse.Other;
        }

        i += op.Length;

        while (i < tail.Length && (char.IsWhiteSpace(tail[i]) || tail[i] == '('))
        {
            i++;
        }

        bool parameter = i < tail.Length && tail[i] == '$';
        char? first = null;

        if (i < tail.Length && tail[i] == '\'')
        {
            first = i + 1 < tail.Length ? tail[i + 1] : null;

            // An empty literal ('') has no first character.
            if (first == '\'' && (i + 2 >= tail.Length || tail[i + 2] != '\''))
            {
                first = null;
            }
        }

        bool literal = i < tail.Length && tail[i] == '\'';

        return op switch
        {
            "=" => JsonIndexUse.Equality,
            "<" or ">" or "<=" or ">=" => JsonIndexUse.Range,
            "<>" or "!=" => JsonIndexUse.NotEqual,
            "~~" => parameter ? JsonIndexUse.UnknownPattern : literal && first is not ('%' or '_') ? JsonIndexUse.Prefix : JsonIndexUse.Pattern,
            "~~*" or "~*" => JsonIndexUse.Pattern,
            "~" => literal && first == '^' ? JsonIndexUse.Prefix : JsonIndexUse.Pattern,
            "!~~" or "!~~*" or "!~" or "!~*" => JsonIndexUse.Negated,
            "@>" => JsonIndexUse.Containment,
            _ => JsonIndexUse.KeyExists,
        };
    }

    private static (JsonUseKind Kind, JsonOperator Operator) Following(string text, int start, int length)
    {
        // The window is the whole input as far as ^ goes.
        Match match = FollowingTest().Match(text, start, length);

        if (!match.Success)
        {
            return (JsonUseKind.Member, JsonOperator.Other);
        }

        if (match.Groups["contains"].Success)
        {
            return (JsonUseKind.Containment, JsonOperator.Other);
        }

        if (match.Groups["exists"].Success)
        {
            return (JsonUseKind.KeyExists, JsonOperator.Other);
        }

        return (JsonUseKind.Member, match.Groups["pattern"].Success ? JsonOperator.Pattern : JsonOperator.Comparison);
    }

    /// <summary><c>data -&gt; 'A' -&gt;&gt; 'B'</c>, a key a literal or a placeholder, optionally qualified by an alias.</summary>
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data(?<chain>(?:\s*->>?\s*(?:'(?:[^']|'')*'|\$[0-9]+)(?:\s*::\s*[a-z]+)?)+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Chain();

    /// <summary>One step of a <see cref="Chain" />.</summary>
    [GeneratedRegex(@"->>?\s*(?<key>'(?:[^']|'')*'|\$[0-9]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Step();

    /// <summary><c>data #&gt;&gt; '{A,B}'</c>.</summary>
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data\s*#>>?\s*(?:'\{(?<path>[^}']*)\}'|\$[0-9]+)(?:\s*::\s*[a-z]+)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex PathOperator();

    /// <summary><c>data @&gt;</c>.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data\s*@>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Containment();

    /// <summary><c>data ?</c>, <c>data ?|</c> and <c>data ?&amp;</c>.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9_$])(?:[A-Za-z_][A-Za-z0-9_]*\.)?data\s*\?[|&]?\s*(?=[A-Za-z'$])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex KeyExists();

    /// <summary>The casts after a member, before the operator that tests it.</summary>
    [GeneratedRegex(@"^\s*(?:::\s*[A-Za-z_][A-Za-z0-9_]*(?:\s+varying)?\s*)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Casts();

    /// <summary>What follows a member: casts, then the operator that tests it.</summary>
    [GeneratedRegex(
        @"^\s*(?:::\s*[A-Za-z_][A-Za-z0-9_]*(?:\s+varying)?\s*)*(?:(?<pattern>!?~~\*?|!?~\*?)|(?<compare>=|<>|!=|<=|>=|<|>)|(?<contains>@>)|(?<exists>\?[|&]?(?=\s*[A-Za-z'$])))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex FollowingTest();
}
