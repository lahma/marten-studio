
namespace DataStudio.StoreKit.Services.Query;

/// <summary>
/// The caps LINQ mode applies, in one place so that the screen, the guard, the policy handed to JasperFx and
/// the documentation cannot drift apart.
/// </summary>
/// <remarks>
/// <para>
/// Every one of these is tighter than JasperFx's own default (2,000 characters, 500 nodes, 64 arguments),
/// because a predicate typed into a box by hand needs none of that headroom and every unit of it is a unit an
/// adversary gets to spend. The parser is recursive descent, so <see cref="MaxDepth" /> and
/// <see cref="MaxUnaryRun" /> are what keep a pathological nesting from becoming a stack overflow - which a
/// .NET process cannot catch - before it ever reaches the parser.
/// </para>
/// </remarks>
internal static class LinqQueryLimits
{
    /// <summary>Longest predicate accepted, in characters.</summary>
    public const int MaxWhereLength = 1_000;

    /// <summary>Longest ordering accepted, in characters.</summary>
    public const int MaxOrderByLength = 200;

    /// <summary>Most tokens in one box.</summary>
    public const int MaxTokens = 200;

    /// <summary>Deepest parenthesis nesting in one box.</summary>
    public const int MaxDepth = 12;

    /// <summary>Most <c>!</c> / <c>not</c> in a row.</summary>
    public const int MaxUnaryRun = 3;

    /// <summary>Most expression nodes in one parsed clause - the cap handed to JasperFx and the one the guard applies.</summary>
    public const int MaxNodes = 200;

    /// <summary>Deepest the guard will recurse into a parsed expression.</summary>
    public const int MaxExpressionDepth = 160;

    /// <summary>Longest string literal, in characters.</summary>
    public const int MaxLiteralLength = 256;

    /// <summary>Most ordering keys.</summary>
    public const int MaxOrderKeys = 4;

    /// <summary>
    /// The furthest a page may start. LINQ mode pages with <c>OFFSET</c>, whose cost grows with the offset; past
    /// this the visitor is told to narrow the predicate instead.
    /// </summary>
    public const int MaxOffset = 10_000;

    /// <summary>
    /// How many characters of document JSON one page may inline before the rest of its rows are listed by id
    /// alone. Each document is also capped at <c>MaxInlineValueBytes</c>.
    /// </summary>
    public const int PageTextBudget = 8 * 1024 * 1024;

    /// <summary>How deep into nested objects the queryable member graph reaches.</summary>
    public const int GraphMaxDepth = 4;

    /// <summary>Most members in one document type's queryable graph.</summary>
    public const int GraphMaxMembers = 512;

    /// <summary>Most types in one document type's queryable graph.</summary>
    public const int GraphMaxTypes = 64;

    /// <summary>
    /// The oldest System.Linq.Dynamic.Core the mode runs on: what JasperFx 2.84 was built and tested against,
    /// and past both CVE-2023-32571 (fixed in 1.3.0) and CVE-2024-51417 (fixed in 1.6.0).
    /// </summary>
    public static readonly Version MinimumDynamicLinq = new(1, 7, 4);
}
