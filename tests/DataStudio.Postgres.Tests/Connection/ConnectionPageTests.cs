using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Components.Pages.Database;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Tests.Components;

using static DataStudio.Postgres.Tests.Connection.ConnectionTestFacts;
using DataStudio.Database.Components.Pages;

namespace DataStudio.Postgres.Tests.Connection;

/// <summary>
/// Database › Connection (NP3): each section, the two gates' states, the toggle and what it remembers, the cards that link to rows,
/// what the copy buttons copy, and the Overview's line. The service is faked; the model is the real builder's over stated facts.
/// </summary>
public sealed class ConnectionPageTests
{
    private const string Policy = "Host=db.example;Database=app;Username=svc;SSL Mode=Prefer;Maximum Pool Size=100";

    private static ConnectionPageView DefaultView(SessionDetailsAccess? activity = null, HealthReport? report = null) =>
        View(Facts(Policy, Observed()), report, activity ?? GateClosed);

    private static async Task<PostgresComponentContext> ContextAsync(ConnectionPageView view, ConnectionApplicationsView? applications = null)
    {
        PostgresComponentContext context = new();
        context.Connection.View = view;

        if (applications is not null)
        {
            context.Connection.Applications = applications;
        }

        return await context.ReadyAsync();
    }

    private static IRenderedComponent<ConnectionPage> Open(PostgresComponentContext context)
    {
        IRenderedComponent<ConnectionPage> page = context.Render<ConnectionPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());
        return page;
    }

    // -------------------------------------------------------------------------------------------------
    // The sections
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_page_draws_the_strip_then_the_sections_an_admin_reads_in_order()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-page-title").TextContent.Should().Be("Connection");
        page.FindAll("h2.ms-section-title").Select(static x => x.TextContent.Trim().Split('\n')[0].Trim())
            .Should().Equal("Worth a look", "Settings", "Compare a connection string", "What the server saw", "This application's sessions", "Not visible from here");

        page.FindAll(".ms-fact-line .ms-fact .ms-fact-label").Select(static x => x.TextContent)
            .Should().Equal("Server", "Database", "Role", "TLS", "Pool", "Npgsql", "Platform");
        page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "TLS").TextContent
            .Should().Contain("encrypted, not verified", "the words carry the meaning, there is no colour to repeat it");
        page.FindAll(".ms-fact-line a").Should().OnlyContain(static x => x.GetAttribute("href")!.Contains('#'), "each fact links to its detail");
        page.Markup.Should().Contain("Read ").And.Contain("Show SQL for what the server saw");
    }

    /// <summary>
    /// 1.2-NAV N9: an address with <c>#conn-…</c> reveals what it names once the page is drawn, once. The page's content arrives after
    /// its first render, so the browser's own look for the fragment (on the document load) finds nothing, and a client-side navigation
    /// has no document load at all.
    /// </summary>
    [Theory]
    [InlineData("#conn-marten", "conn-marten")]
    [InlineData("#conn-row-host", "conn-row-host")]
    [InlineData("#conn-cmp-row-Host", "conn-cmp-row-Host")]
    public async Task A_fragment_the_page_names_is_scrolled_to_once_after_the_view_is_drawn(string fragment, string id)
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        FoundElement(context);
        context.Navigate("studio/postgres/database/connection" + fragment);

        IRenderedComponent<ConnectionPage> page = Open(context);

        page.WaitForAssertion(() => ScrollInvocations(context).Should().ContainSingle());
        ScrollInvocations(context)[0].Arguments.Should().Equal([id]);

        await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        ScrollInvocations(context).Should().ContainSingle("a read that redraws the page does not scroll the visitor back");
    }

    [Theory]
    [InlineData("")]
    [InlineData("#elsewhere")]
    [InlineData("#finding-x")]
    public async Task No_fragment_or_one_the_page_does_not_own_scrolls_nothing(string fragment)
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.Navigate("studio/postgres/database/connection" + fragment);

        IRenderedComponent<ConnectionPage> page = Open(context);
        await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        ScrollInvocations(context).Should().BeEmpty("only an id the page itself draws (conn-…) goes to the script");
    }

    /// <summary>The script found the element the address names (it answers <c>true</c>): the address is spent. Without this the browser's script is not there and answers <c>false</c>, an element not found.</summary>
    private static void FoundElement(PostgresComponentContext context) =>
        context.JSInterop.Setup<bool>("martenStudio.health.revealFinding", _ => true).SetResult(true);

    private static List<Bunit.JSRuntimeInvocation> ScrollInvocations(PostgresComponentContext context) =>
        [.. context.JSInterop.Invocations.Where(static x => x.Identifier == "martenStudio.health.revealFinding")];

    [Fact]
    public async Task Each_fact_links_to_a_row_or_section_the_page_has()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        foreach (IElement link in page.FindAll(".ms-fact-line a"))
        {
            string id = Uri.UnescapeDataString(link.GetAttribute("href")![(link.GetAttribute("href")!.IndexOf('#', StringComparison.Ordinal) + 1)..]);
            page.FindAll("#" + id).Should().NotBeEmpty("the fact " + link.TextContent + " links to #" + id);
        }
    }

    [Fact]
    public async Task With_nothing_to_say_the_block_says_nothing_to_change()
    {
        ConnectionPageView view = View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed()));
        await using PostgresComponentContext context = await ContextAsync(view);
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-conn-nothing").TextContent.Should().Be("Nothing to change.");
        page.FindAll(".ms-conn-worth .ms-tab-count").Should().OnlyContain(static x => !x.TextContent.Contains("finding", StringComparison.Ordinal), "no findings are counted; the notes may be");
    }

    [Fact]
    public async Task Findings_a_visitor_is_not_shown_are_counted_and_the_block_does_not_claim_there_are_none()
    {
        ConnectionPageView view = View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed()), Report(3, "They need Capabilities.ViewDatabaseActivity."));
        await using PostgresComponentContext context = await ContextAsync(view);
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-conn-nothing").TextContent.Should().Be("Nothing to change among what you are shown.");
        page.Find(".ms-conn-withheld").TextContent.Should().Contain("3 findings").And.Contain("Capabilities.ViewDatabaseActivity");
    }

    [Fact]
    public async Task A_finding_is_a_card_with_its_severity_its_code_its_remedy_and_a_link_to_the_health_page()
    {
        HealthReport report = Report(0, null, Finding("S11", HealthSeverity.Warning, "The server's certificate is not verified"));
        await using PostgresComponentContext context = await ContextAsync(DefaultView(report: report));
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement card = page.Find("details#conn-card-finding-s11");
        card.HasAttribute("open").Should().BeFalse("a finding is one line, and opens in place");
        card.QuerySelector(".ms-finding-summary")!.TextContent.Should().Be("The server's certificate is not verified");
        card.QuerySelector(".ms-finding-severity")!.TextContent.Should().Be("Warning", "the severity is a word, not colour alone");
        card.QuerySelector(".ms-finding-code")!.TextContent.Should().Be("S11");
        card.QuerySelector(".ms-health-remedy-code")!.TextContent.Should().Be("opts.Something = true;");
        card.QuerySelector(".ms-health-link a")!.GetAttribute("href").Should().Contain("health").And.EndWith("#finding-s11");
        card.ClassList.Should().Contain("ms-finding-warning");
        page.Find(".ms-conn-worth .ms-tab-count").TextContent.Should().StartWith("1 finding", "the finding says what the page's own certificate hint would, so the hint is left out");
        page.FindAll("#conn-card-hint-tls").Should().BeEmpty();
    }

    [Fact]
    public async Task A_hint_is_a_card_with_every_form_of_its_fix_and_the_copy_buttons_copy_exactly_what_is_shown()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement card = page.Find("details#conn-card-hint-tls");
        card.QuerySelector(".ms-finding-severity")!.TextContent.Should().Be("Hint", "a word, not colour alone");
        card.QuerySelectorAll(".ms-health-remedy-title").Select(static x => x.TextContent).Should().Equal("Connection string", "NpgsqlDataSourceBuilder");

        string[] shown = [.. card.QuerySelectorAll(".ms-health-remedy-code").Select(static x => x.TextContent)];
        shown[0].Should().StartWith("SSL Mode=VerifyFull");
        shown[1].Should().Contain("SslMode.VerifyFull");

        IReadOnlyList<IRenderedComponent<CopyButton>> buttons = page.FindComponents<CopyButton>();
        buttons.Select(static x => x.Instance.Value).Should().Contain(shown, "what the button puts on the clipboard is what the block shows");
        buttons.Select(static x => x.Instance.Label).Should().Contain("Copy Connection string (TLS)").And.Contain("Copy NpgsqlDataSourceBuilder (TLS)");
    }

    [Fact]
    public async Task A_card_anchors_to_the_rows_it_is_about_and_each_row_links_back_to_its_card()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll("#conn-card-hint-tls .ms-conn-about-link").Select(static x => x.TextContent).Should().Contain(["SSL Mode", "Root Certificate"]);
        page.FindAll("#conn-card-hint-tls .ms-conn-about-link").Select(static x => x.GetAttribute("href")!)
            .Should().Contain(static x => x.EndsWith("#conn-row-ssl-mode", StringComparison.Ordinal));
        page.FindAll("tr#conn-row-ssl-mode").Should().ContainSingle();

        IElement marker = page.Find("tr#conn-row-ssl-mode a.ms-conn-advice");
        marker.TextContent.Should().Be("advice", "text, not an icon");
        marker.GetAttribute("href").Should().EndWith("#conn-card-hint-tls");
        marker.GetAttribute("aria-label").Should().Contain("SSL Mode").And.Contain("The server's certificate is not verified");
    }

    [Fact]
    public async Task A_note_is_good_to_know_and_not_a_thing_worth_a_look()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false))));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-conn-nothing").TextContent.Should().Be("Nothing to change.");
        IElement folded = page.Find("details.ms-collapsible[data-ms-remember='postgres/connection/notes']");
        folded.QuerySelector(".ms-collapsible-title")!.TextContent.Should().Be("Good to know");
        folded.HasAttribute("open").Should().BeFalse("context that is not advice is detail on request");
        folded.QuerySelectorAll("details.ms-finding-row").Select(static x => x.QuerySelector(".ms-finding-severity")!.TextContent).Should().OnlyContain(static x => x == "Note");
        folded.QuerySelectorAll("details.ms-finding-row").Select(static x => x.Id).Should().Contain("conn-card-hint-local");
        page.FindAll("#conn-card-hint-enlist").Should().BeEmpty("that note is for the all-settings view");
    }

    [Fact]
    public async Task A_finding_muted_in_this_browser_is_not_drawn_and_is_counted_in_a_line()
    {
        HealthReport report = Report(0, null, Finding("S11", HealthSeverity.Warning, "The server's certificate is not verified"));
        await using PostgresComponentContext context = await ContextAsync(DefaultView(report: report));
        await context.Services.GetRequiredService<HealthMutes>().SetAsync(context.JSInterop.JSRuntime, report.Findings[0].MuteKey, true, Xunit.TestContext.Current.CancellationToken);

        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll("#conn-card-finding-s11").Should().BeEmpty();
        page.Find(".ms-conn-worth").TextContent.Should().Contain("1 finding muted in this browser");
    }

    [Fact]
    public async Task A_finding_the_host_accepted_is_a_line_and_no_card()
    {
        HealthReport report = Report(0, null, Finding("S11", HealthSeverity.Warning, "The server's certificate is not verified", accepted: true));
        await using PostgresComponentContext context = await ContextAsync(DefaultView(report: report));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll("#conn-card-finding-s11").Should().BeEmpty();
        page.Find(".ms-conn-worth").TextContent.Should().Contain("1 finding accepted by the host");
    }

    // -------------------------------------------------------------------------------------------------
    // The settings table and its toggle
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_settings_are_grouped_by_category_each_in_a_labelled_scroll_region_with_the_four_columns()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll(".ms-conn-group-button").Select(static x => x.TextContent).Should().Contain(static x => x.Contains("Pooling", StringComparison.Ordinal));
        page.FindAll(".ms-conn-table thead th").Select(static x => x.TextContent).Distinct().Should().Equal("Setting", "In effect", "From", "Default");
        page.FindAll("table.ms-table").Should().OnlyContain(static x => x.ParentElement!.ClassList.Contains("ms-table-scroll"), "D25");
        page.FindAll(".ms-table-scroll").Should().OnlyContain(static x => x.GetAttribute("role") == "region" && !string.IsNullOrEmpty(x.GetAttribute("aria-label")));
    }

    [Fact]
    public async Task A_row_shows_the_value_the_from_badge_the_default_and_the_builder_property_in_a_tooltip()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement row = page.Find("tr#conn-row-maximum-pool-size");
        row.QuerySelector("th")!.GetAttribute("title").Should().Be("NpgsqlConnectionStringBuilder.MaxPoolSize");
        row.QuerySelector(".ms-conn-value")!.TextContent.Should().Contain("100").And.Contain("The same as the default");
        row.QuerySelector(".ms-conn-from")!.TextContent.Should().Be("connection string");
        row.QuerySelector(".ms-conn-default")!.TextContent.Should().Be("100");
        page.Find("tr#conn-row-password .ms-conn-value").TextContent.Should().Contain("not visible: Npgsql removes it");
    }

    [Fact]
    public async Task The_toggle_is_on_by_default_hides_defaults_and_shows_them_when_turned_off_and_remembers_the_choice()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement toggle = page.Find("button.ms-conn-toggle");
        toggle.TextContent.Trim().Should().Be("Only what differs from the default");
        toggle.GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll("tr#conn-row-connection-pruning-interval").Should().BeEmpty("it is at its default");
        page.FindAll("tr#conn-row-host").Should().ContainSingle("the rows that say what the application connects with stay");

        await toggle.ClickAsync();

        page.WaitForAssertion(() => page.FindAll("tr#conn-row-connection-pruning-interval").Should().ContainSingle());
        page.Find("button.ms-conn-toggle").GetAttribute("aria-pressed").Should().Be("false");
        page.Find("#conn-card-hint-enlist").QuerySelector(".ms-finding-severity")!.TextContent.Should().Be("Note", "the ambient-transaction note belongs to this view");

        context.JSInterop.Invocations.Should().Contain(static x => x.Identifier == "martenStudio.prefs.set"
            && x.Arguments.Count == 2 && (string?) x.Arguments[0] == "ms_conn_only_differs" && (string?) x.Arguments[1] == "0");
    }

    [Fact]
    public async Task A_browser_that_remembered_all_settings_starts_with_them_and_a_closed_group_stays_closed()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.JSInterop.Setup<string?>("martenStudio.prefs.get", static x => x.Arguments.Count == 1 && (string?) x.Arguments[0] == "ms_conn_only_differs").SetResult("0");
        context.JSInterop.Setup<string?>("martenStudio.prefs.get", static x => x.Arguments.Count == 1 && (string?) x.Arguments[0] == "ms_conn_collapsed").SetResult("Pooling");

        IRenderedComponent<ConnectionPage> page = Open(context);

        page.WaitForAssertion(() => page.Find("button.ms-conn-toggle").GetAttribute("aria-pressed").Should().Be("false"));
        page.FindAll("tr#conn-row-connection-pruning-interval").Should().BeEmpty("its group is closed");
        page.FindAll(".ms-conn-group-button").Single(static x => x.TextContent.Contains("Pooling", StringComparison.Ordinal))
            .GetAttribute("aria-expanded").Should().Be("false");

        await page.FindAll(".ms-conn-group-button").Single(static x => x.TextContent.Contains("Pooling", StringComparison.Ordinal)).ClickAsync();

        page.WaitForAssertion(() => page.FindAll("tr#conn-row-connection-pruning-interval").Should().ContainSingle());
        context.JSInterop.Invocations.Should().Contain(static x => x.Identifier == "martenStudio.prefs.set" && (string?) x.Arguments[0] == "ms_conn_collapsed");
    }

    [Fact]
    public async Task A_browser_that_refuses_to_remember_is_drawn_the_default()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.JSInterop.SetupVoid("martenStudio.prefs.set", _ => true).SetException(new Microsoft.JSInterop.JSException("storage refused"));

        IRenderedComponent<ConnectionPage> page = Open(context);
        await page.Find("button.ms-conn-toggle").ClickAsync();

        // The choice lasts for the page even when the browser cannot keep it.
        page.WaitForAssertion(() => page.Find("button.ms-conn-toggle").GetAttribute("aria-pressed").Should().Be("false"));
    }

    // -------------------------------------------------------------------------------------------------
    // What the server saw, what no page can see, and the slot
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task What_the_server_saw_says_whose_connection_it_is_before_it_shows_anything()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement section = page.Find("#conn-observed");
        section.QuerySelector(".ms-conn-note")!.TextContent.Should().Contain("studio's own connection").And.Contain("same pool");
        section.QuerySelectorAll("dt").Select(static x => x.TextContent).Should().Contain(["Logged in as", "Database", "statement_timeout"]);
    }

    [Fact]
    public async Task A_server_that_could_not_be_asked_is_a_sentence_and_the_rest_of_the_page_stands()
    {
        ConnectionPageView view = View(Facts(Policy, observed: null, observedNotRead: "the connection read failed (SQLSTATE 28P01)"));
        await using PostgresComponentContext context = await ContextAsync(view);
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find("#conn-observed .ms-conn-unavailable").TextContent.Should().Contain("28P01");
        page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "TLS").TextContent.Should().Contain("not read");
        page.FindAll("#conn-settings").Should().ContainSingle();
    }

    [Fact]
    public async Task What_no_page_can_see_is_short_and_there()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll("#conn-not-visible dt").Select(static x => x.TextContent).Should().Contain(["Passwords supplied by code", "The default password file"]);
    }

    // -------------------------------------------------------------------------------------------------
    // UX-FIX-A
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_small_print_of_not_visible_from_here_is_a_closed_details_with_a_one_line_summary()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement details = page.Find("#conn-not-visible details.ms-conn-disclosure");
        details.HasAttribute("open").Should().BeFalse("closed by default");
        page.Find("#conn-not-visible > h2.ms-section-title").TextContent.Should().Be("Not visible from here");
        details.QuerySelector("summary")!.TextContent.Trim().Should().Be(
            "Not in the connection string, so not shown: password providers, certificate callbacks, logging and tracing, type mappings "
            + "and a script per connection (all set in code on the NpgsqlDataSourceBuilder), and the default password file");
        details.QuerySelectorAll("dt").Should().HaveCount(6, "the content is still all there, for whoever opens it");
    }

    // The platform opens and closes the <details>; the component follows its `toggle` event and asks the element whether it is open.
    private static Task ToggledAsync(IRenderedComponent<ConnectionPage> page) =>
        page.Find("#conn-not-visible details").TriggerEventAsync("ontoggle", EventArgs.Empty);

    private static void ElementSays(PostgresComponentContext context, bool open) =>
        context.JSInterop.Setup<bool>("martenStudio.disclosure.isOpen", static _ => true).SetResult(open);

    private static IEnumerable<string?> Remembered(PostgresComponentContext context) =>
        context.JSInterop.Invocations
            .Where(static x => x.Identifier == "martenStudio.prefs.set" && x.Arguments.Count == 2 && (string?) x.Arguments[0] == "ms_conn_not_visible_open")
            .Select(static x => (string?) x.Arguments[1]);

    [Fact]
    public async Task A_disclosure_the_browser_opens_itself_is_followed_and_remembered_as_open()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        ElementSays(context, true);

        IRenderedComponent<ConnectionPage> page = Open(context);
        page.Find("#conn-not-visible details").HasAttribute("open").Should().BeFalse();

        await ToggledAsync(page);

        page.WaitForAssertion(() => page.Find("#conn-not-visible details").HasAttribute("open").Should().BeTrue());
        Remembered(context).Should().Equal("1");
    }

    [Fact]
    public async Task A_disclosure_the_browser_closes_is_followed_and_remembered_as_closed_and_a_remembered_open_starts_open()
    {
        await using PostgresComponentContext remembered = await ContextAsync(DefaultView());
        remembered.JSInterop.Setup<string?>("martenStudio.prefs.get", static x => x.Arguments.Count == 1 && (string?) x.Arguments[0] == "ms_conn_not_visible_open").SetResult("1");

        IRenderedComponent<ConnectionPage> page = Open(remembered);
        page.WaitForAssertion(() => page.Find("#conn-not-visible details").HasAttribute("open").Should().BeTrue());

        // The element is shut by the browser: asked, it says so (a loose JS runtime answers false).
        await ToggledAsync(page);

        page.WaitForAssertion(() => page.Find("#conn-not-visible details").HasAttribute("open").Should().BeFalse());
        Remembered(remembered).Should().Equal("0");
    }

    [Fact]
    public async Task The_toggle_event_the_components_own_render_raises_changes_and_remembers_nothing()
    {
        await using PostgresComponentContext remembered = await ContextAsync(DefaultView());
        remembered.JSInterop.Setup<string?>("martenStudio.prefs.get", static x => x.Arguments.Count == 1 && (string?) x.Arguments[0] == "ms_conn_not_visible_open").SetResult("1");
        ElementSays(remembered, true);

        IRenderedComponent<ConnectionPage> page = Open(remembered);
        page.WaitForAssertion(() => page.Find("#conn-not-visible details").HasAttribute("open").Should().BeTrue());

        await ToggledAsync(page);

        page.Find("#conn-not-visible details").HasAttribute("open").Should().BeTrue();
        Remembered(remembered).Should().BeEmpty("the element and the component already agree");
    }

    [Fact]
    public async Task A_browser_that_refuses_to_remember_the_disclosure_still_opens_it_for_the_page()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        ElementSays(context, true);
        context.JSInterop.SetupVoid("martenStudio.prefs.set", _ => true).SetException(new Microsoft.JSInterop.JSException("storage refused"));

        IRenderedComponent<ConnectionPage> page = Open(context);
        await ToggledAsync(page);

        page.WaitForAssertion(() => page.Find("#conn-not-visible details").HasAttribute("open").Should().BeTrue());
    }

    [Fact]
    public async Task The_settings_table_keeps_its_table_roles_for_assistive_technology_where_the_cards_are_blocks()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        // Safari drops the semantics of a table whose parts are display: block (the phone's stacked cards), so they are said outright.
        IElement table = page.Find("table.ms-conn-settings-table");
        table.GetAttribute("role").Should().Be("table");
        table.QuerySelector("thead")!.GetAttribute("role").Should().Be("rowgroup");
        table.QuerySelector("tbody")!.GetAttribute("role").Should().Be("rowgroup");
        table.QuerySelectorAll("tr").Should().OnlyContain(static x => x.GetAttribute("role") == "row");
        table.QuerySelectorAll("thead th").Should().OnlyContain(static x => x.GetAttribute("role") == "columnheader");
        table.QuerySelectorAll("tbody th").Should().OnlyContain(static x => x.GetAttribute("role") == "rowheader");
        table.QuerySelectorAll("tbody td").Should().OnlyContain(static x => x.GetAttribute("role") == "cell");
    }

    [Fact]
    public async Task The_worth_a_look_count_says_findings_and_notes_when_there_are_notes_and_stays_a_number_when_there_are_none()
    {
        ConnectionPageView withNotes = View(
            Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false, clientAddress: null)),
            Report(0, null, Finding("C16", HealthSeverity.Warning, "Idle pooled connections may be ended first")));
        int notes = withNotes.Notes.Count(static x => !x.AllSettingsOnly);

        notes.Should().BeGreaterThan(0);

        await using PostgresComponentContext context = await ContextAsync(withNotes);
        IRenderedComponent<ConnectionPage> page = Open(context);

        int findings = withNotes.Cards.Count(static x => x.Finding is not null);

        page.Find("#conn-worth-count").TextContent.Should().Be(ConnectionPageBuilder.CountLabel(findings, withNotes.Cards.Count - findings, notes));
        page.Find("#conn-worth-count").TextContent.Should().Contain(" · ").And.Contain("finding");
        page.Find("#conn-worth-count").TextContent.Should().Contain("1 finding").And.NotContain("1 findings", "a hint is not a finding");

        // No notes at all: the count is the plain number it always was.
        ConnectionPageView noNotes = View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed()), Report(0, null, Finding("C16", HealthSeverity.Warning, "x"))) with { Notes = [] };
        await using PostgresComponentContext none = await ContextAsync(noNotes);
        IRenderedComponent<ConnectionPage> plain = Open(none);

        plain.FindAll("#conn-worth-count").Should().BeEmpty();
        plain.Find(".ms-conn-worth .ms-tab-count").TextContent.Should().Be("1");
    }

    [Fact]
    public async Task The_notice_for_findings_a_visitor_may_not_see_is_a_sentence_and_count_aware()
    {
        string policy = DataStudio.Database.Services.Health.HealthService.ActivityPolicyRefusal;

        await using PostgresComponentContext one = await ContextAsync(View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed()), Report(1, policy)));
        Open(one).Find(".ms-conn-withheld").TextContent.Should().Be("1 finding is hidden because your account may not see activity on this database.");

        await using PostgresComponentContext two = await ContextAsync(View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed()), Report(2, policy)));
        Open(two).Find(".ms-conn-withheld").TextContent.Should().Be("2 findings are hidden because your account may not see activity on this database.");
    }

    [Fact]
    public async Task A_finding_with_an_explanation_shows_it_above_the_text_to_copy_and_the_copy_is_the_one_line()
    {
        HealthReportFinding plain = Finding("S05", HealthSeverity.Warning, "Connections reach Postgres unencrypted");
        HealthReportFinding s05 = plain with
        {
            Finding = plain.Finding with { Remedy = new HealthRemedy("SSL Mode=VerifyFull", UnencryptedConnectionCheckText(serverOff: true)) },
        };

        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=db.example;SSL Mode=Prefer", Observed(ssl: false)), Report(0, null, s05)));
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement fix = page.Find("#conn-card-finding-s05 .ms-conn-fix");
        fix.QuerySelector(".ms-conn-fix-note")!.TextContent.Should().StartWith("1. Enable TLS on the server (ssl = on with a certificate; on a managed platform it is usually on already).\n2. Then set SSL Mode=VerifyFull");
        fix.QuerySelector(".ms-health-remedy-code")!.TextContent.Should().Be("SSL Mode=VerifyFull");
        page.FindComponents<CopyButton>().Select(static x => x.Instance.Value).Should().Contain("SSL Mode=VerifyFull");
    }

    private static string UnencryptedConnectionCheckText(bool serverOff) =>
        DataStudio.Postgres.Services.Health.Checks.UnencryptedConnectionCheck.RemedyText(serverOff, "the data source");

    [Fact]
    public async Task Every_group_table_has_the_same_four_columns_and_labels_its_cells_for_the_stacked_card()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IReadOnlyList<IElement> tables = page.FindAll("table.ms-conn-settings-table");

        tables.Count.Should().BeGreaterThan(1, "there is more than one group");

        foreach (IElement table in tables)
        {
            table.QuerySelectorAll("colgroup > col").Select(static x => x.ClassName).Should().Equal(
                "ms-conn-col-setting", "ms-conn-col-effect", "ms-conn-col-from", "ms-conn-col-default");
            table.ParentElement!.ClassList.Should().Contain("ms-table-scroll", "D25: the scroll region is the floor at desktop widths");

            foreach (IElement row in table.QuerySelectorAll("tbody tr"))
            {
                row.QuerySelectorAll("td").Select(static x => x.GetAttribute("data-label")).Should().Equal("In effect", "From", "Default");
                row.QuerySelector("th")!.ClassList.Should().Contain("ms-conn-keyword");
            }
        }
    }

    [Fact]
    public async Task The_tls_fact_for_a_loopback_host_behind_a_container_network_says_so_in_words()
    {
        ConnectionPageView view = View(Facts("Host=localhost;Port=5432;Database=app;Username=svc", Observed(ssl: false, clientAddress: "172.17.0.1")));
        await using PostgresComponentContext context = await ContextAsync(view);
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement tile = page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "TLS");
        tile.QuerySelector(".ms-fact-value")!.TextContent.Trim().Should().Be("not encrypted · the server sees a TCP peer (likely a container network)", "the words carry the warning: a fact has no tone");
        page.Markup.Should().NotContain("172.17.0.1", "the address is never printed");
    }

    [Fact]
    public async Task The_overviews_line_says_the_same_words_as_the_tile()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=db.example", Observed(ssl: false)), Report()));

        IRenderedComponent<ConnectionGlanceLine> line = context.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));

        line.WaitForAssertion(() => Normalize(line.Find(".ms-overview-connection").TextContent).Should().StartWith("Connection: TLS not encrypted · the server sees a TCP peer"));
    }

    [Fact]
    public async Task A_variable_npgsql_9_does_not_read_is_noted_on_its_row_and_the_row_stays_in_the_default_view()
    {
        ConnectionSettings settings = NpgsqlSettingsReader.Read("Host=db.example;Database=app", new ConnectionReadContext
        {
            Environment = new FakeEnvironment(("PGAPPNAME", "S3NT1NEL-app")),
            NpgsqlMajor = 9,
        });
        ConnectionFacts facts = Facts("Host=db.example;Database=app", Observed()) with { Settings = settings };

        await using PostgresComponentContext context = await ContextAsync(View(facts));
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement row = page.Find("tr#conn-row-application-name");
        row.QuerySelector(".ms-conn-row-note")!.TextContent.Should().Be("PGAPPNAME is set, but Npgsql 9 does not read it (Npgsql 10 does): set Application Name in the connection string.");
        page.Markup.Should().NotContain("S3NT1NEL");
    }

    [Fact]
    public async Task The_contributors_slot_is_empty_in_postgres_studio_and_drawn_when_a_studio_fills_it()
    {
        await using PostgresComponentContext empty = await ContextAsync(DefaultView());
        Open(empty).FindAll(".ms-conn-contributed").Should().BeEmpty();

        ConnectionContribution contribution = new()
        {
            Sections =
            [
                new(
                    "conn-marten",
                    "Marten",
                    "What the store adds.",
                    [new("UseStickyConnectionLifetimes", "false")],
                    [new("conn-card-marten", ConnectionCardKind.Contributed, "Marten's timeout wins", "text", ["MARTEN"], [], [new("StoreOptions", "options.CommandTimeout = 30;")])]),
            ],
        };

        await using PostgresComponentContext filled = await ContextAsync(View(Facts(Policy, Observed()), contributions: contribution));
        IRenderedComponent<ConnectionPage> page = Open(filled);

        page.Find("#conn-marten h2").TextContent.Should().Be("Marten");
        page.Find("#conn-marten dt").TextContent.Should().Be("UseStickyConnectionLifetimes");
        page.FindComponents<CopyButton>().Select(static x => x.Instance.Value).Should().Contain("options.CommandTimeout = 30;");
    }

    [Fact]
    public async Task A_contributor_that_repeats_a_label_an_id_or_a_fix_cannot_end_the_circuit()
    {
        ConnectionCard card(string id) => new(id, ConnectionCardKind.Contributed, "Advice", "text", ["X"], ["Command Timeout", "Command Timeout"], [new("StoreOptions", "a = 1;"), new("StoreOptions", "b = 2;")]);
        ConnectionContribution contribution = new()
        {
            Cards = [card("conn-card-dup"), card("conn-card-dup")],
            Sections =
            [
                new("conn-dup", "One", null, [new("Same", "1"), new("Same", "2")], [card("conn-card-dup")]),
                new("conn-dup", "Two", null, [], []),
            ],
        };

        await using PostgresComponentContext context = await ContextAsync(View(Facts(Policy, Observed()), contributions: contribution));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll(".ms-conn-contributed").Should().HaveCount(2);
        page.FindAll("#conn-dup, #conn-dup-2").Should().HaveCount(2, "the second section took another id");
        page.FindAll("dt").Count(static x => x.TextContent == "Same").Should().Be(2);
        page.FindAll("[id^='conn-card-dup']").Select(static x => x.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task The_lead_says_what_refresh_does_and_how_often_the_server_is_asked()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        Normalize(page.Find("#ms-about-postgres-connection .ms-conn-lead").TextContent).Should().Contain("Refresh shows the latest read; the server is asked at most once per health interval.");
    }

    [Fact]
    public async Task The_strip_calls_gssapi_encryption_encryption()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts(Policy, Observed(ssl: false, gssEncrypted: true))));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll(".ms-fact-line .ms-fact-label").Select(static x => x.TextContent).Should().Contain("Encryption").And.NotContain("TLS");
        page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "Encryption").TextContent.Should().Contain("GSSAPI");
    }

    [Fact]
    public async Task A_connection_string_that_could_not_be_read_is_an_alert_and_the_server_section_stays()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=db.example;Maximum Pool Size=not-a-number", Observed())));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-conn-unreadable").TextContent.Should().Contain("could not be read");
        page.FindAll("#conn-settings").Should().BeEmpty();
        page.FindAll("#conn-observed").Should().ContainSingle();
    }

    // -------------------------------------------------------------------------------------------------
    // The two gates
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_visitor_the_database_gate_refuses_sees_the_sentence_and_no_section()
    {
        ConnectionPageView refused = ConnectionPageView.Refused(ConnectionRefusal.StorePolicy, "Your account may not see how this application connects.");
        await using PostgresComponentContext context = await ContextAsync(refused);

        IRenderedComponent<ConnectionPage> page = context.Render<ConnectionPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-conn-refusal").Should().ContainSingle());

        page.Find(".ms-conn-refusal").TextContent.Should().Contain("may not see how this application connects");
        page.FindAll(".ms-section").Should().BeEmpty();
        page.FindAll(".ms-fact-line").Should().BeEmpty();
        context.Connection.ApplicationRequests.Should().BeEmpty("a refused visitor is asked nothing further");
        page.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: the refusal is the page's main content").Which.ClassList.Should().Contain("ms-conn-refusal");
    }

    /// <summary>UX3-POLISH-2 6: a read that fails draws its error as the page's one main content.</summary>
    [Fact]
    public async Task A_read_that_fails_draws_the_error_as_the_one_main_content()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.Connection.Failure = new InvalidOperationException("the read failed");

        IRenderedComponent<ConnectionPage> page = context.Render<ConnectionPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-error-alert").Should().ContainSingle());

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector(".ms-error-alert").Should().NotBeNull();
    }

    /// <summary>UX3-POLISH-2 6 (D55): a loading line carries no marker, because the browser tests wait on the marker as the sign that the page has loaded; the settled page has exactly one.</summary>
    [Fact]
    public async Task While_the_read_runs_there_is_no_main_content_and_once_it_ends_there_is_one()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.Connection.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IRenderedComponent<ConnectionPage> page = context.Render<ConnectionPage>();
        page.WaitForAssertion(() => context.Connection.Requests.Should().NotBeEmpty());

        page.FindAll(".ms-loading-spinner").Should().ContainSingle("the read is still running");
        page.FindAll("[data-ms-main]").Should().BeEmpty("a loading line is not a main content");

        context.Connection.Gate.SetResult();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());
        page.FindAll(".ms-loading-spinner").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }

    /// <summary>UX3-POLISH-2 6: with no database to read, the empty state is the page's one main content.</summary>
    [Fact]
    public async Task With_no_database_selected_the_empty_state_is_the_one_main_content()
    {
        PostgresComponentContext context = new();
        context.Options.SourceAuthorizationPolicy = "source-policy";
        context.AuthorizationService.Allow(static _ => false);
        await using PostgresComponentContext owned = await context.ReadyAsync();
        context.State.ActiveScope.Should().BeNull();

        IRenderedComponent<ConnectionPage> page = context.Render<ConnectionPage>();
        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Should().Be("No database selected"));

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public async Task A_visitor_short_of_the_activity_gate_sees_everything_else_and_a_sentence_naming_the_option()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView(GateClosed));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.FindAll("#conn-settings").Should().ContainSingle();
        page.FindAll("#conn-observed").Should().ContainSingle();
        page.Find("#conn-sessions .ms-capability-disabled").TextContent.Should().Contain("Capabilities.ViewDatabaseActivity");
        page.FindAll("#conn-sessions table").Should().BeEmpty();
        context.Connection.ApplicationRequests.Should().BeEmpty("a closed gate is never asked, so it refuses and audits nothing");
    }

    [Fact]
    public async Task A_policy_refusal_of_the_activity_gate_is_the_policys_sentence()
    {
        SessionDetailsAccess denied = new(true, false, false, DatabaseRefusal.WritePolicy, "Your account may not see who is using this database.");
        await using PostgresComponentContext context = await ContextAsync(DefaultView(denied));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find("#conn-sessions").TextContent.Should().Contain("not shown").And.Contain("may not see who is using this database");
        context.Connection.ApplicationRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task Through_the_activity_gate_the_sessions_are_listed_with_their_age_their_tls_and_links_to_sessions_and_holders()
    {
        ConnectionApplicationsView applications = new()
        {
            Role = "svc",
            MeasuredAt = new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero),
            ApplicationCount = 2,
            Rows =
            [
                new ConnectionApplicationRow("billing-api", 12, new DateTimeOffset(2026, 11, 3, 6, 0, 0, TimeSpan.Zero), 12, 12),
                new ConnectionApplicationRow(string.Empty, 2, null, 0, 0),
            ],
        };

        await using PostgresComponentContext context = await ContextAsync(DefaultView(GateOpen), applications);
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.WaitForAssertion(() => page.FindAll("#conn-sessions tbody tr").Should().HaveCount(2));
        string[] first = [.. page.FindAll("#conn-sessions tbody tr")[0].QuerySelectorAll("td").Select(static x => x.TextContent)];
        first[0].Should().Be("billing-api");
        first[1].Should().Be("12");
        first[3].Should().Be("12 of 12");

        string[] second = [.. page.FindAll("#conn-sessions tbody tr")[1].QuerySelectorAll("td").Select(static x => x.TextContent)];
        second[0].Should().Be("(none set)");
        second[2].Should().Contain("not visible to this role");
        second[3].Should().Be("not visible to this role");

        page.Find("#conn-sessions").TextContent.Should().Contain("How sure").And.Contain("svc");
        page.FindAll("#conn-sessions a").Select(static x => x.GetAttribute("href")!).Should().Contain(static x => x.Contains("database/sessions", StringComparison.Ordinal) && !x.Contains("view=", StringComparison.Ordinal))
            .And.Contain(static x => x.Contains("view=holders", StringComparison.Ordinal));
        context.Connection.ApplicationRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_failed_read_of_the_sessions_is_a_sentence_and_not_an_empty_table()
    {
        await using PostgresComponentContext context = await ContextAsync(
            DefaultView(GateOpen),
            ConnectionApplicationsView.Refused(DatabaseRefusal.Unavailable, "The role the studio reads as may not read the database's sessions (SQLSTATE 42501)."));
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.WaitForAssertion(() => page.Find("#conn-sessions .ms-conn-unavailable").TextContent.Should().Contain("42501"));
        page.FindAll("#conn-sessions table").Should().BeEmpty();
    }

    // -------------------------------------------------------------------------------------------------
    // The Overview's line
    // -------------------------------------------------------------------------------------------------

    private static ConnectionPageView TwoThings() => View(
        Facts("Host=db.example;SSL Mode=VerifyFull;Maximum Pool Size=100", Observed()),
        Report(0, null,
            Finding("C16", HealthSeverity.Warning, "Idle pooled connections may be ended first"),
            Finding("K08", HealthSeverity.Info, "The server ends idle sessions")));

    [Fact]
    public async Task The_overviews_line_says_tls_the_pool_and_how_many_things_are_worth_a_look_and_links_to_the_page()
    {
        await using PostgresComponentContext context = await ContextAsync(TwoThings());

        IRenderedComponent<ConnectionGlanceLine> line = context.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));

        line.WaitForAssertion(() => line.Find(".ms-overview-connection").TextContent.Should().Contain("Connection"));
        Normalize(line.Find(".ms-overview-connection").TextContent).Should().Be("Connection: TLS verified (VerifyFull) · pool 100 · 2 things worth a look");
        line.Find(".ms-overview-connection a").GetAttribute("href").Should().Contain("database/connection");
        context.Connection.GlanceRequests.Should().NotBeEmpty("the line asks for the glance, which shows no peak and so neither reads nor records one");
        context.Connection.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task The_overviews_line_calls_gssapi_encryption_encryption_and_not_tls()
    {
        await using PostgresComponentContext context = await ContextAsync(View(
            Facts("Host=db.example", Observed(ssl: false, gssEncrypted: true)),
            Report(),
            pool: null));

        IRenderedComponent<ConnectionGlanceLine> line = context.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));

        line.WaitForAssertion(() => Normalize(line.Find(".ms-overview-connection").TextContent).Should().StartWith("Connection: encrypted with GSSAPI (not TLS)"));
        Normalize(line.Find(".ms-overview-connection").TextContent).Should().NotContain("TLS verified").And.NotContain("TLS encrypted");
    }

    [Fact]
    public async Task The_overviews_line_leaves_out_what_this_browser_muted()
    {
        ConnectionPageView view = TwoThings();
        await using PostgresComponentContext context = await ContextAsync(view);
        await context.Services.GetRequiredService<HealthMutes>().SetAsync(context.JSInterop.JSRuntime, view.Cards[0].Finding!.MuteKey, true, Xunit.TestContext.Current.CancellationToken);

        IRenderedComponent<ConnectionGlanceLine> line = context.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));

        line.WaitForAssertion(() => Normalize(line.Find(".ms-overview-connection").TextContent).Should().EndWith("· 1 thing worth a look"));
    }

    [Fact]
    public async Task The_overviews_line_says_nothing_to_change_when_there_is_nothing_and_is_absent_for_a_visitor_the_page_refuses()
    {
        await using PostgresComponentContext clear = await ContextAsync(View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed())));
        IRenderedComponent<ConnectionGlanceLine> line = clear.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));
        line.WaitForAssertion(() => Normalize(line.Find(".ms-overview-connection").TextContent).Should().EndWith("· nothing to change"));

        await using PostgresComponentContext refused = await ContextAsync(ConnectionPageView.Refused(ConnectionRefusal.StorePolicy, "no"));
        IRenderedComponent<ConnectionGlanceLine> none = refused.Render<ConnectionGlanceLine>(p => p.Add(static x => x.Revision, DateTimeOffset.UnixEpoch));
        refused.Connection.GlanceRequests.Should().NotBeEmpty();
        none.FindAll(".ms-overview-connection").Should().BeEmpty();
    }

    [Fact]
    public async Task The_postgres_overview_draws_the_line_once_it_is_interactive()
    {
        await using PostgresComponentContext context = await ContextAsync(TwoThings());

        IRenderedComponent<StudioHome> overview = context.Render<StudioHome>();

        overview.WaitForAssertion(() => overview.FindAll(".ms-overview-connection").Should().ContainSingle());
        Normalize(overview.Find(".ms-overview-connection").TextContent).Should().Contain("TLS verified (VerifyFull)");
    }

    // -------------------------------------------------------------------------------------------------
    // Page anatomy (D55): a report, whose settings are its main content
    // -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_header_is_the_shells_and_the_lead_is_its_about_word_for_word()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-page-head h1.ms-page-title").TextContent.Should().Be("Connection");
        IElement about = page.Find("#ms-about-postgres-connection");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");
        Normalize(about.TextContent).Should().Be(
            "How this application connects to this database: what its Npgsql settings are and where each value came from, what the server saw, and what is worth changing. "
            + "A password is only ever shown as set or not set. Refresh shows the latest read; the server is asked at most once per health interval. It changes nothing.");
        page.FindAll(".ms-conn-lead").Should().OnlyContain(static x => x.Closest(".ms-about") != null, "the lead stands nowhere but in the About");
        page.FindAll(".ms-page-head .ms-conn-actions button").Select(static x => x.TextContent.Trim()).Should().Equal("Refresh");
    }

    [Fact]
    public async Task The_facts_are_the_identity_line_under_the_title()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-page-identity .ms-fact-line").GetAttribute("aria-label").Should().Be("Connection at a glance");
        page.FindAll(".ms-fact-line .ms-fact").Should().HaveCount(7);
        page.FindAll(".ms-fact-line .ms-fact a").Should().OnlyContain(static x => x.GetAttribute("href")!.Contains("#conn-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_report_is_the_one_main_content_and_holds_what_is_worth_a_look_and_the_settings()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelector("#conn-worth").Should().NotBeNull();
        main.QuerySelector("#conn-settings").Should().NotBeNull();
        main.PreviousElementSibling!.ClassList.Should().Contain("ms-about", "the closed About is the last thing the header draws, and nothing is between it and the report");
        main.PreviousElementSibling!.PreviousElementSibling!.ClassList.Should().Contain("ms-page-identity", "nothing but the identity line stands above the report");
    }

    [Fact]
    public async Task A_settings_explanation_is_a_hint_beside_its_name_and_a_judged_row_keeps_its_sentence_on_the_row()
    {
        ConnectionSettings settings = NpgsqlSettingsReader.Read("Host=db.example;Database=app", new ConnectionReadContext
        {
            Environment = new FakeEnvironment(("PGAPPNAME", "app")),
            NpgsqlMajor = 9,
        });
        ConnectionFacts facts = Facts("Host=db.example;Database=app", Observed()) with { Settings = settings };
        await using PostgresComponentContext context = await ContextAsync(View(facts));
        IRenderedComponent<ConnectionPage> page = Open(context);

        // The judged row (an environment variable this Npgsql ignores): the sentence is on the row, one line, not in a popover.
        IElement judged = page.Find("tr#conn-row-application-name");
        IElement sentence = judged.QuerySelector("td .ms-conn-row-note")!;
        sentence.TextContent.Should().Contain("PGAPPNAME is set, but Npgsql 9 does not read it");
        sentence.Closest("details, .ms-about, [popover]").Should().BeNull("a judgement stays visible");

        // A row that only explains itself: the sentence is its name's hint.
        IElement[] hinted = [.. page.FindAll("#conn-settings tbody tr").Where(static x => x.QuerySelector("th .ms-hint") != null).Cast<IElement>()];
        hinted.Should().NotBeEmpty("a setting with an explanation has a hint beside its name");

        foreach (IElement row in hinted)
        {
            IElement th = row.QuerySelector("th")!;
            string note = th.QuerySelector("[popover]")!.Id!;
            note.Should().Be(row.Id + "-note");
            th.GetAttribute("aria-describedby").Should().Be(note, "the row's name keeps its explanation as its description");
            row.QuerySelector("td .ms-conn-row-note")?.TextContent.Should().NotBe(th.QuerySelector("[popover]")!.TextContent, "nothing is said twice");
        }
    }

    [Fact]
    public async Task The_toggles_note_is_its_hint_and_the_toggle_names_it()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find("button.ms-conn-toggle").GetAttribute("aria-describedby").Should().Be("conn-toggle-note");
        page.Find("#conn-toggle-note").TextContent.Should().Contain("Showing what the connection string or the environment sets");
        page.FindAll("#conn-settings .ms-conn-toolbar-note").Should().BeEmpty("the note is a hint, not standing text");
    }

    [Fact]
    public async Task Every_notice_the_page_keeps_is_one_visible_line_outside_the_about_and_any_fold()
    {
        // Findings withheld, muted and accepted, and the empty state.
        HealthReport report = Report(2, "They need Capabilities.ViewDatabaseActivity.", Finding("S11", HealthSeverity.Warning, "The server's certificate is not verified", accepted: true));
        await using PostgresComponentContext context = await ContextAsync(DefaultView(report: report));
        IRenderedComponent<ConnectionPage> page = Open(context);

        string[] kept = [".ms-conn-nothing", ".ms-conn-withheld"];

        foreach (string selector in kept)
        {
            IElement notice = page.Find(selector);
            notice.TextContent.Should().NotBeNullOrWhiteSpace(selector);
            notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull(selector + " is a notice that changes how to read the page, so it is not folded");
        }

        IElement accepted = page.FindAll(".ms-conn-worth .ms-conn-note").Single(static x => x.TextContent.Contains("accepted by the host", StringComparison.Ordinal));
        accepted.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }

    [Fact]
    public async Task A_muted_finding_is_said_in_a_visible_line()
    {
        HealthReport report = Report(0, null, Finding("S11", HealthSeverity.Warning, "The server's certificate is not verified"));
        await using PostgresComponentContext context = await ContextAsync(DefaultView(report: report));
        await context.Services.GetRequiredService<HealthMutes>().SetAsync(context.JSInterop.JSRuntime, report.Findings[0].MuteKey, true, Xunit.TestContext.Current.CancellationToken);
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement line = page.FindAll(".ms-conn-worth .ms-conn-note").Single(static x => x.TextContent.Contains("muted in this browser", StringComparison.Ordinal));
        line.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }

    [Fact]
    public async Task A_setting_that_could_not_be_read_and_a_refusal_are_visible_notices()
    {
        await using PostgresComponentContext unreadable = await ContextAsync(View(Facts("Host=db.example;Maximum Pool Size=not-a-number", Observed())));
        IRenderedComponent<ConnectionPage> page = Open(unreadable);
        page.Find(".ms-conn-unreadable").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the notice that the settings are not listed is not folded");

        ConnectionPageView refused = ConnectionPageView.Refused(ConnectionRefusal.StorePolicy, "Your account may not see how this application connects.");
        await using PostgresComponentContext denied = await ContextAsync(refused);
        IRenderedComponent<ConnectionPage> refusedPage = denied.Render<ConnectionPage>();
        refusedPage.WaitForAssertion(() => refusedPage.FindAll(".ms-conn-refusal").Should().ContainSingle());
        refusedPage.Find(".ms-conn-refusal").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        refusedPage.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: a settled state draws one main content, and for a refused visitor it is the refusal").Which.ClassList.Should().Contain("ms-conn-refusal");
    }

    [Fact]
    public async Task A_closed_gate_is_a_visible_line_that_names_the_property()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView(GateClosed));
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement notice = page.Find("#conn-sessions .ms-capability-disabled");
        notice.TextContent.Should().Contain("Capabilities.ViewDatabaseActivity");
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }

    [Fact]
    public async Task Worth_a_look_is_one_closed_row_a_finding_and_the_notes_are_folded()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        IRenderedComponent<ConnectionPage> page = Open(context);

        IElement[] rows = [.. page.FindAll("#conn-worth > details.ms-finding-row")];
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(static x => !x.HasAttribute("open"), "a finding is a line until it is asked for");
        rows.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.QuerySelector(".ms-finding-severity")!.TextContent), "the severity is a word");

        page.FindAll("#conn-worth > details.ms-finding-row .ms-conn-card").Should().NotBeEmpty("what the row holds is inside it");
        page.FindAll("#conn-worth > .ms-collapsible").Should().OnlyContain(static x => !x.HasAttribute("open"));
    }

    [Fact]
    public async Task An_address_that_names_a_note_card_reveals_it_through_the_script_that_opens_every_fold_around_it()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false))));
        FoundElement(context);
        context.Navigate("studio/postgres/database/connection#conn-card-hint-local");
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find(".ms-collapsible details#conn-card-hint-local").HasAttribute("open").Should().BeTrue("the card itself starts open when the address names it");
        page.WaitForAssertion(() => ScrollInvocations(context).Should().ContainSingle());
        ScrollInvocations(context)[0].Arguments.Should().Equal(["conn-card-hint-local"]);
    }

    /// <summary>
    /// CI's cause: a card the address names that the first read does not carry (the health report, or the server's own answer, arriving after the first
    /// draw) was looked for once, the address was spent, and the card a later read brought was drawn closed for good. The address stays until the element
    /// was found: the later read's card starts open and is revealed.
    /// </summary>
    [Fact]
    public async Task A_card_the_first_read_lacks_and_a_later_read_brings_is_still_the_one_the_address_names()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=db.example;SSL Mode=VerifyFull", Observed())));
        context.Navigate("studio/postgres/database/connection#conn-card-hint-local");
        IRenderedComponent<ConnectionPage> page = Open(context);

        // The script looked in the first read and did not find the card (it answers false).
        page.WaitForAssertion(() => ScrollInvocations(context).Should().ContainSingle());
        page.FindAll("details#conn-card-hint-local").Should().BeEmpty("the first read has no such card");

        // A later read brings it (a socket host's note, in the fold): it starts open, and the script is asked again, and this time finds it.
        context.Connection.View = View(Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false)));
        FoundElement(context);
        await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());

        page.WaitForAssertion(() => page.Find("details#conn-card-hint-local").HasAttribute("open").Should().BeTrue("the address still names it"));
        page.WaitForAssertion(() => ScrollInvocations(context).Should().HaveCount(2));
        ScrollInvocations(context)[1].Arguments.Should().Equal(["conn-card-hint-local"]);

        // Found, the address is spent: one more read does not look again.
        await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());
        page.WaitForAssertion(() => context.Connection.Requests.Count.Should().BeGreaterThan(2));
        ScrollInvocations(context).Should().HaveCount(2, "a read that redraws the page does not scroll the visitor back");
    }

    [Fact]
    public async Task An_address_naming_nothing_the_page_draws_is_looked_for_in_a_bounded_number_of_reads()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.Navigate("studio/postgres/database/connection#conn-card-nowhere");
        IRenderedComponent<ConnectionPage> page = Open(context);

        for (int i = 0; i < 10; i++)
        {
            int before = context.Connection.Requests.Count;
            await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());
            page.WaitForAssertion(() => context.Connection.Requests.Count.Should().BeGreaterThan(before));
            context.Connection.View = DefaultView();
        }

        ScrollInvocations(context).Count.Should().BeInRange(1, 6, "a card that is never there costs a few looks, not one a read for ever");
    }

    [Fact]
    public async Task A_click_on_a_rows_advice_link_that_points_into_the_folded_notes_reveals_the_card()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false))));
        IRenderedComponent<ConnectionPage> page = Open(context);

        FoundElement(context);
        IElement advice = page.Find("tr#conn-row-host a.ms-conn-advice");
        advice.GetAttribute("href").Should().EndWith("#conn-card-hint-local", "the link keeps its address");
        page.Find("details#conn-card-hint-local").Closest(".ms-collapsible")!.HasAttribute("open").Should().BeFalse("the note is in the closed fold");
        ScrollInvocations(context).Should().BeEmpty();

        await page.InvokeAsync(() => advice.ClickAsync());

        page.WaitForAssertion(() => ScrollInvocations(context).Should().ContainSingle());
        ScrollInvocations(context)[0].Arguments.Should().Equal(["conn-card-hint-local"]);
    }

    [Fact]
    public async Task A_rows_hint_is_not_part_of_the_row_headers_name()
    {
        await using PostgresComponentContext context = await ContextAsync(View(Facts("Host=/var/run/postgresql;SSL Mode=Disable", Observed(ssl: false))));
        IRenderedComponent<ConnectionPage> page = Open(context);

        foreach (IElement th in page.FindAll("#conn-settings tbody th.ms-conn-keyword"))
        {
            string name = th.GetAttribute("aria-label")!;
            name.Should().NotBeNullOrEmpty().And.NotContain("About").And.NotContain("advice", "the hint's and the advice link's names are not the row's");
            th.TextContent.Should().StartWith(name, "the name is the keyword the row shows");
        }
    }

    [Fact]
    public async Task An_address_that_names_a_card_opens_its_row()
    {
        await using PostgresComponentContext context = await ContextAsync(DefaultView());
        context.Navigate("studio/postgres/database/connection#conn-card-hint-tls");
        IRenderedComponent<ConnectionPage> page = Open(context);

        page.Find("details#conn-card-hint-tls").HasAttribute("open").Should().BeTrue("a visitor who arrived by a link finds the row open");
    }

    private static string Normalize(string text) => string.Join(' ', text.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
}
