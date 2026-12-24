using Bunit;

using DataStudio.Components.Pages;
using DataStudio.Services;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.Marten.Services;

using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The Activity page: what this process's studio has been asked to change, newest first, failures
/// included.
/// </summary>
public class ActivityTests
{
    private static void Record(StudioComponentContext context, string user, string action, StudioActionOutcome outcome)
    {
        context.AuthenticationState.SignIn(user);
        context.ActionLog.Record(action, "customer/42", outcome, outcome == StudioActionOutcome.Succeeded ? "done" : "it did not work");
    }

    [Fact]
    public void An_empty_ring_is_an_empty_state_rather_than_an_empty_table()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<Activity>();

        page.Find(".ms-empty-title").TextContent.Should().Be("Nothing to show");
        page.Find(".ms-empty-description").TextContent.Should().Be(StudioActivity.Nothing);
        page.FindAll("table").Should().BeEmpty();
    }

    /// <summary>
    /// The ring holds actions and this account is shown none of them: the page says that there is nothing the account may see, which is
    /// true with and without them and does not tell which.
    /// </summary>
    [Fact]
    public void A_ring_of_actions_the_visitor_is_not_shown_does_not_say_that_no_one_changed_anything()
    {
        using var context = new StudioComponentContext().WithPolicy("mine");
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record("TheirsAction", "customer/2", StudioActionOutcome.Succeeded, "done", capability: null, new StudioScope("theirs", "localhost.marten", null));

        var page = context.Render<Activity>();

        page.Find(".ms-empty-description").TextContent.Should().Be("Nothing you may see has been done through Data Studio since this process started.");
        page.Markup.Should().NotContain("TheirsAction");
    }

    /// <summary>The filter box's placeholder is also its accessible name: a placeholder alone is none.</summary>
    [Fact]
    public void The_filter_box_has_an_accessible_name()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<Activity>();

        page.Find(".ms-activity-toolbar input").GetAttribute("aria-label").Should().Be("Filter by action, outcome or user");
    }

    [Fact]
    public void Every_column_of_the_entry_is_rendered()
    {
        using var context = new StudioComponentContext();
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record("DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted", StudioCapability.DeleteDocuments);

        var page = context.Render<Activity>();

        var cells = page.TextOfAll("tbody tr td");
        cells.Should().Contain("ops");
        cells.Should().Contain("DeleteDocument");
        cells.Should().Contain("customer/42");
        cells.Should().Contain("succeeded");
        cells.Should().Contain(nameof(StudioCapability.DeleteDocuments));
        cells.Should().Contain("deleted");

        // Store, database and tenant used to be three columns of the same three values repeated on every
        // row; they are one cell now, and the tenant half of it still says "all" when the view is not
        // filtered to one.
        page.Find("tbody tr .ms-activity-scope").TextContent.Trim()
            .Should().EndWith("· all", "a view that is not filtered to one tenant says so");
    }

    /// <summary>
    /// The three scope columns are one. On a single-store host they carried "default", the same database
    /// identity and "all" on every row, which was 300px of the table's width to repeat one fact - and the
    /// table was 1212px wide inside a 1200px column because of it.
    /// </summary>
    [Fact]
    public void The_scope_is_one_cell_and_still_carries_all_three_values()
    {
        using var context = new StudioComponentContext();
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record(
            "DeleteDocument",
            "customer/42",
            StudioActionOutcome.Succeeded,
            "deleted",
            capability: null,
            new StudioScope("orders", "localhost.marten", "acme"));

        var page = context.Render<Activity>();

        page.TextOfAll("thead th").Should().Equal(
            "When", "User", "Scope", "Action", "Target", "Outcome", "Capability", "Message");

        var scope = page.Find("tbody tr .ms-activity-scope");
        scope.TextContent.Trim().Should().Be("orders · localhost.marten · acme");
        scope.GetAttribute("title").Should().Be("Store orders, database localhost.marten, tenant acme");
    }

    /// <summary>
    /// The timestamp is one line. Squeezed between nine other columns it wrapped
    /// <c>2026-09-19 10:13:47 +03:00</c> onto four of them and made every row of the log 80px tall.
    /// </summary>
    [Fact]
    public void The_when_cell_never_wraps_and_the_table_scrolls_rather_than_being_clipped()
    {
        using var context = new StudioComponentContext();
        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);

        var page = context.Render<Activity>();

        page.Find("tbody tr td").ClassList.Should().Contain("ms-activity-when");
        page.ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>
    /// UX3-LISTS-B (D55): the list's scope (this process only, at most MaxEntries) stays one visible line; the rest of the explanation is the
    /// About, closed until asked for, with the words it always had; the filter is a row of its own.
    /// </summary>
    [Fact]
    public void The_scope_is_the_one_visible_line_and_the_rest_of_the_explanation_is_the_About_word_for_word()
    {
        using var context = new StudioComponentContext();
        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);

        var page = context.Render<Activity>();

        page.Find("h1.ms-page-title").TextContent.Trim().Should().Be("Activity");

        var scope = page.Find(".ms-page > p.ms-muted");
        string line = string.Join(' ', scope.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        line.Should().Be("The most recent " + StudioActionLogService.MaxEntries + " actions taken through Data Studio in this process, newest first.");
        scope.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the scope of the list changes how to read it, so it is drawn, not folded");

        var toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:shell/activity");
        toggle.GetAttribute("aria-expanded").Should().Be("false");

        var about = page.Find("#ms-about-shell-activity");
        about.HasAttribute("hidden").Should().BeTrue("closed until the visitor asks for it");
        string words = string.Join(' ', about.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        words.Should().Be("The ring is in memory and goes away with the process - the durable record is in this application's own log, under event ids 9200-9211 and 9232. The Outcome says how an action ended: succeeded; failed, when it ran, or was attempted, and the database or the store rejected it, or it timed out or was cancelled; or refused, when the studio's own guard said no before anything ran - a capability that is off, a policy that refused, or a rule of the studio's that refuses what was typed. A refusal names its capability when it has one, in the Capability column.");

        page.Find(".ms-activity-toolbar input").Should().NotBeNull("the filter stands in a row of its own above the table");
        page.Find(".ms-activity-toolbar input").GetAttribute("aria-label").Should().Be("Filter by action, outcome or user", "a placeholder is no accessible name");
        page.FindAll(".ms-page-header input").Should().BeEmpty("nothing but the title, the actions and the About toggle stand in the header");
    }

    /// <summary>Every state of the page has one main content: the table, or the empty state that stands where it would.</summary>
    [Fact]
    public void Every_state_has_one_main_content_the_table_or_the_empty_state()
    {
        using var context = new StudioComponentContext();

        var empty = context.Render<Activity>();
        var emptyMain = empty.FindAll("[data-ms-main]").Should().ContainSingle().Which;
        emptyMain.ClassList.Should().Contain("ms-empty");
        emptyMain.QuerySelector("table").Should().BeNull();

        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);
        var page = context.Render<Activity>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("div.ms-table-scroll[role=region] table.ms-table")
            .Should().NotBeNull("the main content is the table's own labelled scroll region (D25)");
    }

    /// <summary>The notices of D55 that stay: an empty ring says so, and a filter that matches nothing says that, each drawn and none folded.</summary>
    [Fact]
    public async Task An_empty_state_stays_visible_for_a_ring_with_nothing_and_for_a_filter_with_no_match()
    {
        using var context = new StudioComponentContext();
        var page = context.Render<Activity>();

        var description = page.Find(".ms-empty-description");
        description.TextContent.Should().Contain("since this process started");
        description.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("an empty state is drawn, not folded");

        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);
        page = context.Render<Activity>();
        await page.InvokeAsync(() => page.Find(".ms-activity-toolbar input").InputAsync("nothing like this"));

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Should().Contain("No recorded action matches that filter."));
        page.Find(".ms-empty-description").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public void A_failure_is_recorded_too_and_reads_as_failed()
    {
        using var context = new StudioComponentContext();
        Record(context, "viewer", "ArchiveStream", StudioActionOutcome.Failed);

        var page = context.Render<Activity>();

        page.TextOfAll("tbody tr td").Should().Contain("failed");
        page.Find(".ms-state-dot").ClassList.Should().Contain("ms-state-error");
    }

    /// <summary>
    /// #288: a refusal by the studio's own guard reads as refused, in the chip family's warning tone, and names its capability - with that capability off, which is when it happens: the
    /// refusal names <c>RunSql</c> (<see cref="StudioActionLogEntry.RefusedBy" />) but is filed under none, so it is as visible as it was in 3.1.2.
    /// </summary>
    [Fact]
    public void A_refusal_reads_as_refused_in_the_warning_tone_with_its_capability_whatever_that_capability_is_set_to()
    {
        using var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.ReadOnly = true;
        context.Options.Capabilities.RunSql = false;
        context.AuthenticationState.SignIn("viewer");
        context.AuthorizationService.Allow(static resource => resource.Capability != nameof(StudioCapability.RunSql));
        context.ActionLog.Record("MartenQuery", "exists (select 1)", StudioActionOutcome.Refused, "refused by the guard", capability: null, refusedBy: StudioCapability.RunSql);

        var page = context.Render<Activity>();

        var cells = page.FindAll("tbody tr td");
        cells[5].TextContent.Should().Contain("refused").And.NotContain("failed");
        cells[5].QuerySelector(".ms-chip.ms-chip-warning").Should().NotBeNull("the warning tone of the chip family");
        cells[5].QuerySelector(".ms-state-dot")!.ClassList.Should().NotContain("ms-state-error");
        cells[6].TextContent.Should().Be("RunSql", "the refusal's capability is data, and the column shows it");
    }

    /// <summary>
    /// What gates an entry is unchanged by #288: a console refusal filed under <c>RunSql</c> is hidden from a visitor the RunSql write policy refuses, as in 3.1.2, and listed for one it
    /// allows.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_refusal_filed_under_RunSql_is_listed_only_for_a_visitor_the_RunSql_policy_allows(bool policyAllows, bool listed)
    {
        using var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.Capabilities.RunSql = true;

        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record(
            "RunSql", "select secret from legacy.payroll", StudioActionOutcome.Refused, "refused", StudioCapability.RunSql, new StudioScope("default", "localhost.marten", null));

        context.AuthenticationState.SignIn("viewer");
        context.AuthorizationService.Allow(resource => resource.Capability != nameof(StudioCapability.RunSql) || policyAllows);

        var cells = context.Render<Activity>().TextOfAll("tbody tr td");

        if (listed)
        {
            cells.Should().Contain("select secret from legacy.payroll");
        }
        else
        {
            cells.Should().NotContain("select secret from legacy.payroll");
        }
    }

    [Fact]
    public async Task A_failure_is_not_drawn_as_a_refusal_and_the_filter_tells_the_two_apart()
    {
        using var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.Capabilities.RunSql = true;
        context.AuthenticationState.SignIn("viewer");
        context.AuthorizationService.Allow(_ => true);
        context.ActionLog.Record("RefusedOne", "a", StudioActionOutcome.Refused, "no", StudioCapability.RunSql);
        context.ActionLog.Record("FailedOne", "b", StudioActionOutcome.Failed, "it broke");

        var page = context.Render<Activity>();

        page.FindAll("tbody tr").Should().HaveCount(2);
        page.FindAll(".ms-chip-warning").Should().ContainSingle("only the refusal is a chip");
        page.Find("tbody tr:nth-child(1)").TextContent.Should().Contain("failed");

        await page.InvokeAsync(() => page.Find(".ms-activity-toolbar input").InputAsync("refused"));

        page.WaitForAssertion(() => page.FindAll("tbody tr").Should().ContainSingle().Which.TextContent.Should().Contain("RefusedOne"));
    }

    [Fact]
    public void The_newest_action_is_first()
    {
        using var context = new StudioComponentContext();
        Record(context, "ops", "First", StudioActionOutcome.Succeeded);
        Record(context, "ops", "Second", StudioActionOutcome.Succeeded);

        var page = context.Render<Activity>();

        page.TextOfAll("tbody tr").Should().HaveCount(2);
        page.Find("tbody tr").TextContent.Should().Contain("Second");
    }

    [Theory]
    [InlineData("Archive", 1)]
    [InlineData("ops", 1)]
    [InlineData("failed", 1)]
    [InlineData("succeeded", 1)]
    [InlineData("nothing like this", 0)]
    public async Task The_filter_matches_action_user_and_outcome(string filter, int expected)
    {
        using var context = new StudioComponentContext();
        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);
        Record(context, "viewer", "ArchiveStream", StudioActionOutcome.Failed);

        var page = context.Render<Activity>();
        await page.Find(".ms-search-filter").InputAsync(filter);

        // The box debounces, so the filtered render arrives shortly after the keystroke.
        page.WaitForAssertion(() => page.TextOfAll("tbody tr").Should().HaveCount(expected));
    }

    [Fact]
    public void Timestamps_are_rendered_in_the_selected_time_zone()
    {
        using var context = new StudioComponentContext();
        context.Preferences.SelectedTimeZoneId = TimeZoneInfo.Utc.Id;
        Record(context, "ops", "DeleteDocument", StudioActionOutcome.Succeeded);

        var page = context.Render<Activity>();

        page.Find("tbody tr td").TextContent.Trim().Should().EndWith("+00:00");
    }

    // A time zone change after the first render is drawn by the layout's cascaded display version, as it is on every page: ZoneChangeTests holds
    // it through the real layout, which is what moves it.

    // -------------------------------------------------------------------------------------------
    // The ring is process-wide, so what it shows is not
    // -------------------------------------------------------------------------------------------

    /// <summary>
    /// The one place in the studio where one visitor's actions can be read by another: the action ring is
    /// a singleton and every circuit writes into it. Every entry goes back through the per-store policy,
    /// against the store, database and tenant the action was aimed at — the same question that was asked
    /// before the action could have run in the first place.
    /// </summary>
    [Fact]
    public void An_action_against_a_store_the_visitor_may_not_see_is_not_listed()
    {
        using var context = new StudioComponentContext().WithPolicy("mine");
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record("MineAction", "customer/1", StudioActionOutcome.Succeeded, "done", capability: null, new StudioScope("mine", "localhost.marten", null));
        context.ActionLog.Record("TheirsAction", "customer/2", StudioActionOutcome.Succeeded, "done", capability: null, new StudioScope("theirs", "localhost.marten", null));

        var page = context.Render<Activity>();

        var actions = page.TextOfAll("tbody tr td");
        actions.Should().Contain("MineAction");
        actions.Should().NotContain("TheirsAction");
    }

    /// <summary>
    /// SEC-fix F2: a database-browser read names a non-Marten table and the columns a filter was on, and a SQL
    /// console run carries two hundred characters of its statement. The store policy says nothing about who may
    /// learn those, so a visitor the store policy allows and the write policy refuses read here what operators
    /// browsed. They are shown only to a visitor who may make that read: the capability on, and the write
    /// policy's yes with the capability named, against the entry's own scope.
    /// </summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void A_read_beyond_the_store_is_listed_only_for_a_visitor_who_may_make_it(bool capabilities, bool writePolicyAllows, bool listed)
    {
        using var context = ReadsBeyondTheStore(capabilities, writePolicyAllows);

        var cells = context.Render<Activity>().TextOfAll("tbody tr td");

        cells.Should().Contain("DeleteDocument", "an entry that is no read beyond the store is the store policy's alone");

        if (listed)
        {
            cells.Should().Contain("quartz.qrtz_triggers").And.Contain("select * from legacy.payroll");
            cells.Should().Contain("hr.salaries", "a store-policy refusal of a browser read is shown to a visitor who may browse");
        }
        else
        {
            cells.Should().NotContain("quartz.qrtz_triggers", "a browser read names a table the visitor may not browse")
                .And.NotContain("select * from legacy.payroll", "a console run carries the statement");
            cells.Should().NotContain(static x => x.Contains("grade", StringComparison.Ordinal), "nor the column the filter was on");
            cells.Should().NotContain("hr.salaries",
                "POLISH P2: a browser read the store policy refused names what was asked for, so it is under the capability too");
        }
    }

    /// <summary>
    /// Issue #22: an entry recorded under <c>ViewDefinitions</c> names the schema and object somebody asked a definition of,
    /// so it is shown to a visitor who may read definitions - <c>ViewDefinitions</c> on and its policy's yes, or
    /// <c>BrowseDatabase</c> on and its policy's yes, which implies it - and to nobody else. One recorded under
    /// <c>BrowseDatabase</c> stays <c>BrowseDatabase</c>'s: <c>ViewDefinitions</c> does not imply the rows.
    /// </summary>
    [Theory]
    [InlineData("ViewDefinitions", true, false, true, true, true)]
    [InlineData("ViewDefinitions", false, true, true, true, true)]
    [InlineData("ViewDefinitions", false, false, true, true, false)]
    [InlineData("ViewDefinitions", true, false, false, true, false)]
    [InlineData("ViewDefinitions", false, true, true, false, false)]
    [InlineData("ViewDefinitions", true, true, false, true, true)]
    [InlineData("BrowseDatabase", true, false, true, true, false)]
    [InlineData("BrowseDatabase", false, true, true, true, true)]
    public void A_definition_read_is_listed_for_a_visitor_either_way_in_admits_and_the_rows_only_for_BrowseDatabase(
        string recordedUnder,
        bool viewDefinitions,
        bool browseDatabase,
        bool viewDefinitionsPolicyAllows,
        bool browseDatabasePolicyAllows,
        bool listed)
    {
        using var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.Capabilities.ViewDefinitions = viewDefinitions;
        context.Options.Capabilities.BrowseDatabase = browseDatabase;

        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record(
            "Read database definition", "legacy.job_summary", StudioActionOutcome.Refused, "refused", Enum.Parse<StudioCapability>(recordedUnder),
            new StudioScope("default", "localhost.marten", null));

        context.AuthenticationState.SignIn("viewer");
        context.AuthorizationService.Allow(resource => resource.Capability switch
        {
            nameof(StudioCapability.ViewDefinitions) => viewDefinitionsPolicyAllows,
            nameof(StudioCapability.BrowseDatabase) => browseDatabasePolicyAllows,
            _ => true,
        });

        var cells = context.Render<Activity>().TextOfAll("tbody tr td");

        if (listed)
        {
            cells.Should().Contain("legacy.job_summary");
        }
        else
        {
            cells.Should().NotContain("legacy.job_summary");
        }
    }

    /// <summary>
    /// The Overview's recent activity is the same filter over the same ring (<see cref="StudioActivity.GetVisibleAsync" />):
    /// a visitor the write policy refuses the browser does not see an operator's reads there either.
    /// </summary>
    [Fact]
    public async Task The_overview_filters_reads_beyond_the_store_the_way_Activity_does()
    {
        using var context = ReadsBeyondTheStore(capabilities: true, writePolicyAllows: false);
        context.StoreInfo.WithStore();
        await context.ReadyAsync();

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => page.TextOfAll(".ms-overview-activity .ms-overview-list-name").Should().Equal("DeleteDocument"));
    }

    /// <summary>
    /// A ring holding a database-browser read and a SQL console run by an operator, and a document delete, read
    /// by a visitor the store policy allows everywhere - and the write policy as <paramref name="writePolicyAllows" /> says.
    /// </summary>
    private static StudioComponentContext ReadsBeyondTheStore(bool capabilities, bool writePolicyAllows)
    {
        var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.Capabilities.BrowseDatabase = capabilities;
        context.Options.Capabilities.RunSql = capabilities;
        context.Options.Capabilities.DeleteDocuments = true;

        context.AuthenticationState.SignIn("ops");
        var wholeDatabase = new StudioScope("default", "localhost.marten", null);

        context.ActionLog.Record(
            "Browse database rows", "quartz.qrtz_triggers", StudioActionOutcome.Succeeded,
            "Rows read with 1 filter term(s) on grade, sorted by (key) asc.", StudioCapability.BrowseDatabase, wholeDatabase);
        context.ActionLog.Record(
            "Run SQL", "select * from legacy.payroll", StudioActionOutcome.Succeeded, "12 rows", StudioCapability.RunSql, wholeDatabase);
        context.ActionLog.Record(
            "DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted", StudioCapability.DeleteDocuments, wholeDatabase);

        // POLISH P2: what DatabaseAccess records when the store policy refuses a browser read - the refused
        // name as the target, under BrowseDatabase (DatabaseAccessTests pins that it is recorded so).
        context.ActionLog.RecordScopeDenied(
            wholeDatabase, StudioComponentContext.StorePolicyName, "Open database object", "hr.salaries", StudioCapability.BrowseDatabase);

        context.AuthenticationState.SignIn("viewer");
        context.AuthorizationService.Allow(resource => resource.Capability is null || writePolicyAllows);

        return context;
    }

    // -------------------------------------------------------------------------------------------
    // POLISH P5 - one policy question per scope and capability per sweep, not two per entry
    // -------------------------------------------------------------------------------------------

    /// <summary>
    /// A full ring of browser reads about one database, read by a visitor behind both policies: the store
    /// policy and the write policy are each asked once for the sweep - two evaluations, where it was a
    /// thousand - and every entry is still kept.
    /// </summary>
    [Fact]
    public async Task A_full_ring_of_one_scope_costs_one_question_per_policy()
    {
        using var context = ReadsOfOneScope(entries: StudioActionLogService.MaxEntries, scopes: 1);
        context.AuthorizationService.Calls.Clear();

        List<StudioActionLogEntry> visible = await VisibleAsync(context);

        visible.Should().HaveCount(StudioActionLogService.MaxEntries);
        context.AuthorizationService.Calls.Should().HaveCount(2, "one store-policy question and one write-policy question");
        context.AuthorizationService.Calls.Select(static x => x.Resource.Capability).Should()
            .BeEquivalentTo([null, nameof(StudioCapability.BrowseDatabase)]);
    }

    /// <summary>
    /// The memory is per question, never per sweep alone: entries about three databases cost three questions of
    /// each policy, and a database the write policy refuses is still refused on every one of its entries.
    /// </summary>
    [Fact]
    public async Task Each_scope_is_asked_once_and_answered_for_itself()
    {
        using var context = ReadsOfOneScope(entries: 300, scopes: 3);
        context.AuthorizationService.Allow(static resource => resource.Capability is null || resource.DatabaseIdentifier != "db-1");
        context.AuthorizationService.Calls.Clear();

        List<StudioActionLogEntry> visible = await VisibleAsync(context);

        context.AuthorizationService.Calls.Should().HaveCount(6, "three scopes, two policies each");
        visible.Should().HaveCount(200).And.OnlyContain(static x => x.DatabaseScope()!.DatabaseId != "db-1");
    }

    /// <summary>And the next sweep asks again: a policy's answer may have changed, and nothing outlives the sweep.</summary>
    [Fact]
    public async Task A_second_sweep_asks_again()
    {
        using var context = ReadsOfOneScope(entries: 50, scopes: 1);
        context.AuthorizationService.Calls.Clear();

        (await VisibleAsync(context)).Should().HaveCount(50);

        context.AuthorizationService.DenyEverything();

        (await VisibleAsync(context)).Should().BeEmpty("the refusal is read on the next sweep, not remembered past the last one");
        context.AuthorizationService.Calls.Should().HaveCount(3, "two questions for the first sweep, then the store policy's no");
    }

    private static StudioComponentContext ReadsOfOneScope(int entries, int scopes)
    {
        var context = new StudioComponentContext();
        context.Options.StoreAuthorizationPolicy = StudioComponentContext.StorePolicyName;
        context.Options.WriteAuthorizationPolicy = "MartenWrite";
        context.Options.Capabilities.BrowseDatabase = true;
        context.AuthenticationState.SignIn("ops");

        for (int i = 0; i < entries; i++)
        {
            context.ActionLog.Record(
                "Browse database rows", "quartz.qrtz_triggers", StudioActionOutcome.Succeeded, "Rows read.", StudioCapability.BrowseDatabase,
                new StudioScope("default", "db-" + (i % scopes), null));
        }

        context.AuthenticationState.SignIn("viewer");
        return context;
    }

    private static ValueTask<List<StudioActionLogEntry>> VisibleAsync(StudioComponentContext context) =>
        context.ActivityRing.GetVisibleAsync(cancellationToken: Xunit.TestContext.Current.CancellationToken);

    [Fact]
    public void With_no_store_policy_configured_nothing_is_filtered_out()
    {
        using var context = new StudioComponentContext();
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record("MineAction", "customer/1", StudioActionOutcome.Succeeded, "done", capability: null, new StudioScope("mine", "localhost.marten", null));
        context.ActionLog.Record("TheirsAction", "customer/2", StudioActionOutcome.Succeeded, "done", capability: null, new StudioScope("theirs", "localhost.marten", null));

        var actions = context.Render<Activity>().TextOfAll("tbody tr td");

        actions.Should().Contain("MineAction").And.Contain("TheirsAction");
    }

    /// <summary>
    /// Rows are keyed by the ring's sequence number, not by the entry: the entry is a record with value
    /// equality, so two identical actions collide on one key and the renderer reuses the wrong row.
    /// </summary>
    [Fact]
    public void Two_identical_actions_are_two_rows()
    {
        using var context = new StudioComponentContext();
        context.AuthenticationState.SignIn("ops");
        context.ActionLog.Record("DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted");
        context.ActionLog.Record("DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted");

        context.Render<Activity>().TextOfAll("tbody tr").Should().HaveCount(2);
    }
}
