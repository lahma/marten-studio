using System.Linq.Expressions;
using System.Reflection;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Services.Query;
using DataStudio.Database.Services.Query;

namespace DataStudio.Marten.Services.Query;

/// <summary>
/// The index the LINQ a visitor typed needs: the members it filters and orders on, put to the existing
/// <see cref="IndexAdvisor" />, and set beside what <c>EXPLAIN</c> says Postgres would actually do.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two halves, on purpose.</b> The advisor reads index definitions against the members the predicate names, and
/// answers with the <c>StoreOptions</c> line that would declare the index - <c>Duplicate(x =&gt; x.Customer.Name)</c>
/// - because that is something the host can act on, and an index created by hand is dropped by the next
/// <c>CreateOrUpdate</c> (hard rule 14). The plan is the other half: the scans Postgres chose for this statement
/// with these statistics, which can disagree with the advice for good reasons (a small table, a predicate that
/// matches most rows), and the panel says so when they do.
/// </para>
/// <para>
/// Only members read from the document itself are advised on. A condition inside <c>Any(…)</c> reads an element of
/// a JSON array, by containment or by a JSON path depending on the condition, which the studio leaves to the plan.
/// </para>
/// <para>
/// <b>The expression Marten's statement compares.</b> Each verdict judges the expression Marten writes into its SQL for the member
/// (<see cref="MartenIndexDdl.Computed" />'s locator: the JSON text, a cast for a number, the column for a duplicated member), inside
/// <c>lower()</c>, <c>upper()</c> or <c>trim()</c> when the LINQ calls the matching string method - because an index serves a filter on exactly
/// the expression it starts with.
/// </para>
/// </remarks>
internal static class LinqIndexAdvisor
{
    /// <summary>The most scans read out of one plan.</summary>
    internal const int MaxScans = ExplainPlanScans.MaxScans;

