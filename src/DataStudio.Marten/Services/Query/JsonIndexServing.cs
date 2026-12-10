namespace DataStudio.Marten.Services.Query;

/// <summary>What a statement does with the expression an index might serve.</summary>
internal enum JsonIndexUse
{
    /// <summary><c>=</c> or <c>= ANY</c>.</summary>
    Equality,

    /// <summary><c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>.</summary>
    Range,

    /// <summary><c>&lt;&gt;</c>, <c>!=</c>: no index serves it.</summary>
    NotEqual,

    /// <summary>A <c>LIKE</c> or an anchored regular expression that starts with fixed text.</summary>
    Prefix,

    /// <summary>A pattern that does not start with fixed text, or is matched case-insensitively.</summary>
    Pattern,

    /// <summary>A <c>LIKE</c> whose pattern is a parameter: the studio cannot tell whether it starts with fixed text.</summary>
    UnknownPattern,

    /// <summary><c>NOT LIKE</c> and the other negated pattern tests: no index serves them.</summary>
    Negated,

    /// <summary><c>@&gt;</c>.</summary>
    Containment,

    /// <summary><c>?</c>, <c>?|</c>, <c>?&amp;</c>.</summary>
    KeyExists,

    /// <summary>Anything else the filter does with the expression.</summary>
    Other,
}

/// <summary>An index the judge may find serving: its name, its DDL and its partial-index predicate.</summary>
/// <param name="Name">The index's name.</param>
/// <param name="Definition">Its DDL, as <c>pg_indexes</c> holds it or as Marten writes it.</param>
/// <param name="Predicate">Its <c>WHERE</c> condition, or <see langword="null" />.</param>
internal sealed record JsonIndexCandidate(string Name, string Definition, string? Predicate);

/// <summary>What the judge found among the candidates.</summary>
/// <param name="Serving">The first index that serves the use and may be used here, or <see langword="null" />.</param>
/// <param name="PartialOnly">The first index that serves the use but is partial, where the conditions do not include its predicate.</param>
/// <param name="CollationDependent">For a prefix, the first plain b-tree on the expression: it serves one only where the database's collation is C.</param>
internal sealed record JsonServing(JsonIndexCandidate? Serving, JsonIndexCandidate? PartialOnly, JsonIndexCandidate? CollationDependent);

/// <summary>
/// The one rule every index advisor asks: does an index serve <i>this use of this expression</i>? An index serves a filter on exactly the
/// expression it starts with, and only with the access method, operator class and collation that can answer the operator.
/// </summary>
/// <remarks>
/// Pure text. Measured on PostgreSQL 15 and 18, in a UTF-8 locale: a default b-tree on a text expression serves equality and a range but not a
/// <c>LIKE</c> prefix; <c>text_pattern_ops</c> serves a prefix and equality but not a range; <c>COLLATE "C"</c> serves a prefix but not equality
/// under the default collation; a trigram index serves any <c>LIKE</c> and <c>ILIKE</c> on exactly its expression; <c>jsonb_path_ops</c> serves
/// <c>@&gt;</c> and not <c>?</c>.
/// </remarks>
internal static class JsonIndexServing
{
    /// <summary>Judges <paramref name="candidates" /> for one use of one expression.</summary>
    /// <param name="candidates">The indexes of the table, in order.</param>
    /// <param name="operand">The expression the statement compares, already <see cref="JsonIndexExpression.Normalize" />d.</param>
    /// <param name="use">What the statement does with it.</param>
    /// <param name="testsTenantId">Whether the statement tests <c>tenant_id</c> (a conjoined type with a tenant in scope, or a <c>tenant_id</c> among the scan's conditions), so an index that leads with it still serves a test on the key after it: Postgres before 18 does not use such an index for a statement that leaves <c>tenant_id</c> out.</param>
    /// <param name="conditions">The scan's conditions, joined, or <see langword="null" /> where there are none to judge a partial index by.</param>
    public static JsonServing Judge(IReadOnlyList<JsonIndexCandidate> candidates, string operand, JsonIndexUse use, bool testsTenantId, string? conditions)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(operand);

        JsonIndexCandidate? serving = null;
        JsonIndexCandidate? partial = null;
        JsonIndexCandidate? collation = null;

        if (operand.Length == 0)
        {
            return new JsonServing(null, null, null);
        }

        foreach (JsonIndexCandidate candidate in candidates)
        {
            IReadOnlyList<IndexKeyPart> parts = JsonIndexExpression.KeyParts(candidate.Definition);

            if (parts.Count == 0)
            {
                continue;
            }

            IndexKeyPart key = testsTenantId && parts.Count > 1 && JsonIndexExpression.Normalize(parts[0].Expression) == "tenant_id" ? parts[1] : parts[0];

            if (JsonIndexExpression.Normalize(key.Expression) != operand)
            {
                continue;
            }

            string method = JsonIndexExpression.Method(candidate.Definition);
            bool btree = method == "btree";
            bool bare = key.Collation is null;
            bool patternOps = key.OperatorClass?.EndsWith("_pattern_ops", StringComparison.Ordinal) == true;
            bool cCollated = key.Collation is "C" or "POSIX";
            bool trigram = method is "gin" or "gist" && key.OperatorClass is "gin_trgm_ops" or "gist_trgm_ops";

            bool serves = use switch
            {
                JsonIndexUse.Equality or JsonIndexUse.Other => (btree && bare) || method == "hash",
                JsonIndexUse.Range => btree && bare && !patternOps,
                JsonIndexUse.Prefix or JsonIndexUse.UnknownPattern => (btree && (patternOps || cCollated)) || trigram,
                JsonIndexUse.Pattern => trigram,
                JsonIndexUse.Containment => method == "gin" && key.OperatorClass is null or "jsonb_ops" or "jsonb_path_ops",
                JsonIndexUse.KeyExists => method == "gin" && key.OperatorClass is null or "jsonb_ops",
                _ => false,
            };

            bool usable = string.IsNullOrWhiteSpace(candidate.Predicate) || JsonIndexExpression.Implies(conditions, candidate.Predicate);

            if (serves)
            {
                if (usable)
                {
                    serving ??= candidate;
                }
                else
                {
                    partial ??= candidate;
                }
            }
            else if (use is JsonIndexUse.Prefix or JsonIndexUse.UnknownPattern && btree && bare && !patternOps && usable)
            {
                collation ??= candidate;
            }
        }

        return new JsonServing(serving, partial, collation);
    }
}
