using Bunit;

using JasperFx.Events;

using DataStudio.Marten.Components.Pages.Query;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Components;
using DataStudio.Database.Services.Query;


namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// UX3-LINQ: LINQ mode drawn as a workbench (D55) - what each zone holds for a document query and for an event query, the members fold, the
/// Advice tab, and that the rows and the duration are said once.
/// </summary>
public class LinqWorkbenchPanelTests
{
    private static readonly LinqEventTargetInfo EventInfo = new(
        Conjoined: true,
        PerTenantSequences: false,
        StreamIdentity.AsGuid,
        ["Sequence", "Timestamp", "EventTypeName"],
        [new LinqWithheldMember("IsArchived", "Use the Archived selector.")],
        "Sequence desc",
        "public");

    private static StudioComponentContext CreateContext(FakeLinqQueryService linq)
    {
        var context = new StudioComponentContext();
        context.WithStores("default");
        context.Options.Capabilities.RunLinqQueries = true;
        context.Services.AddFallbackServiceProvider(new Services(new FakeQueryService(), linq));

        return context;
    }

    private sealed class Services(FakeQueryService queries, FakeLinqQueryService linq) : IServiceProvider
    {
        public object? GetService(Type requested) =>
            requested == typeof(IQueryService) ? queries
            : requested == typeof(ILinqQueryService) ? linq
            : null;
    }

    private static LinqQueryResult DocumentResult(bool withAdvice, bool hasMore = false) =>
        new(
            "order",
            [new LinqQueryRow("1", """{"Name":"Ada"}""", "acme"), new LinqQueryRow("2", """{"Name":"Bo"}""", "acme")],
            HasMore: hasMore,
            Offset: 0,
            PageSize: 25,
            Sql: "select d.id, d.data from public.mt_doc_order as d",
            Parameters: [],
            Duration: TimeSpan.FromMilliseconds(4.2),
            Advice: withAdvice
                ? new LinqIndexAdvice(
                    IndexVerdictLevel.Red,
                    [
                        new LinqIndexVerdict("Name", new IndexVerdict(IndexVerdictLevel.Red, "Name is only in the JSON.", null)),
                        new LinqIndexVerdict("Total", new IndexVerdict(IndexVerdictLevel.Amber, "Total is only in the JSON.", null)),
                    ],
                    [])
                : null,
            Scope: new MartenQueryScope("acme", false, DeletedFilter.Exclude, false));

    private static LinqQueryResult EventResult() =>
        new(LinqQueryService.EventsAlias, [], false, 0, 25, "select data from public.mt_events as d", [], TimeSpan.FromMilliseconds(2))
        {
            EventRows =
            [
                new LinqEventRow(1, Guid.NewGuid().ToString(), "aaaaaaaa-0000-0000-0000-000000000001", 1, "order_placed", "App.OrderPlaced, App",
                    DateTimeOffset.UtcNow, "acme", IsArchived: false, CorrelationId: null, CausationId: null, UserName: null, HasBinary: false,
                    Json: """{"Total":5}""", NotInlined: null),
            ],
            EventScope = new LinqEventScope("acme", CrossTenant: false, ArchivedFilter.Exclude, WholeDatabase: false, PerTenantSequences: false),
        };

