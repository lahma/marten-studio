using AngleSharp.Dom;

using Bunit;

using DataStudio.Postgres.Components.Pages.Query;
using DataStudio.Postgres.Tests.Statements;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-PLAN-VIEW (D55): the plan view leads with the plan. What was measured stands in one row, how the plan was made is said once in the
/// heading, whether the statement ran is said by the host's bar and the plan does not repeat it, and how to read a node's bar is a hint.
/// </summary>
public class PlanViewLeadsTests
{
    private static async Task<PostgresComponentContext> ContextAsync() => await new PostgresComponentContext().ReadyAsync();

    private static IRenderedComponent<PlanView> Render(PostgresComponentContext context, string json, Action<ComponentParameterCollectionBuilder<PlanView>>? more = null) =>
        context.Render<PlanView>(parameters =>
        {
            parameters.Add(x => x.Json, json).Add(x => x.Analyzer, true).Add(x => x.Label, "Query plan");
            more?.Invoke(parameters);
        });

    private static string Said(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task A_plain_EXPLAIN_draws_its_estimated_cost_and_no_statistic_that_was_not_measured()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = Render(context, ExplainFixtures.Get("14-nestloop-plain"));

        view.FindAll(".ms-plan-strip-item dt").Select(static x => x.TextContent).Should().Equal("Estimated cost");
        view.Find(".ms-plan-strip-item dd").TextContent.Should().Be("17,170.75");
        view.FindAll(".ms-plan-strip-item dd").Should().NotContain(static x => x.TextContent.Trim().Length == 0, "no dash and no blank is drawn for what was not measured");
        view.FindAll(".ms-plan-strip-item").Should().ContainSingle();
    }

    [Fact]
    public async Task An_analyzed_plan_draws_what_it_measured_and_only_that()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = Render(context, PlanFixtures.Get("analyzed-join"));

        Dictionary<string, string> strip = view.FindAll(".ms-plan-strip-item")
            .ToDictionary(static x => x.QuerySelector("dt")!.TextContent, static x => x.QuerySelector("dd")!.TextContent);

        strip["Planning time"].Should().Be("0.9 ms");
        strip["Execution time"].Should().Be("59.5 ms");
        strip["Rows returned"].Should().Be("1,000");
        strip["Cache hit ratio"].Should().Be("87%");
        strip.Values.Should().NotContain(static x => x.Trim().Length == 0);
        strip.Should().NotContainKey("JIT", "this plan printed no JIT");

        // The strip stands in the page's flow, without a card of its own: one list of facts, a label and its value each.
        view.Find("dl.ms-plan-strip").Children.Should().OnlyContain(static x => x.QuerySelector("dt") != null && x.QuerySelector("dd") != null);
    }

    [Theory]
    [InlineData("VERBOSE", "EXPLAIN (VERBOSE)")]
    [InlineData("ANALYZE, BUFFERS", "EXPLAIN (ANALYZE, BUFFERS)")]
    [InlineData(null, "EXPLAIN")]
    public async Task The_heading_carries_the_options_the_plan_was_made_with_and_the_node_count(string? options, string heading)
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = Render(context, ExplainFixtures.Get("14-nestloop-plain"), x => x.Add(p => p.Options, options));

        IReadOnlyList<IElement> items = view.FindAll(".ms-plan-summary .ms-plan-summary-item");
        items[0].TextContent.Should().Be(heading);
        items[1].TextContent.Should().Be("3 nodes");
    }

    [Fact]
    public async Task An_analyzed_plan_without_options_says_EXPLAIN_ANALYZE_in_its_heading()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = Render(context, PlanFixtures.Get("analyzed-join"));

        view.Find(".ms-plan-summary .ms-plan-summary-item").TextContent.Should().Be("EXPLAIN ANALYZE");
    }

    [Fact]
    public async Task How_to_read_the_bars_is_a_hint_beside_the_view_switch_word_for_word()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = Render(context, ExplainFixtures.Get("14-nestloop-plain"));

        IElement button = view.Find(".ms-plan-controls .ms-hint-button");
        button.GetAttribute("aria-label").Should().Be("How to read the bars");
        button.QuerySelector(".ms-hint-text")!.TextContent.Should().Be("How to read the bars");
        Said(button.ParentElement!.QuerySelector(".ms-hint-popover")!.TextContent).Should().Be(
            "Each node's bar is its share of the plan's estimated cost - its own, less the nodes below it. Rows are the planner's estimates.");
        view.FindAll("p.ms-plan-legend").Should().BeEmpty("the sentence is not standing text any more");

        IRenderedComponent<PlanView> analyzed = Render(context, PlanFixtures.Get("analyzed-join"));
        Said(analyzed.Find(".ms-plan-controls .ms-hint-popover").TextContent).Should().Be(
            "Each node's bar is its share of the plan's time - its own, less the nodes below it. Rows are per loop, as Postgres counts them.");
    }

    [Fact]
    public async Task Without_the_analyzer_the_same_hint_stands_in_the_summary()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<PlanView> view = context.Render<PlanView>(parameters => parameters
            .Add(x => x.Json, ExplainFixtures.Get("14-nestloop-plain")).Add(x => x.Label, "Query plan"));

        view.FindAll(".ms-plan-controls").Should().BeEmpty();
        view.Find(".ms-plan-summary .ms-hint-button").GetAttribute("aria-label").Should().Be("How to read the bars");
    }

    [Fact]
    public async Task The_caption_is_drawn_unless_the_hosts_bar_says_whether_the_statement_ran()
    {
        await using PostgresComponentContext context = await ContextAsync();
        const string caption = "Planned with EXPLAIN (VERBOSE). Nothing ran.";

        IRenderedComponent<PlanView> said = Render(context, ExplainFixtures.Get("14-nestloop-plain"), x => x.Add(p => p.Caption, caption));
        said.Find(".ms-plan-caption").TextContent.Should().Be(caption, "by default the view says it");

        IRenderedComponent<PlanView> barSays = Render(context, ExplainFixtures.Get("14-nestloop-plain"), x => x.Add(p => p.Caption, caption).Add(p => p.BarSaysWhetherRan, true));
        barSays.FindAll(".ms-plan-caption").Should().BeEmpty("the bar says it, and the plan does not say it twice");
    }
}
