namespace DataStudio.Database.Services.Query;

/// <summary>One line of a plan, with the lines that belong under it.</summary>
internal sealed class ConsolePlanTreeNode(string text, ConsolePlanMark mark = ConsolePlanMark.None)
{
    /// <summary>What the engine said of the line, verbatim.</summary>
    public string Text { get; } = text;

    /// <summary>What the module read in the line, drawn beside its text.</summary>
    public ConsolePlanMark Mark { get; } = mark;

    /// <summary>The lines under it, in the order the engine gave them.</summary>
    public List<ConsolePlanTreeNode> Children { get; } = [];
}

/// <summary>
/// Lays a plan the engine gave as lines with parents out as a tree, within bounds: a visitor chooses the statement, and a statement of
/// thousands of subqueries makes a plan of that size, so what the kit draws has a depth and a node count it never passes.
/// </summary>
internal static class ConsolePlanTree
{
    /// <summary>The deepest a plan is drawn.</summary>
    public const int MaxDepth = 64;

    /// <summary>The most lines a plan is drawn with.</summary>
    public const int MaxNodes = 10_000;

    /// <summary>
    /// The plan's roots, siblings in the order the engine gave them; a line whose parent is not in the plan - a statement cut by the row cap - is a
    /// root. <see langword="null" /> when the plan is past a bound, or its lines do not form a tree (a line under itself or under its own descendant).
    /// </summary>
    /// <param name="nodes">The lines, a parent before its children.</param>
    public static IReadOnlyList<ConsolePlanTreeNode>? TryBuild(IReadOnlyList<ConsolePlanNode> nodes) =>
        Build(nodes, out IReadOnlyList<ConsolePlanTreeNode>? roots) == ConsolePlanTreeProblem.None ? roots : null;

    /// <summary>
    /// <see cref="TryBuild" /> that says why a plan is not drawn: past a bound (<see cref="ConsolePlanTreeProblem.TooLarge" />), or lines that do not form a
    /// tree (<see cref="ConsolePlanTreeProblem.NotATree" />), so that each is told in its own sentence and neither is called the other.
    /// </summary>
    /// <param name="nodes">The lines, a parent before its children.</param>
    /// <param name="roots">The plan's roots when there is no problem; otherwise <see langword="null" />.</param>
    public static ConsolePlanTreeProblem Build(IReadOnlyList<ConsolePlanNode> nodes, out IReadOnlyList<ConsolePlanTreeNode>? roots)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        roots = null;

        if (nodes.Count > MaxNodes)
        {
            return ConsolePlanTreeProblem.TooLarge;
        }

        Dictionary<long, ConsolePlanTreeNode> byId = new(nodes.Count);
        List<ConsolePlanTreeNode> all = new(nodes.Count);

        foreach (ConsolePlanNode node in nodes)
        {
            ConsolePlanTreeNode made = new(node.Text, node.Mark);

            all.Add(made);
            byId.TryAdd(node.Id, made);
        }

        List<ConsolePlanTreeNode> found = [];

        for (int index = 0; index < nodes.Count; index++)
        {
            ConsolePlanNode node = nodes[index];

            if (node.ParentId != node.Id && byId.TryGetValue(node.ParentId, out ConsolePlanTreeNode? parent) && !ReferenceEquals(parent, all[index]))
            {
                parent.Children.Add(all[index]);
            }
            else
            {
                found.Add(all[index]);
            }
        }

        // Depth, iteratively: a plan is never walked by recursion, and what no root reaches (a cycle) is not a tree.
        Stack<(ConsolePlanTreeNode Node, int Depth)> pending = new();
        int reached = 0;

        foreach (ConsolePlanTreeNode root in found)
        {
            pending.Push((root, 1));
        }

        while (pending.Count > 0)
        {
            (ConsolePlanTreeNode node, int depth) = pending.Pop();

            if (depth > MaxDepth)
            {
                return ConsolePlanTreeProblem.TooLarge;
            }

            reached++;

            foreach (ConsolePlanTreeNode child in node.Children)
            {
                pending.Push((child, depth + 1));
            }
        }

        if (reached != all.Count)
        {
            return ConsolePlanTreeProblem.NotATree;
        }

        roots = found;
        return ConsolePlanTreeProblem.None;
    }
}

/// <summary>Why a plan's lines are not drawn as a tree.</summary>
internal enum ConsolePlanTreeProblem
{
    /// <summary>Nothing: the plan is a tree within the bounds.</summary>
    None,

    /// <summary>The plan is deeper or has more lines than the studio draws.</summary>
    TooLarge,

    /// <summary>A line is under itself or under its own descendant, so the lines form no tree.</summary>
    NotATree,
}