    private static string Squash(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();

    [Fact]
    public async Task A_document_query_puts_each_thing_in_its_zone_and_the_bar_is_the_only_thing_between_the_editor_and_the_rows()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = DocumentResult(withAdvice: true, hasMore: true);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        var bench = panel.Find(".ms-workbench.ms-query-linq-workbench");

        var editor = bench.QuerySelector(":scope > .ms-workbench-input")!;
        editor.QuerySelector(".ms-query-toolbar #ms-query-linq-type").Should().NotBeNull();
        editor.QuerySelector("textarea#ms-query-linq-where")!.GetAttribute("rows").Should().Be("2");
        editor.QuerySelector(".ms-query-toolbar #ms-query-linq-orderby").Should().NotBeNull("the ordering stands on the filter row, beside the selects");
        editor.QuerySelector(".ms-query-linq-order").Should().BeNull("the box is no longer a block of its own under the editor");
        editor.QuerySelector("details.ms-query-linq-reference").Should().NotBeNull();
        editor.QuerySelector(".ms-query-editor-toolbar").Should().BeNull("the editor draws no toolbar of its own");
        editor.QuerySelector(".ms-query-editor-hint").Should().BeNull();

        var actions = bench.QuerySelector(".ms-workbench-actions")!;
        actions.QuerySelector("button.ms-btn-primary.ms-query-run")!.GetAttribute("title").Should().Be("Run (Ctrl+Enter)");
        actions.QuerySelector("button.ms-query-save")!.GetAttribute("title").Should().Be("Save (Ctrl+S)");

        var status = bench.QuerySelector(".ms-workbench-status")!;
        status.QuerySelector(".ms-query-status-text")!.TextContent.Should().Be("2 documents in 4.2 ms");
        status.QuerySelector(".ms-query-truncated")!.TextContent.Should().Be("capped");
        status.QuerySelectorAll(".ms-query-scope-chip").Select(static x => x.TextContent.Trim()).Should().Contain("tenant acme");
        status.QuerySelector(".ms-hint button")!.GetAttribute("aria-label").Should().Be("How LINQ mode evaluates this");
        status.QuerySelector(".ms-hint .ms-hint-text")!.TextContent.Should().Be("How LINQ mode evaluates this");

        var tools = bench.QuerySelector(".ms-workbench-tools")!;
        tools.QuerySelectorAll("[role=tab]").Select(static x => x.TextContent.Trim()).Should().Equal(
            "Results", "Generated SQL", "Plan", "Advice2", "Messages");
        tools.QuerySelector("#ms-query-tab-advice")!.GetAttribute("aria-label").Should().Be("Advice, 2", "a screen reader hears the count apart from the name");

        var result = bench.QuerySelector(":scope > .ms-workbench-result")!;
        result.HasAttribute("data-ms-main").Should().BeTrue();
        result.QuerySelectorAll(".ms-query-linq-rows tbody tr").Should().HaveCount(2);
        result.QuerySelector(".ms-query-linq-pager").Should().NotBeNull();

        panel.FindAll(".ms-query-stats").Should().BeEmpty("the stats strip is not drawn in this mode");
        panel.FindAll(".ms-query-stat").Should().BeEmpty("rows and duration are said once, in the bar's status");
    }

