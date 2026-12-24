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
    public async Task The_tree_scrolls_in_a_named_region_the_keyboard_reaches()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, Lines((1, 0, "SCAN t"), (2, 1, "SEARCH u"))));

        AngleSharp.Dom.IElement region = tree.Find("ul.ms-query-plan-tree").ParentElement!;
        region.ClassList.Should().Contain(["ms-table-scroll", "ms-query-plan-scroll"]);
        region.GetAttribute("role").Should().Be("region");
        region.GetAttribute("aria-label").Should().Be("Query plan");
        region.GetAttribute("tabindex").Should().Be("0");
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

    [Fact]
    public async Task A_plan_with_no_mark_is_drawn_as_the_engines_lines_alone()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(
            static x => x.Nodes,
            Lines((1, 0, "SCAN t"), (2, 1, "SEARCH u <b>"), (3, 0, "USE TEMP B-TREE"))));

        // The whole tree's markup: an engine that marks nothing gets no badge and not one element more in it, and no count line or legend above it.
        tree.FindAll(".ms-query-plan-marks, .ms-query-plan-legend").Should().BeEmpty();
        tree.Find("ul.ms-query-plan-tree").OuterHtml.Should().Be(
            "<ul class=\"ms-query-plan-tree\" aria-label=\"Query plan\"><li class=\"ms-query-plan-line\">SCAN t<ul><li class=\"ms-query-plan-line\">SEARCH u &lt;b&gt;</li></ul></li>"
            + "<li class=\"ms-query-plan-line\">USE TEMP B-TREE</li></ul>");
    }

    [Fact]
    public async Task A_marked_line_keeps_the_engines_text_and_says_the_mark_after_it()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        ConsolePlanNode[] nodes =
        [
            new(1, 0, "SCAN <t>", ConsolePlanMark.FullScan),
            new(2, 1, "SEARCH u USING INDEX i (a=?)", ConsolePlanMark.Index),
            new(3, 0, "USE TEMP B-TREE FOR ORDER BY", ConsolePlanMark.Sort),
            new(4, 0, "CO-ROUTINE v"),
        ];

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, (object) nodes));

        // The badge's word is in the line's own text, so it is read with the line; a nested line's text is inside its parent's.
        tree.FindAll("li.ms-query-plan-line").Select(static x => x.FirstChild!.TextContent + "|" + (x.QuerySelector(":scope > span")?.TextContent ?? "-")).Should().Equal(
            "SCAN <t> |full scan",
            "SEARCH u USING INDEX i (a=?) |index",
            "USE TEMP B-TREE FOR ORDER BY |sort",
            "CO-ROUTINE v|-");
        tree.Find("ul.ms-query-plan-tree > li:nth-child(2)").TextContent.Should().Be("USE TEMP B-TREE FOR ORDER BY sort");

        // A full scan and a sort take the warning tone and an index the neutral one; the words carry the meaning.
        tree.FindAll("span.ms-query-plan-mark").Select(static x => (x.TextContent, x.ClassList.Contains("ms-chip-warning"))).Should().Equal(
            ("full scan", true), ("index", false), ("sort", true));
        tree.FindAll("span.ms-query-plan-mark").Should().OnlyContain(static x => x.ClassList.Contains("ms-chip") && x.ClassList.Contains("ms-chip-flat") && x.ClassList.Contains("ms-badge"));
    }

    [Theory]
    [InlineData(1, 0, "1 full scan")]
    [InlineData(2, 0, "2 full scans")]
    [InlineData(0, 1, "1 sort")]
    [InlineData(0, 2, "2 sorts")]
    [InlineData(2, 1, "2 full scans, 1 sort")]
    [InlineData(1, 2, "1 full scan, 2 sorts")]
    [InlineData(1001, 0, "1,001 full scans")]
    public async Task The_full_scans_and_sorts_are_counted_in_one_line_above_the_tree(int fullScans, int sorts, string expected)
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        ConsolePlanNode[] nodes =
        [
            .. Enumerable.Range(1, fullScans).Select(static x => new ConsolePlanNode(x, 0, "SCAN t", ConsolePlanMark.FullScan)),
            .. Enumerable.Range(fullScans + 1, sorts).Select(static x => new ConsolePlanNode(x, 0, "SORT", ConsolePlanMark.Sort)),
        ];

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, (object) nodes));

        // The suite runs in fi-FI, so a count formatted in the server's culture fails here.
        AngleSharp.Dom.IElement line = tree.Find(".ms-query-plan-marks");
        line.TextContent.Should().Be(expected);
        line.Children.Should().BeEmpty("it is plain text");
        line.NextElementSibling!.ClassList.Should().Contain("ms-query-plan-legend", "the marks are explained under their count");
        line.NextElementSibling!.NextElementSibling!.ClassList.Should().Contain("ms-query-plan-scroll", "the count is read before the list");
    }

    [Fact]
    public async Task A_legend_says_what_each_mark_the_plan_has_means_and_no_other()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        ConsolePlanNode[] nodes =
        [
            new(1, 0, "SEARCH u USING INDEX i (a=?)", ConsolePlanMark.Index),
            new(2, 0, "SCAN t", ConsolePlanMark.FullScan),
            new(3, 0, "SCAN w", ConsolePlanMark.FullScan),
            new(4, 0, "CO-ROUTINE v"),
        ];

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, (object) nodes));

        AngleSharp.Dom.IElement legend = tree.Find("ul.ms-query-plan-legend");
        legend.GetAttribute("aria-label").Should().Be("What the marks mean");
        legend.QuerySelectorAll("li").Select(static x => x.TextContent.Trim()).Should().Equal(
            "full scan reads a whole table",
            "index reads through an index");

        // With no full scan and no sort there is no count, and the legend stands where the count would.
        IRenderedComponent<QueryPlanTree> indexOnly = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, (object) new[] { nodes[0] }));
        indexOnly.FindAll(".ms-query-plan-marks").Should().BeEmpty();
        indexOnly.Find("ul.ms-query-plan-legend li").TextContent.Trim().Should().Be("index reads through an index");

        IRenderedComponent<QueryPlanTree> unmarked = context.Render<QueryPlanTree>(parameters => parameters.Add(static x => x.Nodes, (object) new[] { nodes[3] }));
        unmarked.FindAll("ul.ms-query-plan-legend").Should().BeEmpty();
    }

    [Fact]
    public async Task A_plan_cut_at_the_row_limit_counts_the_lines_shown_and_says_so()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        ConsolePlanNode[] marked = [new(1, 0, "SCAN t", ConsolePlanMark.FullScan)];

        IRenderedComponent<QueryPlanPanel> cut = context.Render<QueryPlanPanel>(parameters => parameters
            .Add(static x => x.PlanTree, (object) marked)
            .Add(static x => x.PlanTreeCut, true));
        cut.Find(".ms-query-plan-marks").TextContent.Should().Be("1 full scan in the lines shown");

        IRenderedComponent<QueryPlanPanel> unmarked = context.Render<QueryPlanPanel>(parameters => parameters
            .Add(static x => x.PlanTree, Lines((1, 0, "SCAN t")))
            .Add(static x => x.PlanTreeCut, true));
        unmarked.FindAll(".ms-query-plan-marks").Should().BeEmpty("there is no count to qualify");
    }

    [Fact]
    public async Task A_plan_that_only_reads_indexes_has_no_count_line()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(
            static x => x.Nodes,
            (object) new ConsolePlanNode[] { new(1, 0, "SEARCH t USING INDEX i", ConsolePlanMark.Index) }));

        tree.FindAll("span.ms-query-plan-mark").Should().ContainSingle();
        tree.FindAll(".ms-query-plan-marks").Should().BeEmpty();
    }

    [Fact]
    public async Task A_marked_plan_past_the_bound_says_so_and_counts_nothing()
    {
        await using PostgresComponentContext context = new();
        await context.ReadyAsync();

        IRenderedComponent<QueryPlanTree> tree = context.Render<QueryPlanTree>(parameters => parameters.Add(
            static x => x.Nodes,
            (object) Enumerable.Range(1, ConsolePlanTree.MaxDepth + 1).Select(static x => new ConsolePlanNode(x, x - 1, "SCAN t", ConsolePlanMark.FullScan)).ToArray()));

        tree.Find(".ms-query-no-plan").TextContent.Should().Be(PostgresTextInstance().ConsolePlanTooLarge);
        tree.FindAll(".ms-query-plan-marks, ul, span").Should().BeEmpty();
    }

    private static DataStudio.Postgres.Services.Settings.StudioText PostgresTextInstance() => DataStudio.Postgres.Services.Postgres.PostgresText.Instance;
}
