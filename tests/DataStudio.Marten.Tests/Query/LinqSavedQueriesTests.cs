using Bunit;

using DataStudio.Marten.Components.Pages.Query;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Components;

using Microsoft.Extensions.DependencyInjection;

using QueryPage = DataStudio.Marten.Components.Pages.Query.Query;
using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Query;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// 1.2-POLISH: LINQ mode's recent and saved queries. The drawer is the one the other two modes use, keyed by mode so that a LINQ
/// entry - a predicate, an ordering and a target - never reaches the SQL console's editor or the Marten clause box, and neither of
/// those reaches LINQ's. The lists live in the visitor's own browser (<c>martenStudio.prefs</c>), never on the server.
/// </summary>
public class LinqSavedQueriesTests
{
    private const string Store = "default";

    private static StudioComponentContext CreateContext(FakeLinqQueryService linq)
    {
        var context = new StudioComponentContext();
        context.WithStores(Store);
        context.Options.Capabilities.RunLinqQueries = true;

        // The fallback provider, as the Query page's other suites do: the collection is sealed by StudioComponentContext's constructor.
        context.Services.AddFallbackServiceProvider(new Services(new FakeQueryService(), linq));

        return context;
    }

    private sealed class Services(FakeQueryService queries, FakeLinqQueryService linq) : IServiceProvider
    {
        public object? GetService(Type requested) =>
            requested == typeof(IQueryService) || requested == typeof(DataStudio.Postgres.Services.Sources.ISqlConsoleService) || requested == typeof(DataStudio.Database.Services.Query.IDatabaseConsoleService) ? queries
            : requested == typeof(ILinqQueryService) ? linq
            : null;
    }

    private static string RecentKey(QueryMode mode) => SavedQueryStore.RecentKey(Store, mode);

    private static string SavedKey(QueryMode mode) => SavedQueryStore.SavedKey(Store, mode);

    /// <summary>What the page last wrote under <paramref name="key"/>, or <see langword="null" />.</summary>
    private static IReadOnlyList<SavedQuery>? Written(StudioComponentContext context, string key)
    {
        var writes = context.JSInterop.Invocations["martenStudio.prefs.set"].Where(x => Equals(x.Arguments[0], key)).ToList();

        return writes.Count == 0 ? null : SavedQueryStore.Deserialize((string?)writes[^1].Arguments[1]);
    }

