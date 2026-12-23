using DataStudio.Database.Services.Query;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// What SQLite's own words for a line of <c>EXPLAIN QUERY PLAN</c> say of it: a full scan of a table or of an index, a search through an index, or a sort it has to make a temporary
/// b-tree for. Only the text is read - SQLite gives nothing else - so a line whose words say none of these carries no mark.
/// </summary>
/// <remarks>
/// <para>
/// The wording moved with the library: before 3.36 a line said <c>SCAN TABLE t AS a</c> and <c>SCAN SUBQUERY 1</c>, since then <c>SCAN a</c> and
/// <c>SCAN (subquery-1)</c>. Both are read.
/// </para>
/// <para>
/// A <c>SCAN</c> reads every row and a <c>SEARCH</c> goes to the rows it needs, so <c>SCAN t USING INDEX x</c> and <c>SCAN t USING COVERING INDEX x</c> read every
/// entry of the index and are full scans; only a <c>SEARCH ... USING</c> is marked an index.
/// </para>
/// <para>
/// A line that says <c>USING AUTOMATIC</c> names no index of the file: SQLite has none and builds one for the statement, from the whole table, so it is marked a full
/// scan.
/// </para>
/// <para>
/// A <c>SCAN</c> is not a read of a whole table when it reads constant rows, a subquery or a CTE the plan itself makes (its <c>MATERIALIZE</c> or
/// <c>CO-ROUTINE</c> line names it), or a virtual table, whose module decides what it reads and does not say. A CTE read under an alias cannot be told from a
/// table by its line, and is marked.
/// </para>
/// </remarks>
internal static class SqlitePlanMarks
{
    private const string Materialize = "MATERIALIZE ";
    private const string CoRoutine = "CO-ROUTINE ";
    private const string Scan = "SCAN ";

    /// <summary>The same lines, each with its mark.</summary>
    /// <param name="nodes">The whole plan: a line can be told only with the lines that name what the plan makes.</param>
    public static IReadOnlyList<ConsolePlanNode> Mark(IReadOnlyList<ConsolePlanNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        HashSet<string> made = new(StringComparer.Ordinal);

        foreach (ConsolePlanNode node in nodes)
        {
            if (node.Text.StartsWith(Materialize, StringComparison.Ordinal))
            {
                made.Add(node.Text[Materialize.Length..]);
            }
            else if (node.Text.StartsWith(CoRoutine, StringComparison.Ordinal))
            {
                made.Add(node.Text[CoRoutine.Length..]);
            }
        }

        return [.. nodes.Select(node => node with { Mark = Of(node.Text, made) })];
    }

    private static ConsolePlanMark Of(string line, HashSet<string> made)
    {
        if (line.StartsWith("USE TEMP B-TREE FOR ", StringComparison.Ordinal))
        {
            return ConsolePlanMark.Sort;
        }

        if (line.Contains(" USING AUTOMATIC ", StringComparison.Ordinal))
        {
            return ConsolePlanMark.FullScan;
        }

        if (line.StartsWith("SEARCH ", StringComparison.Ordinal))
        {
            return line.Contains(" USING ", StringComparison.Ordinal) ? ConsolePlanMark.Index : ConsolePlanMark.None;
        }

        if (!line.StartsWith(Scan, StringComparison.Ordinal))
        {
            return ConsolePlanMark.None;
        }

        if (line.Contains(" VIRTUAL TABLE INDEX ", StringComparison.Ordinal)
            || line.EndsWith("CONSTANT ROW", StringComparison.Ordinal)
            || line.EndsWith("CONSTANT ROWS", StringComparison.Ordinal)
            || line.EndsWith("VALUES CLAUSE", StringComparison.Ordinal))
        {
            return ConsolePlanMark.None;
        }

        ReadOnlySpan<char> name = line.AsSpan(Scan.Length);

        // "t USING COVERING INDEX ix" names the table t: what follows is how it is read, and it is read to the end.
        int uses = name.IndexOf(" USING ", StringComparison.Ordinal);

        if (uses >= 0)
        {
            name = name[..uses];
        }

        // An outer join's inner loop says so after the name.
        if (name.EndsWith(" LEFT-JOIN", StringComparison.Ordinal))
        {
            name = name[..^" LEFT-JOIN".Length];
        }

        // Before 3.36: "SCAN TABLE t" and "SCAN TABLE t AS a".
        if (name.StartsWith("TABLE ", StringComparison.Ordinal))
        {
            name = name["TABLE ".Length..];
        }
        else if (name.StartsWith("SUBQUERY ", StringComparison.Ordinal) || name.StartsWith("(", StringComparison.Ordinal))
        {
            return ConsolePlanMark.None;
        }

        return made.Contains(name.ToString()) ? ConsolePlanMark.None : ConsolePlanMark.FullScan;
    }
}
