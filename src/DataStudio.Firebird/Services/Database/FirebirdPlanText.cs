using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// The server's explained plan, indented lines, as the lines with parents the kit draws as a tree. Every line is kept as the server wrote it, its indentation aside; a
/// line the studio knows no mark for is kept unmarked, and no verdict is added in words of the studio's own.
/// </summary>
/// <remarks>
/// A statement with sub-queries has a plan of several blocks, each headed <c>Select Expression</c> (<c>Sub-query</c> from 5.0): each block is a root.
/// </remarks>
internal static class FirebirdPlanText
{
    /// <summary>What a plan of more than about 8,000 characters ends with, after whatever came last. No whole plan does.</summary>
    private const string CutEnd = "...";

    private const string Arrow = "-> ";

    /// <summary>Whether <paramref name="plan" /> is not all of the plan.</summary>
    /// <param name="plan">The explained plan.</param>
    public static bool IsCut(string plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return plan.AsSpan().TrimEnd().EndsWith(CutEnd, StringComparison.Ordinal);
    }

    /// <summary>The plan's lines, a parent before its children. A plan longer than the kit draws is given one line past its bound, so that the kit says so.</summary>
    /// <param name="plan">The explained plan.</param>
    /// <param name="cut">Whether it is not all of the plan: its last line, the server's ellipsis, is then said as a sentence.</param>
    public static IReadOnlyList<ConsolePlanNode> Parse(string plan, bool cut)
    {
        ArgumentNullException.ThrowIfNull(plan);

        List<ConsolePlanNode> nodes = [];
        Stack<(int Indent, long Id)> above = new();

        foreach (string line in plan.Split('\n'))
        {
            string text = line.Trim();

            if (text.Length == 0 || (cut && text == CutEnd))
            {
                continue;
            }

            if (nodes.Count > ConsolePlanTree.MaxNodes)
            {
                break;
            }

            int indent = line.Length - line.TrimStart().Length;

            while (above.Count > 0 && above.Peek().Indent >= indent)
            {
                above.Pop();
            }

            long id = nodes.Count + 1;
            nodes.Add(new ConsolePlanNode(id, above.Count > 0 ? above.Peek().Id : 0, text, MarkOf(text)));
            above.Push((indent, id));
        }

        if (cut)
        {
            nodes.Add(new ConsolePlanNode(nodes.Count + 1, 0, FirebirdWords.ConsolePlanCut));
        }

        return nodes;
    }

    /// <summary>What a line says it does: a full scan of a table, the use of an index (a walk of the whole index included), or a sort.</summary>
    private static ConsolePlanMark MarkOf(string line)
    {
        string what = line.StartsWith(Arrow, StringComparison.Ordinal) ? line[Arrow.Length..] : line;

        if (what.StartsWith("Table \"", StringComparison.Ordinal))
        {
            return what.EndsWith(" Full Scan", StringComparison.Ordinal) ? ConsolePlanMark.FullScan : ConsolePlanMark.None;
        }

        if (what.StartsWith("Index \"", StringComparison.Ordinal))
        {
            return ConsolePlanMark.Index;
        }

        return what.StartsWith("Sort (", StringComparison.Ordinal) || what.StartsWith("Unique Sort (", StringComparison.Ordinal) || what is "Sort" or "Unique Sort"
            ? ConsolePlanMark.Sort
            : ConsolePlanMark.None;
    }
}