    /// <summary>The advice for a composed query.</summary>
    /// <param name="composed">The expression JasperFx composed, already through the guard.</param>
    /// <param name="source">The expression it was composed onto - where the walk stops.</param>
    /// <param name="idMember">The document's id member, which is the primary key rather than a JSON path.</param>
    /// <param name="table">The document table, reconciled with its physical columns.</param>
    /// <param name="indexes">What <c>pg_indexes</c> says the table has.</param>
    /// <param name="jsonName">A member name as the serializer writes it into the JSON.</param>
    /// <param name="planJson">The plan, when one was fetched.</param>
    /// <param name="mapping">
    /// The document type, for X2's what-if: each verdict whose line declares an index on a member offers the one Marten would
    /// create (<see cref="MartenIndexDdl" />). <see langword="null" /> offers none.
    /// </param>
    /// <param name="tenantSelected">Whether a tenant is selected, so Marten's statement tests <c>tenant_id</c>; with none the studio adds <c>AnyTenant()</c> and it does not.</param>
    public static LinqIndexAdvice Build(
        Expression composed,
        Expression source,
        MemberInfo? idMember,
        DocumentTableInfo table,
        IReadOnlyList<StoreIndex> indexes,
        Func<string, string> jsonName,
        string? planJson,
        global::Marten.Schema.IDocumentType? mapping = null,
        bool tenantSelected = false)
    {
        ArgumentNullException.ThrowIfNull(composed);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(jsonName);

        Collector collector = Collect(composed, source, idMember, jsonName);
        bool conjoined = table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined;
        bool testsTenantId = conjoined && tenantSelected;

        List<LinqIndexVerdict> verdicts = [];
        List<HypotheticalIndex> whatIf = [];
        var worst = IndexVerdictLevel.Green;

        foreach (Term term in collector.Terms)
        {
            IndexVerdict verdict = Judge(term);
            verdicts.Add(new LinqIndexVerdict(term.Subject, verdict));
            worst = verdict.Level > worst ? verdict.Level : worst;
            Offer(term.Subject, verdict, term.Chain);
        }

        foreach ((string subject, DocumentColumn sort, List<MemberInfo>? chain) in collector.Sorts)
        {
            IndexVerdict verdict = IndexAdvisor.EvaluateSort(table, indexes, sort, testsTenantId);
            verdicts.Add(new LinqIndexVerdict("order by " + subject, verdict));
            worst = verdict.Level > worst ? verdict.Level : worst;
            Offer("order by " + subject, verdict, chain);
        }

        IReadOnlyList<LinqPlanScan> scans = planJson is null ? [] : ReadScans(planJson);

        return new LinqIndexAdvice(worst, verdicts, scans, Note(worst, verdicts.Count, scans, table.Table)) { WhatIf = whatIf };

        IndexVerdict Judge(Term term)
        {
            switch (term.Kind)
            {
                case TermKind.Id:
                    return IndexAdvisor.Evaluate(table, indexes, new DocumentPredicate.IdEquals(string.Empty));

                case TermKind.Containment:
                    // Marten writes d.data @> … for a collection's Contains(value): the whole document's GIN index.
                    return IndexAdvisor.EvaluateOperand(table, indexes, new JsonOperand(term.Subject, [], "data", JsonIndexUse.Containment, null), null, testsTenantId);

                case TermKind.Elements:
                    return new IndexVerdict(
                        IndexVerdictLevel.Amber,
                        "Marten tests the elements of " + term.Subject + " by containment or by a JSON path, on data or on the member itself depending on the "
                        + "condition, which the studio does not judge here: the plan below shows whether an index served it.",
                        null);

                default:
                    return Operand(term) is { } operand
                        ? IndexAdvisor.EvaluateOperand(table, indexes, operand, null, testsTenantId)
                        : new IndexVerdict(
                            IndexVerdictLevel.Amber,
                            "The studio cannot tell which expression Marten's statement compares for " + term.Subject
                            + ", so it cannot say whether an index serves it: the plan below shows what Postgres chose.",
                            null);
            }
        }

        // The expression Marten's statement compares for a member: its own locator (a cast for a number, the column for a duplicated member),
        // inside the string function the LINQ calls.
        JsonOperand? Operand(Term term)
        {
            if (mapping is null || term.Chain is null || term.Wrapper == "?"
                || MartenIndexDdl.Computed(mapping, term.Chain) is not { } definition
                || JsonIndexExpression.LeadingKey(definition, conjoined) is not { } key)
            {
                return null;
            }

            string[] path = [.. term.Chain.Select(x => jsonName(x.Name))];
            string expression = term.Wrapper is { } wrapper ? wrapper + "(" + key + ")" : key;
            DuplicatedColumnInfo? duplicated = table.FindDuplicated(path);
            string? column = duplicated is not null && JsonIndexExpression.Normalize(key) == JsonIndexExpression.Normalize(duplicated.ColumnName)
                ? duplicated.ColumnName
                : null;

            return new JsonOperand(term.Subject, path, expression, term.Use, term.Wrapper) { Column = column, Member = term.Subject };
        }

        void Offer(string subject, IndexVerdict verdict, List<MemberInfo>? chain)
        {
            // A line that configures the index (", i =>") declares one other than the one MartenIndexDdl.Computed imagines.
            if (mapping is null || chain is null || verdict.Level == IndexVerdictLevel.Green || verdict.Suggestion is not { } line
                || !(line.Contains(".Duplicate(", StringComparison.Ordinal) || line.Contains(".Index(", StringComparison.Ordinal))
                || line.Contains(", i =>", StringComparison.Ordinal)
                || MartenIndexDdl.Computed(mapping, chain) is not { } definition
                || whatIf.Any(x => string.Equals(x.Definition, definition, StringComparison.Ordinal)))
            {
                return;
            }

            whatIf.Add(MartenIndexDdl.Index(subject, definition, line, table, line.Contains(".Duplicate(", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// X2, on the server: the index Marten would create on every member <paramref name="composed" /> filters or orders on, by the
    /// verdict's subject - what a what-if may imagine for this query, whatever the panel was sent. Pure; no connection.
    /// </summary>
    public static IReadOnlyList<HypotheticalIndex> Hypothetical(
        Expression composed,
        Expression source,
        MemberInfo? idMember,
        DocumentTableInfo table,
        global::Marten.Schema.IDocumentType mapping,
        Func<string, string> jsonName)
    {
        ArgumentNullException.ThrowIfNull(composed);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(jsonName);

        Collector collector = Collect(composed, source, idMember, jsonName);
        List<HypotheticalIndex> offered = [];

        foreach ((string subject, List<MemberInfo>? chain) in collector.Terms.Select(static x => (x.Subject, x.Chain))
                     .Concat(collector.Sorts.Select(static x => ("order by " + x.Subject, x.Chain))))
        {
            if (chain is not null && MartenIndexDdl.Computed(mapping, chain) is { } definition)
            {
                offered.Add(MartenIndexDdl.Index(subject, definition, subject, table, duplicate: false));
            }
        }

        return offered;
    }

    private static Collector Collect(Expression composed, Expression source, MemberInfo? idMember, Func<string, string> jsonName)
    {
        var collector = new Collector(idMember, jsonName);
        Expression node = composed;

        while (!ReferenceEquals(node, source) && node is MethodCallExpression call && call.Arguments.Count == 2)
        {
            if (call.Arguments[1] is UnaryExpression { Operand: LambdaExpression lambda } && lambda.Parameters.Count == 1)
            {
                if (call.Method.Name == nameof(Queryable.Where))
                {
                    collector.Predicate(lambda);
                }
                else
                {
                    collector.Ordering(lambda);
                }
            }

            node = call.Arguments[0];
        }

        return collector;
    }

    /// <summary>The scans in an <c>EXPLAIN (FORMAT JSON)</c> plan, outermost first - read by the shared <see cref="ExplainPlanScans" />.</summary>
    internal static IReadOnlyList<LinqPlanScan> ReadScans(string planJson) =>
        [.. ExplainPlanScans.Read(planJson).Select(static x => new LinqPlanScan(x.NodeType, x.Relation, x.Index))];

    private static string? Note(IndexVerdictLevel worst, int verdicts, IReadOnlyList<LinqPlanScan> scans, string table)
    {
        if (scans.Count == 0 || verdicts == 0)
        {
            return null;
        }

        bool sequential = scans.Any(x => x.NodeType == "Seq Scan" && string.Equals(x.Relation, table, StringComparison.Ordinal));
        bool indexed = scans.Any(x => x.Index is not null);

        if (worst == IndexVerdictLevel.Green && sequential)
        {
            return "An index can serve this predicate, and Postgres still plans to read the whole table - usual for a " +
                   "small table, or a predicate that matches most of its rows.";
        }

        if (worst == IndexVerdictLevel.Red && sequential)
        {
            return "Postgres plans to read the whole table, as the advice says it must.";
        }

        if (worst == IndexVerdictLevel.Red && indexed)
        {
            return "Postgres found an index for part of this, which the advice above does not cover.";
        }

        return null;
    }

    private enum TermKind
    {
        /// <summary>The document's id: the primary key.</summary>
        Id,

        /// <summary>A member Marten compares as an expression of its own.</summary>
        Member,

        /// <summary>A collection's <c>Contains(value)</c>: containment on <c>data</c>.</summary>
        Containment,

        /// <summary>Any other test on a collection's elements, which the studio leaves to the plan.</summary>
        Elements,
    }

    /// <summary>One thing a guarded predicate tests.</summary>
    private sealed record Term(string Subject, TermKind Kind, List<MemberInfo>? Chain, JsonIndexUse Use, string? Wrapper);

    /// <summary>A member chain with the string function wrapped around it.</summary>
    /// <param name="Members">The members, outermost first.</param>
    /// <param name="Wrapper"><c>lower</c>, <c>upper</c> or <c>trim</c>; <c>?</c> for any other function; <see langword="null" /> for none.</param>
    /// <param name="Compared">Whether it was read through <c>string.Compare</c>.</param>
    private sealed record LinqChain(List<MemberInfo> Members, string? Wrapper, bool Compared);

    /// <summary>Reads the members a guarded predicate filters on and a guarded ordering orders by.</summary>
    private sealed class Collector(MemberInfo? idMember, Func<string, string> jsonName)
    {
        public List<Term> Terms { get; } = [];

        public List<(string Subject, DocumentColumn Sort, List<MemberInfo>? Chain)> Sorts { get; } = [];

        private readonly HashSet<string> seen = new(StringComparer.Ordinal);

        public void Predicate(LambdaExpression lambda) => Visit(lambda.Body, lambda.Parameters[0]);

        public void Ordering(LambdaExpression lambda)
        {
            if (Chain(lambda.Body, lambda.Parameters[0])?.Members is not { } chain)
            {
                return;
            }

            if (IsId(chain))
            {
                Sorts.Add(("id", DocumentColumn.ById, null));
                return;
            }

            Sorts.Add((Dotted(chain), new DocumentColumn.JsonPath([.. chain.Select(x => jsonName(x.Name))]), chain));
        }

        private void Visit(Expression expression, ParameterExpression document)
        {
            switch (expression)
            {
                case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
                    Visit(logical.Left, document);
                    Visit(logical.Right, document);
                    break;

                case UnaryExpression { NodeType: ExpressionType.Not } negation:
                    Visit(negation.Operand, document);
                    break;

                case BinaryExpression comparison when Operator(comparison.NodeType) is { } op:
                    if ((Chain(comparison.Left, document) ?? Chain(comparison.Right, document)) is { } chain)
                    {
                        Add(chain, op switch
                        {
                            _ when chain.Compared => JsonIndexUse.Range,
                            ComparisonOperator.Equal => JsonIndexUse.Equality,
                            ComparisonOperator.NotEqual => JsonIndexUse.NotEqual,
                            _ => JsonIndexUse.Range,
                        });
                    }

                    break;

                case MethodCallExpression { Object: { } receiver } call
                    when call.Method.DeclaringType == typeof(string)
                         && call.Method.Name is nameof(string.StartsWith) or nameof(string.EndsWith) or nameof(string.Contains):
                    if (Chain(receiver, document) is { } like)
                    {
                        Add(like, call.Method.Name == nameof(string.StartsWith) && !IgnoresCase(call) ? JsonIndexUse.Prefix : JsonIndexUse.Pattern);
                    }

                    break;

                // `Status in ("Open", "Shipped")`: an equality on the member, as far as an index is concerned.
                case MethodCallExpression { Arguments: [NewArrayExpression or ConstantExpression { Value: Array }, var value] } call
                    when call.Method.DeclaringType == typeof(Enumerable) && call.Method.Name == nameof(Enumerable.Contains):
                    if (Chain(value, document) is { } member)
                    {
                        Add(member, JsonIndexUse.Equality);
                    }

                    break;

                case MethodCallExpression call when call.Method.DeclaringType == typeof(Enumerable) && call.Arguments.Count > 0:
                    if (Chain(call.Arguments[0], document)?.Members is { } collection)
                    {
                        // Contains(value) on a collection is containment on data; any other test on its elements is left to the plan.
                        TermKind kind = call.Method.Name == nameof(Enumerable.Contains) && call.Arguments.Count == 2 ? TermKind.Containment : TermKind.Elements;

                        if (seen.Add(Dotted(collection) + "\u001f" + kind))
                        {
                            Terms.Add(new Term(Dotted(collection), kind, null, JsonIndexUse.Containment, null));
                        }
                    }

                    break;
            }
        }

        private static bool IgnoresCase(MethodCallExpression call) =>
            call.Arguments.Count > 1
            && call.Arguments[^1] is ConstantExpression { Value: StringComparison comparison }
            && comparison is StringComparison.CurrentCultureIgnoreCase or StringComparison.InvariantCultureIgnoreCase or StringComparison.OrdinalIgnoreCase;

        private void Add(LinqChain chain, JsonIndexUse use)
        {
            string subject = Dotted(chain.Members);
            bool id = IsId(chain.Members);

            if (seen.Add(subject + "\u001f" + (id ? "id" : use + "\u001f" + chain.Wrapper)))
            {
                Terms.Add(id
                    ? new Term(subject, TermKind.Id, null, JsonIndexUse.Equality, null)
                    : new Term(subject, TermKind.Member, chain.Members, use, chain.Wrapper));
            }
        }

        private bool IsId(List<MemberInfo> chain) =>
            chain.Count == 1 && idMember is not null
            && chain[0].Module == idMember.Module && chain[0].MetadataToken == idMember.MetadataToken;

        private static string Dotted(List<MemberInfo> chain) => string.Join('.', chain.Select(static x => x.Name));

        /// <summary>The member chain from the document, through any case method or conversion, or <see langword="null" />.</summary>
        private static LinqChain? Chain(Expression expression, ParameterExpression document)
        {
            Expression current = expression;
            string? wrapper = null;
            bool compared = false;

            while (true)
            {
                switch (current)
                {
                    case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert:
                        current = convert.Operand;
                        continue;

                    case MethodCallExpression { Object: { } receiver } call when call.Method.DeclaringType == typeof(string)
                                                                            && call.Arguments.Count == 0:
                        // Marten's own mapping: ToLower and ToUpper (invariant too) and Trim; any other function, or two, is not one the studio can read.
                        wrapper = wrapper is not null ? "?" : call.Method.Name switch
                        {
                            nameof(string.ToLower) or nameof(string.ToLowerInvariant) => "lower",
                            nameof(string.ToUpper) or nameof(string.ToUpperInvariant) => "upper",
                            nameof(string.Trim) => "trim",
                            _ => "?",
                        };
                        current = receiver;
                        continue;

                    // Dynamic LINQ spells `Name > "M"` as string.Compare(Name, "M") > 0.
                    case MethodCallExpression { Object: null, Arguments.Count: 2 } compare
                        when compare.Method.DeclaringType == typeof(string)
                             && compare.Method.Name is nameof(string.Compare) or nameof(string.CompareOrdinal):
                        current = compare.Arguments[0] is ConstantExpression ? compare.Arguments[1] : compare.Arguments[0];
                        compared = true;
                        continue;
                }

                break;
            }

            List<MemberInfo> members = [];

            while (current is MemberExpression { Expression: { } owner } member)
            {
                // A framework member at the end - a string's Length, a collection's Count - is not part of the path, and the statement
                // compares a function of the member, which the studio does not read.
                if (member.Member.DeclaringType is { } declaring
                    && (declaring == typeof(string) || declaring.Namespace?.StartsWith("System", StringComparison.Ordinal) == true))
                {
                    members.Clear();
                    wrapper = "?";
                }
                else
                {
                    members.Add(member.Member);
                }

                current = owner;
            }

            if (!ReferenceEquals(current, document) || members.Count == 0)
            {
                return null;
            }

            members.Reverse();
            return new LinqChain(members, wrapper, compared);
        }

        private static ComparisonOperator? Operator(ExpressionType type) => type switch
        {
            ExpressionType.Equal => ComparisonOperator.Equal,
            ExpressionType.NotEqual => ComparisonOperator.NotEqual,
            ExpressionType.GreaterThan => ComparisonOperator.GreaterThan,
            ExpressionType.GreaterThanOrEqual => ComparisonOperator.GreaterThanOrEqual,
            ExpressionType.LessThan => ComparisonOperator.LessThan,
            ExpressionType.LessThanOrEqual => ComparisonOperator.LessThanOrEqual,
            _ => null,
        };
    }
}
