using Bunit;

using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Query;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// A plan an engine gives as lines with parents is laid out as a tree within bounds and drawn by the kit (P205A): SQLite's
/// <c>EXPLAIN QUERY PLAN</c> is four text columns, and the statement is the visitor's, so what the kit draws has a depth and a node count it never passes.
/// </summary>
public class ConsolePlanTreeTests
{
    private static ConsolePlanNode[] Lines(params (long Id, long Parent, string Text)[] lines) =>
        [.. lines.Select(static x => new ConsolePlanNode(x.Id, x.Parent, x.Text))];

    [Fact]
    public void Lines_nest_under_their_parents_in_the_order_the_engine_gave_them()
    {
        IReadOnlyList<ConsolePlanTreeNode> roots = ConsolePlanTree.TryBuild(Lines(
            (3, 0, "SCAN a"),
            (7, 0, "MATERIALIZE b"),
            (8, 7, "SEARCH b USING INDEX"),
            (21, 8, "CORRELATED SCALAR SUBQUERY 1"),
            (22, 7, "USE TEMP B-TREE FOR ORDER BY")))!;

        roots.Select(static x => x.Text).Should().Equal("SCAN a", "MATERIALIZE b");
        roots[1].Children.Select(static x => x.Text).Should().Equal("SEARCH b USING INDEX", "USE TEMP B-TREE FOR ORDER BY");
        roots[1].Children[0].Children.Select(static x => x.Text).Should().Equal("CORRELATED SCALAR SUBQUERY 1");
    }

    [Fact]
    public void A_line_whose_parent_is_not_in_the_plan_is_a_root_as_a_statement_cut_short_leaves_it()
    {
        IReadOnlyList<ConsolePlanTreeNode> roots = ConsolePlanTree.TryBuild(Lines((5, 4, "SEARCH t"), (6, 5, "SCAN u")))!;

        roots.Should().ContainSingle().Which.Text.Should().Be("SEARCH t");
        roots[0].Children.Should().ContainSingle().Which.Text.Should().Be("SCAN u");
    }

    [Fact]
    public void A_plan_deeper_than_the_bound_is_not_a_tree_the_kit_draws()
    {
        ConsolePlanTree.TryBuild([.. Enumerable.Range(1, ConsolePlanTree.MaxDepth).Select(static x => new ConsolePlanNode(x, x - 1, "n"))]).Should().NotBeNull("the bound itself is allowed");
        ConsolePlanTree.TryBuild([.. Enumerable.Range(1, ConsolePlanTree.MaxDepth + 1).Select(static x => new ConsolePlanNode(x, x - 1, "n"))]).Should().BeNull();
    }

    [Fact]
    public void A_plan_with_more_lines_than_the_bound_is_not_a_tree_the_kit_draws()
    {
        ConsolePlanTree.TryBuild([.. Enumerable.Range(1, ConsolePlanTree.MaxNodes).Select(static x => new ConsolePlanNode(x, 0, "n"))]).Should().NotBeNull("the bound itself is allowed");
        ConsolePlanTree.TryBuild([.. Enumerable.Range(1, ConsolePlanTree.MaxNodes + 1).Select(static x => new ConsolePlanNode(x, 0, "n"))]).Should().BeNull();
    }

    [Fact]
    public void Lines_that_are_each_others_parents_are_not_a_tree()
    {
        ConsolePlanTree.TryBuild(Lines((1, 2, "a"), (2, 1, "b"))).Should().BeNull();
        ConsolePlanTree.TryBuild(Lines((1, 1, "self"))).Should().NotBeNull("a line under itself is a root, not a cycle");
    }

    [Fact]
    public async Task The_kit_draws_the_nesting_as_text_and_nothing_else()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(
            static x => x.Nodes,
            Lines((1, 0, "SEARCH t USING INTEGER PRIMARY KEY (rowid=?)"), (2, 1, "<b>not markup</b>"))));

        tree.FindAll("ul.ms-query-plan-tree > li.ms-query-plan-line").Should().ContainSingle();
        tree.Find("li.ms-query-plan-line li.ms-query-plan-line").TextContent.Should().Be("<b>not markup</b>");
        tree.FindAll("b").Should().BeEmpty("a line of the plan is text, whatever it says");
    }

    [Fact]
    public async Task A_plan_past_the_bound_says_so_instead_of_drawing()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(
            static x => x.Nodes,
            (object) Enumerable.Range(1, ConsolePlanTree.MaxDepth + 1).Select(static x => new ConsolePlanNode(x, x - 1, "n")).ToArray()));

        tree.FindAll("ul").Should().BeEmpty();
        tree.Find(".ms-query-no-plan").TextContent.Should().Be(PostgresTextInstance().ConsolePlanTooLarge);
    }

    [Fact]
    public void A_plan_past_a_bound_and_lines_that_form_no_tree_are_told_apart()
    {
        ConsolePlanTree.Build(Lines((1, 0, "a")), out _).Should().Be(ConsolePlanTreeProblem.None);
        ConsolePlanTree.Build([.. Enumerable.Range(1, ConsolePlanTree.MaxDepth + 1).Select(static x => new ConsolePlanNode(x, x - 1, "n"))], out IReadOnlyList<ConsolePlanTreeNode>? deep)
            .Should().Be(ConsolePlanTreeProblem.TooLarge);
        deep.Should().BeNull();
        ConsolePlanTree.Build(Lines((1, 2, "a"), (2, 1, "b")), out IReadOnlyList<ConsolePlanTreeNode>? cycle).Should().Be(ConsolePlanTreeProblem.NotATree);
        cycle.Should().BeNull();
        ConsolePlanTree.Build(Lines((1, 0, "root"), (2, 3, "x"), (3, 2, "y")), out _).Should().Be(ConsolePlanTreeProblem.NotATree, "a cycle beside a good root is still no tree");
    }

    [Fact]
    public async Task Lines_that_form_no_tree_say_so_instead_of_drawing_or_calling_it_too_large()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, Lines((1, 2, "a"), (2, 1, "b"))));

        tree.FindAll("ul").Should().BeEmpty();
        tree.Find(".ms-query-no-plan").TextContent.Should().Be(PostgresTextInstance().ConsolePlanNotATree);
    }

    private static DataStudio.Postgres.Services.Settings.StudioText PostgresTextInstance() => DataStudio.Postgres.Services.Postgres.PostgresText.Instance;
}