    [Fact]
    public async Task The_rows_and_the_duration_are_said_once()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = DocumentResult(withAdvice: false);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        System.Text.RegularExpressions.Regex.Matches(panel.Markup, "4\\.2 ms").Should().HaveCount(1);
        panel.FindAll(".ms-query-editor-status").Should().BeEmpty();
    }

    [Fact]
    public async Task An_event_query_has_the_event_note_in_the_hint_and_the_events_in_the_result()
    {
        var linq = new FakeLinqQueryService();
        linq.Status = linq.Status with { Events = EventInfo, MayRun = true, MayExplain = true };
        linq.Result = EventResult();
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        var note = panel.Find(".ms-workbench-status .ms-hint-popover");
        Squash(note.TextContent).Should().StartWith("The predicate is handed to Marten's own IReadOnlyEventStore.QueryRawEvents(), the IQueryable<IEvent> your code gets");
        note.QuerySelector(".ms-query-linq-event-note").Should().NotBeNull();
        note.QuerySelectorAll("p, div, ul").Should().BeEmpty("a hint holds phrasing content only");

        panel.Find(".ms-workbench-result .ms-query-linq-events .ms-event-card").Should().NotBeNull();
        panel.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("1 events in 2 ms");
        panel.Find(".ms-workbench-status").TextContent.Should().Contain("live only");
        panel.FindAll("#ms-query-tab-advice").Should().BeEmpty();
    }

    [Fact]
    public void A_document_query_has_the_document_note_in_the_hint_word_for_word()
    {
        using StudioComponentContext context = CreateContext(new FakeLinqQueryService().WithType("order"));

        var panel = context.Render<LinqQueryPanel>();

        string note = Squash(panel.Find(".ms-workbench-status .ms-hint-popover").TextContent);
        note.Should().StartWith("The predicate is parsed by JasperFx's Dynamic LINQ under the studio's allow-list and handed to Marten's own Query<T>(), so the tenant, soft deletes and a subclass's filter are Marten's.");
        note.Should().EndWith("inside a read-only transaction with a statement timeout.");
        panel.FindAll(".ms-query-linq-event-note").Should().BeEmpty();
        panel.Find(".ms-hint-popover").QuerySelectorAll("p, div, ul").Should().BeEmpty();
    }

    [Fact]
    public void The_members_fold_is_closed_remembered_and_counts_what_there_is()
    {
        using StudioComponentContext context = CreateContext(new FakeLinqQueryService().WithType("order"));

        var panel = context.Render<LinqQueryPanel>();

        var fold = panel.Find("details.ms-query-linq-reference");
        fold.HasAttribute("open").Should().BeFalse();
        fold.GetAttribute("data-ms-remember").Should().Be("linq-members");
        fold.QuerySelector("summary")!.TextContent.Trim().Should().Be("Members you can use (3)");
        Squash(fold.QuerySelector(".ms-query-linq-members")!.TextContent).Should().Be("Members of Order include Name, Total, Status.");
        fold.QuerySelector(".ms-query-linq-withheld").Should().BeNull("a document type withholds nothing");
        panel.FindAll(".ms-query-linq-members").Should().ContainSingle();
    }

    [Fact]
    public void The_fold_of_the_event_log_says_how_many_members_are_withheld_in_its_summary()
    {
        var linq = new FakeLinqQueryService();
        linq.Status = linq.Status with { Events = EventInfo, MayRun = true, MayExplain = true };
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();

        var fold = panel.Find("details.ms-query-linq-reference");
        fold.QuerySelector("summary")!.TextContent.Trim().Should().Be("Members you can use (3, 1 withheld)");
        Squash(fold.QuerySelector(".ms-query-linq-event-members")!.TextContent).Should().Be("Members of an event: Sequence, Timestamp, EventTypeName.");
        fold.QuerySelectorAll(".ms-query-linq-withheld-list li").Should().ContainSingle().Which.TextContent.Should().Be("IsArchived: Use the Archived selector.");
    }

    [Fact]
    public async Task The_advice_tab_is_drawn_only_with_verdicts_and_carries_their_count()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = DocumentResult(withAdvice: false);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        panel.FindAll("#ms-query-tab-advice").Should().BeEmpty("nothing ran");

        await panel.Find(".ms-query-run").ClickAsync(new());
        panel.FindAll("#ms-query-tab-advice").Should().BeEmpty("a result with no verdicts has no Advice tab");

        linq.Result = DocumentResult(withAdvice: true);
        await panel.Find(".ms-query-run").ClickAsync(new());

        panel.Find("#ms-query-tab-advice .ms-query-tab-count").TextContent.Should().Be("2");
        panel.FindAll(".ms-query-linq-advice").Should().BeEmpty("the advice is a tab, not a section above the rows");

        await panel.Find("#ms-query-tab-advice").ClickAsync();
        panel.FindAll(".ms-query-linq-verdict").Should().HaveCount(2);
        panel.Find("[role=tabpanel]").GetAttribute("aria-labelledby").Should().Be("ms-query-tab-advice");
    }

    [Fact]
    public async Task A_new_result_without_advice_leaves_the_advice_tab_for_the_rows()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = DocumentResult(withAdvice: true);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());
        await panel.Find("#ms-query-tab-advice").ClickAsync();

        linq.Result = DocumentResult(withAdvice: false);
        await panel.Find(".ms-query-run").ClickAsync(new());

        panel.Find(".ms-query-tab-active").TextContent.Trim().Should().Be("Results");
        panel.FindAll(".ms-query-linq-rows").Should().ContainSingle();
    }

    [Fact]
    public async Task While_a_query_runs_the_bar_offers_a_neutral_Cancel_and_says_how_long()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        Task run = panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() =>
        {
            panel.Find(".ms-workbench-actions .ms-query-cancel").ClassList.Should().NotContain("ms-btn-danger").And.NotContain("ms-btn-primary");
            panel.Find(".ms-workbench-status .ms-query-running").TextContent.Should().StartWith("Running…");
            panel.FindAll(".ms-query-run").Should().BeEmpty();
        });

        linq.Hold.SetResult();
        await run;
    }

    [Fact]
    public async Task A_refusal_of_the_predicate_is_the_first_thing_in_the_result_zone_and_the_box_is_described_by_it()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = LinqQueryResult.Refused(
            "order",
            new LinqRefusal(LinqStage.Screen, LinqClause.Where, "The predicate names 'System', which is not a member.", 8),
            0,
            50);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find("#ms-query-linq-where").ChangeAsync("System.IO");
        await panel.Find(".ms-query-run").ClickAsync(new());

        var first = panel.Find(".ms-workbench-result").FirstElementChild!;
        first.ClassList.Should().Contain("ms-query-error");
        first.TextContent.Should().Contain("which is not a member");
        panel.Find("#ms-query-linq-where").GetAttribute("aria-describedby").Should().Contain(first.Id!);
        panel.FindAll(".ms-query-editor-status").Should().BeEmpty();
    }

    [Fact]
    public async Task An_ordering_refusal_is_drawn_in_the_result_zone_after_the_predicates_and_the_box_is_described_by_it_while_it_shows()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = LinqQueryResult.Refused(
            "order", new LinqRefusal(LinqStage.Screen, LinqClause.OrderBy, "The ordering names 'Nope'.", 4), 0, 50);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        panel.Find("#ms-query-linq-orderby").GetAttribute("aria-describedby").Should().BeNull("nothing is said about the box while it has no refusal");

        await panel.Find("#ms-query-linq-orderby").ChangeAsync("Name, Nope");
        await panel.Find(".ms-query-run").ClickAsync(new());

        var zone = panel.Find(".ms-workbench-result");
        string describedBy = panel.Find("#ms-query-linq-orderby").GetAttribute("aria-describedby")!;
        var alert = zone.QuerySelector("#" + describedBy)!;
        alert.Should().NotBeNull("the box's aria-describedby names an element of the result zone");
        alert.ClassList.Should().Contain("ms-query-error");
        alert.TextContent.Should().Contain("The ordering names 'Nope'.");
        alert.QuerySelector(".ms-query-caret")!.TextContent.Should().Contain("Name, Nope").And.Contain("^", "the caret points into the ordering text");
        alert.Id.Should().Be(describedBy);
        panel.Find(".ms-workbench-input").QuerySelector(".ms-query-error").Should().BeNull("no refusal is drawn among the controls");

        await panel.Find("#ms-query-linq-orderby").InputAsync("Name");
        panel.Find("#ms-query-linq-orderby").GetAttribute("aria-describedby").Should().BeNull();
    }

    [Fact]
    public async Task The_ordering_input_is_never_built_again_by_a_refusal_so_its_chord_is_registered_once()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = LinqQueryResult.Refused(
            "order", new LinqRefusal(LinqStage.Screen, LinqClause.OrderBy, "The ordering names 'Nope'.", 0), 0, 50);
        using StudioComponentContext context = CreateContext(linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find("#ms-query-linq-orderby").ChangeAsync("Nope");
        await panel.Find(".ms-query-run").ClickAsync();
        string describing = panel.Find("#ms-query-linq-orderby").GetAttribute("aria-describedby")!;
        panel.FindAll("#" + describing).Should().ContainSingle();

        await panel.Find("#ms-query-linq-orderby").InputAsync("Nop");
        panel.FindAll("#" + describing).Should().BeEmpty();
        panel.Find("#ms-query-linq-orderby").GetAttribute("aria-describedby").Should().BeNull();

        context.JSInterop.Invocations["martenStudio.query.enhanceRunField"].Should().ContainSingle(
            "the refusal came and went without the input being built again, so its chord was registered once");
    }
}
