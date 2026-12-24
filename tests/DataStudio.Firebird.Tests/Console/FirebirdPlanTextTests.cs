using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Tests.Console;

/// <summary>The explained plan as the tree the kit draws: every line kept, a parent for each indented one, and the three marks.</summary>
public class FirebirdPlanTextTests
{
    public static TheoryData<string, string> Recorded()
    {
        TheoryData<string, string> data = new();

        foreach ((string version, string name, _) in RecordedPlans.All)
        {
            data.Add(version, name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Recorded))]
    public void Every_line_of_a_recorded_plan_is_one_node_under_the_line_it_is_indented_from(string version, string name)
    {
        string plan = Plan(version, name);
        string[] lines = [.. plan.Split('\n').Where(static x => x.Trim().Length > 0)];

        IReadOnlyList<ConsolePlanNode> nodes = FirebirdPlanText.Parse(plan, cut: false);

        nodes.Select(static x => x.Text).Should().Equal(lines.Select(static x => x.Trim()), "every line's text is kept as the server wrote it");
        ConsolePlanTree.Build(nodes, out _).Should().Be(ConsolePlanTreeProblem.None);

        for (int i = 0; i < nodes.Count; i++)
        {
            int indent = Indent(lines[i]);

            if (indent == 0)
            {
                nodes[i].ParentId.Should().Be(0, "a block's head is a root");
                continue;
            }

            int parent = Enumerable.Range(0, i).Last(x => Indent(lines[x]) < indent);
            nodes[i].ParentId.Should().Be(nodes[parent].Id);
        }
    }

    [Fact]
    public void Ten_plans_or_more_are_recorded_for_each_of_the_three_versions()
    {
        RecordedPlans.All.GroupBy(static x => x.Version[..1]).Select(static x => x.Key).Should().BeEquivalentTo(["3", "4", "5"]);
        RecordedPlans.All.GroupBy(static x => x.Version).Should().OnlyContain(static x => x.Count() >= 10);
    }

    [Theory]
    [InlineData("3.0.14")]
    [InlineData("4.0.7")]
    [InlineData("5.0.4")]
    public void A_full_scan_of_a_table_a_sort_and_an_index_are_marked(string version)
    {
        Marks(version, "full scan").Should().Contain(("-> Table \"ORDERS\" Full Scan", ConsolePlanMark.FullScan));
        Marks(version, "sort").Should().Contain(static x => x.Text.StartsWith("-> Sort (", StringComparison.Ordinal) && x.Mark == ConsolePlanMark.Sort);
        Marks(version, "unique index").Should().Contain(static x => x.Text.EndsWith("Unique Scan", StringComparison.Ordinal) && x.Mark == ConsolePlanMark.Index);

        List<(string Text, ConsolePlanMark Mark)> walk = Marks(version, "order by index");
        walk.Should().Contain(("-> Index \"IX_BIG_K\" Full Scan", ConsolePlanMark.Index), "a walk of a whole index is no full scan of the table");
        walk.Should().NotContain(static x => x.Mark == ConsolePlanMark.FullScan);
    }

    [Fact]
    public void A_line_the_studio_knows_no_mark_for_is_kept_unmarked()
    {
        IReadOnlyList<ConsolePlanNode> nodes = FirebirdPlanText.Parse(
            "Select Expression\n    -> Unique Sort (record length: 1)\n        -> Something New \"X\" Full Scan\n", cut: false);

        nodes.Select(static x => x.Mark).Should().Equal(ConsolePlanMark.None, ConsolePlanMark.Sort, ConsolePlanMark.None);
        nodes[2].Text.Should().Be("-> Something New \"X\" Full Scan");
    }

    [Theory]
    [InlineData("3.0.14")]
    [InlineData("5.0.4")]
    public void The_blocks_of_a_statement_with_sub_queries_are_roots(string version)
    {
        IReadOnlyList<ConsolePlanNode> nodes = FirebirdPlanText.Parse(Plan(version, "subquery"), cut: false);

        nodes.Count(static x => x.ParentId == 0).Should().BeGreaterThan(1);
    }

    [Fact]
    public void A_plan_the_provider_cut_says_so_and_never_ends_in_an_ellipsis()
    {
        string cut = "Select Expression\r\n    -> Filter\r\n        -> Table \"T\" Full Scan\r\n  ...";

        FirebirdPlanText.IsCut(cut).Should().BeTrue();
        FirebirdPlanText.IsCut("Select Expression\n    -> Filter\n        ...").Should().BeTrue("the ellipsis stands where the next line would");
        FirebirdPlanText.IsCut("Select Expression\n    -> Table \"T\" Fu ...").Should().BeTrue();
        FirebirdPlanText.IsCut("Select Expression\n    -> Table \"T\" Full Scan").Should().BeFalse();

        IReadOnlyList<ConsolePlanNode> nodes = FirebirdPlanText.Parse(cut, cut: true);

        nodes.Select(static x => x.Text).Should().Equal("Select Expression", "-> Filter", "-> Table \"T\" Full Scan", FirebirdWords.ConsolePlanCut);
        nodes[^1].ParentId.Should().Be(0);
    }

    [Fact]
    public void A_plan_longer_than_the_kit_draws_is_given_past_its_bound_so_that_the_kit_says_so()
    {
        string plan = string.Join('\n', Enumerable.Repeat("Select Expression", ConsolePlanTree.MaxNodes + 500));

        ConsolePlanTree.Build(FirebirdPlanText.Parse(plan, cut: false), out _).Should().Be(ConsolePlanTreeProblem.TooLarge);
    }

    private static string Plan(string version, string name) => RecordedPlans.All.Single(x => x.Version == version && x.Case == name).Plan;

    private static List<(string Text, ConsolePlanMark Mark)> Marks(string version, string name) =>
        [.. FirebirdPlanText.Parse(Plan(version, name), cut: false).Select(static x => (x.Text, x.Mark))];

    private static int Indent(string line) => line.Length - line.TrimStart().Length;
}