    [Fact]
    public async Task A_LINQ_run_over_a_document_type_is_kept_under_the_LINQ_key_with_its_ordering()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll("#ms-query-linq-where").Should().ContainSingle());

        await page.Find("#ms-query-linq-where").ChangeAsync("Total > 5");
        await page.Find("#ms-query-linq-orderby").ChangeAsync("Total desc");
        await page.Find(".ms-query-run").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        IReadOnlyList<SavedQuery> kept = Written(context, RecentKey(QueryMode.Linq))!;
        kept.Should().ContainSingle().Which.Should().Be(new SavedQuery("Total > 5", QueryMode.Linq, "order", "Total > 5", "Total desc"));

        Written(context, RecentKey(QueryMode.Sql)).Should().BeNull("a LINQ entry never lands in the SQL console's list");
        Written(context, RecentKey(QueryMode.Marten)).Should().BeNull("nor in the Marten clause box's");
    }

    [Fact]
    public async Task A_LINQ_run_over_the_event_log_is_kept_with_its_target_and_its_archived_selector()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll("#ms-query-linq-type").Should().ContainSingle());

        await page.Find("#ms-query-linq-type").ChangeAsync(LinqQueryPanel.EventsToken);
        page.WaitForAssertion(() => page.FindAll("#ms-query-linq-archived").Should().ContainSingle());
        await page.Find("#ms-query-linq-archived").ChangeAsync(nameof(ArchivedFilter.Include));
        await page.Find("#ms-query-linq-where").ChangeAsync("Version > 1");
        await page.Find(".ms-query-run").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        SavedQuery kept = Written(context, RecentKey(QueryMode.Linq))!.Should().ContainSingle().Subject;
        kept.Alias.Should().Be(LinqQueryPanel.EventsToken, "the event log is filed under the target picker's own token, which no document alias can be");
        kept.Archived.Should().Be("include");
        kept.Text.Should().Be("Version > 1");
    }

    [Fact]
    public async Task Picking_a_recent_entry_puts_the_target_the_predicate_and_the_ordering_back_and_runs_nothing()
    {
        var linq = new FakeLinqQueryService().WithType("order").WithType("customer", "Customer");
        using StudioComponentContext context = CreateContext(linq);

        context.JSInterop.Setup<string?>("martenStudio.prefs.get", RecentKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("Name == \"Ada\"", QueryMode.Linq, "customer", "Name == \"Ada\"", "Name")]));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        await page.Find(".ms-query-drawer-recent .ms-query-drawer-pick").ClickAsync();

        page.WaitForAssertion(() => page.Find("#ms-query-linq-where").GetAttribute("value").Should().Be("Name == \"Ada\""));
        page.Find("#ms-query-linq-orderby").GetAttribute("value").Should().Be("Name");
        page.Find("#ms-query-linq-type").GetAttribute("value").Should().Be("customer");
        linq.Requests.Should().BeEmpty("picking fills the boxes; the visitor runs it");
    }

    [Fact]
    public async Task Picking_an_event_log_entry_selects_the_event_log_and_its_archived_selector()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        context.JSInterop.Setup<string?>("martenStudio.prefs.get", RecentKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("Version > 1", QueryMode.Linq, LinqQueryPanel.EventsToken, "Version > 1", "Sequence", "only")]));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        await page.Find(".ms-query-drawer-recent .ms-query-drawer-pick").ClickAsync();

        page.WaitForAssertion(() => page.Find("#ms-query-linq-type").GetAttribute("value").Should().Be(LinqQueryPanel.EventsToken));
        page.Find("#ms-query-linq-archived").GetAttribute("value").Should().Be(nameof(ArchivedFilter.Only));
        page.Find("#ms-query-linq-where").GetAttribute("value").Should().Be("Version > 1");
        page.Find("#ms-query-linq-orderby").GetAttribute("value").Should().Be("Sequence");
    }

    [Fact]
    public async Task An_entry_for_a_document_type_the_store_does_not_register_is_refused_in_the_status_line()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        context.JSInterop.Setup<string?>("martenStudio.prefs.get", RecentKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("x", QueryMode.Linq, "gone", "Total > 1", null)]));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        await page.Find(".ms-query-drawer-recent .ms-query-drawer-pick").ClickAsync();

        page.WaitForAssertion(() => page.Markup.Should().Contain("not one this store registers"));
        page.Find("#ms-query-linq-where").GetAttribute("value").Should().BeNullOrEmpty("nothing was applied");
        page.Find("#ms-query-linq-type").GetAttribute("value").Should().Be("order");
    }

    [Fact]
    public async Task Save_in_the_LINQ_editor_asks_for_a_name_and_keeps_the_query_under_the_LINQ_saved_key()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll("#ms-query-linq-where").Should().ContainSingle());

        await page.Find("#ms-query-linq-where").ChangeAsync("Total > 100");
        await page.Find("#ms-query-linq-orderby").ChangeAsync("Total desc");
        await page.FindAll("button").Single(static x => x.TextContent.Trim().StartsWith("Save", StringComparison.Ordinal) && !x.ClassList.Contains("ms-query-saved-toggle")).ClickAsync();

        page.WaitForAssertion(() => page.FindAll("#ms-query-save-name").Should().ContainSingle());
        await page.Find("#ms-query-save-name").ChangeAsync("Big orders");
        await page.Find(".ms-query-drawer-save .ms-btn-primary").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-saved .ms-query-drawer-pick").Should().ContainSingle());

        Written(context, SavedKey(QueryMode.Linq)).Should().ContainSingle().Which
            .Should().Be(new SavedQuery("Big orders", QueryMode.Linq, "order", "Total > 100", "Total desc"));
        Written(context, SavedKey(QueryMode.Sql)).Should().BeNull();
        Written(context, SavedKey(QueryMode.Marten)).Should().BeNull();
    }

    [Fact]
    public async Task The_SQL_console_does_not_list_what_LINQ_mode_kept()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        using StudioComponentContext context = CreateContext(linq);

        // The SQL mode's lists are the console's, drawn only while it can run (issue #88).
        context.Options.Capabilities.RunSql = true;

        context.JSInterop.Setup<string?>("martenStudio.prefs.get", RecentKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("Total > 5", QueryMode.Linq, "order", "Total > 5", null)]));
        context.JSInterop.Setup<string?>("martenStudio.prefs.get", SavedKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("Mine", QueryMode.Linq, "order", "Total > 7", null)]));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-pick").Should().HaveCount(2));

        await page.Find("#ms-query-mode-sql").ClickAsync();

        page.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.prefs.get"]
            .Select(static x => (string?)x.Arguments[0]).Should().Contain(RecentKey(QueryMode.Sql)));
        page.FindAll(".ms-query-drawer-pick").Should().BeEmpty("the SQL console's lists are its own");

        await page.Find("#ms-query-mode-marten").ClickAsync();
        page.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.prefs.get"]
            .Select(static x => (string?)x.Arguments[0]).Should().Contain(RecentKey(QueryMode.Marten)));
        page.FindAll(".ms-query-drawer-pick").Should().BeEmpty("and so are the Marten clause box's");
    }

    /// <summary>1.2-POLISH-FIX F2: the recent list records what ran, not what the boxes hold when the run comes back.</summary>
    [Fact]
    public async Task A_run_is_recorded_as_it_was_asked_even_when_the_predicate_is_edited_while_it_is_in_flight()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using StudioComponentContext context = CreateContext(linq);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll("#ms-query-linq-where").Should().ContainSingle());

        await Edit(page, "#ms-query-linq-where", "Total > 5");
        await Edit(page, "#ms-query-linq-orderby", "Total desc");
        Task run = page.InvokeAsync(() => page.Find(".ms-query-run").ClickAsync());
        page.WaitForAssertion(() => linq.Requests.Should().ContainSingle());

        // A run in flight renders the panel again on its own (the "Running... N ms" tick, and the render of the click itself),
        // and each render hands the boxes new handler ids. The find and the event are one dispatcher step, so no render can come
        // between them and take the handler the find saw.
        await Edit(page, "#ms-query-linq-where", "Total > 99");
        await Edit(page, "#ms-query-linq-orderby", "Name");

        linq.Hold.SetResult();
        await run;
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-recent .ms-query-drawer-pick").Should().ContainSingle());

        Written(context, RecentKey(QueryMode.Linq))!.Should().ContainSingle().Which
            .Should().Be(new SavedQuery("Total > 5", QueryMode.Linq, "order", "Total > 5", "Total desc"), "the run was asked with the first predicate");
    }

    /// <summary>Finds a box and changes it in one dispatcher step, so a render of the page cannot come between the two.</summary>
    private static Task Edit(IRenderedComponent<QueryPage> page, string selector, string value) =>
        page.InvokeAsync(() => page.Find(selector).ChangeAsync(value));

    /// <summary>1.2-POLISH-FIX F2: picking an entry while a run is in flight changes nothing and says why.</summary>
    [Fact]
    public async Task Picking_an_entry_while_a_run_is_in_flight_is_refused_in_the_status_line()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using StudioComponentContext context = CreateContext(linq);

        context.JSInterop.Setup<string?>("martenStudio.prefs.get", SavedKey(QueryMode.Linq)).SetResult(SavedQueryStore.Serialize(
            [new SavedQuery("Mine", QueryMode.Linq, "order", "Total > 7", null)]));

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-linq").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-query-drawer-saved .ms-query-drawer-pick").Should().ContainSingle());

        await Edit(page, "#ms-query-linq-where", "Total > 5");
        Task run = page.InvokeAsync(() => page.Find(".ms-query-run").ClickAsync());
        page.WaitForAssertion(() => linq.Requests.Should().ContainSingle());

        // The run in flight renders the panel on its own, so the find and the click are one dispatcher step.
        await page.InvokeAsync(() => page.Find(".ms-query-drawer-saved .ms-query-drawer-pick").ClickAsync());

        page.WaitForAssertion(() => page.Markup.Should().Contain("A query is running"));
        page.Find("#ms-query-linq-where").GetAttribute("value").Should().Be("Total > 5", "the boxes are what the run was asked with");

        linq.Hold.SetResult();
        await run;
    }

    /// <summary>1.2-POLISH-FIX F3: an open name prompt closes when the mode or the store moves, so it can never save into the other list.</summary>
    [Theory]
    [InlineData("Linq", "Sql", Store, Store)]
    [InlineData("Sql", "Linq", Store, Store)]
    [InlineData("Linq", "Linq", Store, "other")]
    public void The_name_prompt_closes_when_the_mode_or_the_store_changes(string from, string to, string fromStore, string toStore)
    {
        using StudioComponentContext context = new();

        IRenderedComponent<SavedQueryDrawer> drawer = context.Render<SavedQueryDrawer>(parameters =>
            parameters.Add(x => x.StoreKey, fromStore).Add(x => x.Mode, from));

        drawer.InvokeAsync(() => drawer.Instance.BeginSaveAsync("Total > 1", "order", "Total", null));
        drawer.FindAll("#ms-query-save-name").Should().ContainSingle();

        drawer.Render(parameters => parameters.Add(x => x.StoreKey, toStore).Add(x => x.Mode, to));

        drawer.FindAll("#ms-query-save-name").Should().BeEmpty("what was typed for one list is not saved into another");

        // The prompt is open again for a save in the new place, and the same parameters leave it alone.
        drawer.InvokeAsync(() => drawer.Instance.BeginSaveAsync("x = 1", null, null, null));
        drawer.Render(parameters => parameters.Add(x => x.StoreKey, toStore).Add(x => x.Mode, to));
        drawer.FindAll("#ms-query-save-name").Should().ContainSingle("an unchanged mode and store keep the prompt");
    }

    [Fact]
    public async Task Importing_into_the_LINQ_drawer_takes_LINQ_entries_only_and_the_other_drawers_take_none_of_them()
    {
        using StudioComponentContext context = new();

        string export = SavedQueryStore.Serialize(
        [
            new SavedQuery("A LINQ one", QueryMode.Linq, "order", "Total > 5", "Total desc"),
            new SavedQuery("A SQL one", QueryMode.Sql, null, "select 1", null),
        ]);

        IRenderedComponent<SavedQueryDrawer> linq = context.Render<SavedQueryDrawer>(parameters =>
            parameters.Add(x => x.StoreKey, Store).Add(x => x.Mode, "Linq"));

        await linq.FindAll("button").Single(static x => x.TextContent.Trim() == "Import").ClickAsync();
        await linq.Find("#ms-query-import").ChangeAsync(export);
        await linq.FindAll("button").Last(static x => x.TextContent.Trim() == "Import").ClickAsync();

        linq.WaitForAssertion(() => linq.FindAll(".ms-query-drawer-saved .ms-query-drawer-pick").Should().ContainSingle()
            .Which.TextContent.Trim().Should().Be("A LINQ one"));

        IRenderedComponent<SavedQueryDrawer> sql = context.Render<SavedQueryDrawer>(parameters =>
            parameters.Add(x => x.StoreKey, Store).Add(x => x.Mode, "Sql"));

        await sql.FindAll("button").Single(static x => x.TextContent.Trim() == "Import").ClickAsync(new MouseEventArgs());
        await sql.Find("#ms-query-import").ChangeAsync(new ChangeEventArgs { Value = SavedQueryStore.Serialize([new SavedQuery("A LINQ one", QueryMode.Linq, "order", "Total > 5", null)]) });
        await sql.FindAll("button").Last(static x => x.TextContent.Trim() == "Import").ClickAsync(new MouseEventArgs());

        sql.Find(".ms-query-drawer-message").TextContent.Should().Contain("not a list of queries");
        sql.FindAll(".ms-query-drawer-saved .ms-query-drawer-pick").Should().BeEmpty("a LINQ entry is not offered to the SQL console");
    }
}
