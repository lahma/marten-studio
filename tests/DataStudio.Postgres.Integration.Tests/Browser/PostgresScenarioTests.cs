using System.Globalization;

using Microsoft.Playwright;

using DataStudio.Sample.Postgres.Data;

namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary>
/// The Postgres module in a real browser, over <c>samples/DataStudio.Sample.Postgres</c> on real Kestrel: sign-in, the Overview, the
/// database browser on the admin database and then a tenant database, a row read the gate refuses a viewer, the SQL
/// console, Health - and every core page walked on both kinds of source without a single write.
/// </summary>
/// <remarks>
/// <para>
/// <b>What the sample's policies decide.</b> <c>admin</c> holds every capability's scope; <c>viewer</c> holds
/// <c>studio:read</c> alone, so the write policy - which the Postgres module asks about each capability by name - refuses it
/// <c>BrowseDatabase</c> and <c>RunSql</c>. The sample names <c>public</c>, <c>quartz</c>, <c>legacy</c> and
/// <c>studio_sample</c> in <c>BrowsableSchemas</c>, so their structure is shown to anyone signed in and their rows only
/// past the gate.
/// </para>
/// <para>
/// Every scenario asserts a clean page - no console error or warning, no uncaught exception, no response of 400 or more
/// (<see cref="StudioPage.AssertClean" />) - because a Blazor Server page that has lost its circuit still renders.
/// </para>
/// </remarks>
[Collection(BrowserSuite.Name)]
public class PostgresScenarioTests(BrowserSuiteFixture fixture)
{
    private const string TriggersObject = "postgres/database/object?schema=quartz&name=qrtz_triggers";

    [BrowserFact]
    public async Task An_admin_signs_in_and_the_Overview_shows_the_server_and_the_admin_databases_tables()
    {
        await RunAsync("overview", "admin", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl("postgres"));

            (await page.Locator("h1.ms-page-title").InnerTextAsync()).Trim().Should().Be("Overview");
            (await page.Locator(".ms-sidebar-brand-text").InnerTextAsync()).Trim().Should().Be("Data Studio", "DataStudioOptions.Title's default");

            ILocator server = page.Locator(".ms-pg-overview-server");
            await server.WaitForAsync();
            await page.Locator(".ms-fact-line .ms-fact-value").First.WaitForAsync();

            page.Url.Should().Contain("store=default", "the admin database is the application's unkeyed data source, listed first");

            await studio.AssertNoSidewaysScrollAsync("the Overview");
            studio.AssertClean("opening the Overview as admin");
        });
    }

    [BrowserFact]
    public async Task The_database_browser_reads_a_quartz_table_on_the_admin_database_and_then_a_tenant_databases_own()
    {
        await RunAsync("database-browser", "admin", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl("postgres/database"));

            ILocator triggers = RelationRow(page, "quartz.qrtz_triggers");
            await triggers.WaitForAsync();

            (await SchemasAsync(page)).Should().Contain(["quartz", "legacy", "studio_sample"], "each is named in the sample's BrowsableSchemas");
            (await triggers.Locator(".ms-db-cell-owner .ms-db-hint").InnerTextAsync()).Trim().Should().Be("Quartz.NET");

            await triggers.Locator("a.ms-db-name").ClickAsync();
            await page.WaitForURLAsync(static url => url.Contains("name=qrtz_triggers", StringComparison.Ordinal));

            ILocator rows = page.Locator(".ms-row-grid tbody tr.ms-row-item");
            await rows.First.WaitForAsync();
            (await rows.CountAsync()).Should().BePositive("the sample seeds Quartz triggers");

            // A tenant database: the host source's tenant_a, by a pasted link.
            await studio.GoAsync(fixture.Host.StudioUrl("postgres/database?store=tenants&db=tenant_a"));

            ILocator customers = RelationRow(page, "public.customers");
            await customers.WaitForAsync();
            (await SchemasAsync(page)).Should().Equal(["public"], "a tenant database holds the tenant's tables and nothing of the admin database's");
            (await page.Locator("a.ms-db-name[title='quartz.qrtz_triggers']").CountAsync()).Should().Be(0);

            await customers.Locator("a.ms-db-name").ClickAsync();
            await page.WaitForURLAsync(static url => url.Contains("name=customers", StringComparison.Ordinal) && url.Contains("db=tenant_a", StringComparison.Ordinal));

            await rows.First.WaitForAsync();
            (await rows.CountAsync()).Should().BePositive("tenant_a's customers are read through the host's own data source for it");

            await studio.AssertNoSidewaysScrollAsync("a tenant table's Rows tab");
            studio.AssertClean("browsing the admin database and a tenant database as admin");
        });
    }

    [BrowserFact]
    public async Task A_viewer_is_refused_a_tables_rows_and_told_which_policy_said_no_while_its_structure_stays()
    {
        await RunAsync("database-viewer", "viewer", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl(TriggersObject + "&tab=rows"));

            ILocator card = page.Locator(".ms-db-rows-card[data-refusal='WritePolicy']");
            await card.WaitForAsync();

            string refusal = await card.InnerTextAsync();
            refusal.Should().Contain("PostgresOptions.WriteAuthorizationPolicy", "the card names the exact thing a host would change (D4)");
            refusal.Should().NotContain("MartenOptions", "the Postgres module's words, not the Marten module's");
            (await page.Locator(".ms-row-grid").CountAsync()).Should().Be(0, "no row of it is read for this visitor");

            ILocator tabs = page.Locator(".ms-db-object-tabs a");
            await tabs.Filter(new LocatorFilterOptions { HasTextString = "Columns" }).ClickAsync();
            await page.WaitForURLAsync(static url => url.Contains("tab=columns", StringComparison.Ordinal));
            await page.Locator("table.ms-db-columns tbody tr").First.WaitForAsync();

            studio.AssertClean("reading a refused table as a viewer");
        });
    }

    [BrowserFact]
    public async Task The_SQL_console_runs_a_statement_against_a_tenant_database()
    {
        await RunAsync("sql-console", "admin", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl("postgres/query?store=tenants&db=tenant_b"));

            ILocator editor = page.Locator("#ms-query-sql");
            await editor.WaitForAsync();
            await editor.FillAsync("select count(*) as customers from public.customers");

            // The editor commits on change, which is a blur, so the statement leaves it before the click.
            await editor.BlurAsync();
            await page.Locator(".ms-query-panel-sql .ms-query-run").ClickAsync();

            ILocator cell = page.Locator("table.ms-query-grid tbody tr").First.Locator("td").Last;
            await cell.WaitForAsync();

            (await cell.InnerTextAsync()).Trim().Should().Be(
                TenantDemo.SizeOf("tenant_b").Customers.ToString(CultureInfo.InvariantCulture),
                "the statement ran on tenant_b's own database");

            studio.AssertClean("running SQL against a tenant database");
        });
    }

    [BrowserFact]
    public async Task The_Plan_page_plans_a_statement_draws_it_two_ways_and_takes_a_pasted_plan_past_the_circuits_message_limit()
    {
        await RunAsync("plan-analyzer", "admin", async studio =>
        {
            IPage page = studio.Page;

            // A link reopens the page with the editor filled, the mode and the options set - and runs nothing.
            await studio.GoAsync(fixture.Host.StudioUrl("postgres/plan?store=tenants&db=tenant_b&mode=analyze&options=buffers,timing,verbose&sql="
                + Uri.EscapeDataString("select c.name from public.customers c order by c.name")));

            ILocator editor = page.Locator("#ms-plan-sql");
            await editor.WaitForAsync();
            (await editor.InputValueAsync()).Should().Be("select c.name from public.customers c order by c.name");
            (await page.Locator(".ms-query-run").InnerTextAsync()).Trim().Should().Be("Explain analyze");
            (await page.Locator("#ms-plan-option-verbose").IsCheckedAsync()).Should().BeTrue();
            (await page.Locator(".ms-plan-tree").CountAsync()).Should().Be(0, "a link never runs a statement");

            // A run draws the plan: the summary strip, the tree, the insights.
            await page.Locator(".ms-query-run").ClickAsync();
            await page.Locator(".ms-plan-tree").WaitForAsync();
            await page.Locator(".ms-plan-strip").WaitForAsync();
            (await page.Locator(".ms-plan-strip-item", new PageLocatorOptions { HasTextString = "Execution time" }).Locator("dd").InnerTextAsync()).Trim().Should().NotBeEmpty();
            (await page.Locator(".ms-workbench-status .ms-query-status-text").InnerTextAsync()).Should().Contain("Ran under EXPLAIN ANALYZE");

            // The same plan as a table, sorted by a header, with a node selected in it and the tree following.
            await page.Locator(".ms-plan-view-table").ClickAsync();
            await page.Locator(".ms-plan-table").WaitForAsync();
            await page.Locator(".ms-plan-sort", new PageLocatorOptions { HasTextString = "Self time" }).ClickAsync();
            await page.Locator("th[aria-sort='descending']").WaitForAsync();
            (await page.Locator("th[aria-sort='descending']").CountAsync()).Should().Be(1);
            await page.Locator(".ms-plan-row .ms-plan-pick").Last.ClickAsync();
            await page.Locator(".ms-plan-node-detail").WaitForAsync();
            await page.Locator(".ms-plan-view-tree").ClickAsync();
            await page.Locator(".ms-plan-node-selected").WaitForAsync();
            (await page.Locator(".ms-plan-node-selected").CountAsync()).Should().Be(1, "one selected node, shared by the table and the tree");

            await page.Locator(".ms-plan-heat-select").SelectOptionAsync("self-time");
            await page.Locator(".ms-plan-heat-line").First.WaitForAsync();
            await page.Locator(".ms-plan-critical-input").CheckAsync();
            await page.Locator(".ms-plan-critical-flag").First.WaitForAsync();
            (await page.Locator(".ms-plan-critical-flag").CountAsync()).Should().BePositive();

            // 1.0-P3B: the same plan as an icicle - a frame for each node, the selection shared with the tree, the arrow keys, and no
            // sideways scroll at a phone's width.
            await page.Locator(".ms-plan-view-icicle").ClickAsync();
            await page.Locator(".ms-plan-icicle .ms-plan-icicle-frame").First.WaitForAsync();
            int frames = await page.Locator(".ms-plan-icicle .ms-plan-icicle-frame").CountAsync();
            frames.Should().BeGreaterThan(1, "the plan's nodes are frames");
            (await page.Locator(".ms-plan-icicle .ms-plan-icicle-frame").First.GetAttributeAsync("aria-label"))!.Should().Contain("with what is below it");

            // The node the click selects is read from the frame itself and then waited for: the table's earlier pick is already the
            // selection, so "some frame is selected" holds before the click has reached the circuit (the read raced it with 1.1's navigation).
            ILocator lastFrame = page.Locator(".ms-plan-icicle .ms-plan-icicle-frame").Last;
            string selectedNode = (await lastFrame.GetAttributeAsync("data-node"))!;
            await lastFrame.ClickAsync();
            await page.Locator(".ms-plan-icicle-selected[data-node='" + selectedNode + "']").WaitForAsync();
            (await page.Locator(".ms-plan-icicle-selected").CountAsync()).Should().Be(1);

            await page.Locator(".ms-plan-icicle .ms-plan-icicle-frame").First.FocusAsync();
            int scrolled = await page.EvaluateAsync<int>("window.scrollY");
            await page.Keyboard.PressAsync("ArrowDown");

            // The key goes to the circuit and the focus comes back from it: wait for the condition, never for a time.
            await page.WaitForFunctionAsync("document.activeElement && document.activeElement.getAttribute('data-node') === '1'");
            (await page.EvaluateAsync<int>("window.scrollY")).Should().Be(scrolled, "the arrow keys do not scroll the page");

            await page.Locator(".ms-plan-view-tree").ClickAsync();
            await page.Locator(".ms-plan-node-selected").WaitForAsync();
            (await page.Locator(".ms-plan-node-selected").CountAsync()).Should().Be(1, "the icicle's selection is the tree's");
            await page.Locator(".ms-plan-view-icicle").ClickAsync();
            await page.Locator(".ms-plan-icicle-selected[data-node='" + selectedNode + "']").WaitForAsync();
            (await page.Locator(".ms-plan-icicle-selected").CountAsync()).Should().Be(1, "the tree's selection is the icicle's");

            await studio.AssertNoSidewaysScrollAsync("a drawn plan as an icicle");
            await page.SetViewportSizeAsync(390, 800);
            await studio.AssertNoSidewaysScrollAsync("a drawn plan as an icicle at 390 px");
            await page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            await page.Locator(".ms-plan-view-tree").ClickAsync();

            await studio.AssertNoSidewaysScrollAsync("a drawn plan");

            // A pasted plan of a hundred and fifty nodes, far past the 32 KB a circuit message carries: it goes over in chunks.
            string children = string.Join(",", Enumerable.Range(0, 150).Select(static i =>
                "{\"Node Type\": \"Seq Scan\", \"Parent Relationship\": \"Member\", \"Relation Name\": \"t" + i.ToString(CultureInfo.InvariantCulture)
                + "\", \"Alias\": \"t" + i.ToString(CultureInfo.InvariantCulture) + "\", \"Startup Cost\": 0.0, \"Total Cost\": " + (i + 1).ToString(CultureInfo.InvariantCulture)
                + ", \"Plan Rows\": 10, \"Plan Width\": 4, \"Filter\": \"(" + new string('x', 300) + " = 1)\"}"));
            string pasted = "[{\"Plan\": {\"Node Type\": \"Append\", \"Startup Cost\": 0.0, \"Total Cost\": 12345.0, \"Plan Rows\": 1500, \"Plan Width\": 4, \"Plans\": [" + children + "]}}]";

            pasted.Length.Should().BeGreaterThan(64 * 1024, "past what one circuit message carries by default");

            await page.Locator("#ms-plan-tab-paste").ClickAsync();
            await page.Locator("#ms-plan-paste").FillAsync(pasted);
            await page.Locator(".ms-plan-paste-draw").ClickAsync();
            await page.Locator(".ms-plan-caption", new PageLocatorOptions { HasTextString = "A pasted plan" }).WaitForAsync();
            (await page.Locator(".ms-plan-summary").First.InnerTextAsync()).Should().Contain("151 nodes");

            studio.AssertClean("planning a statement and pasting a plan");
        });
    }

    /// <summary>
    /// 1.1-NP3: Database › Connection over the sample, on the admin database and on a tenant's: the strip of facts, the settings
    /// table with its toggle, the server's own view, the application's sessions behind the activity gate, no password anywhere
    /// and no sideways scroll at 1280 or at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_Connection_page_shows_how_the_app_connects_what_the_server_saw_and_what_to_change()
    {
        await RunAsync("connection", "admin", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl("postgres/database/connection"));
            await page.Locator(".ms-fact-line").WaitForAsync();
            await page.Locator("#conn-settings tbody tr").First.WaitForAsync();
            await page.Locator("#conn-observed dt").First.WaitForAsync();

            (await page.Locator("h1.ms-page-title").InnerTextAsync()).Trim().Should().Be("Connection");
            (await page.Locator(".ms-fact-line .ms-fact-label").AllTextContentsAsync()).Should().Contain(["Server", "Database", "Role", "TLS", "Pool", "Npgsql", "Platform"]);
            (await page.Locator("#conn-worth").CountAsync()).Should().Be(1);
            (await page.Locator("#conn-settings-title").TextContentAsync())!.Trim().Should().Be("Settings");

            // The identity of the connection is always in the table; the password is only ever set or not set, never read out.
            (await page.Locator("tr#conn-row-host").CountAsync()).Should().Be(1);
            (await page.Locator("tr#conn-row-password .ms-conn-value").InnerTextAsync()).Should().MatchRegex("^(set|not set|not visible)");

            // The toggle shows every setting, and the choice survives a reload (local storage).
            int differing = await page.Locator("#conn-settings tbody tr").CountAsync();
            await page.Locator("button.ms-conn-toggle").ClickAsync();
            await page.Locator("button.ms-conn-toggle[aria-pressed='false']").WaitForAsync();
            (await page.Locator("#conn-settings tbody tr").CountAsync()).Should().BeGreaterThan(differing, "the defaults are shown once the toggle is off");

            await page.ReloadAsync();
            await page.Locator("button.ms-conn-toggle[aria-pressed='false']").WaitForAsync();

            // A fact links to its row: the link scrolls the page to it and the studio stays on this page.
            await page.Locator(".ms-fact-line a", new PageLocatorOptions { HasTextString = "max" }).ClickAsync();
            await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("postgres/database/connection.*#conn-row-maximum-pool-size$"));
            page.Url.Should().Contain("postgres/database/connection").And.EndWith("#conn-row-maximum-pool-size");

            // The application's sessions are the activity gate's: a table, or the sentence naming the option.
            await page.Locator("#conn-sessions table, #conn-sessions .ms-capability-disabled").First.WaitForAsync();

            await studio.AssertNoSidewaysScrollAsync("Database › Connection");

            // UX-FIX-A: every group table has the same column widths, and the small print is closed until it is asked for.
            (await page.EvaluateAsync<bool>(
                "() => { const w = [...document.querySelectorAll('table.ms-conn-settings-table')].map(t => [...t.querySelectorAll('thead th')].map(h => Math.round(h.getBoundingClientRect().width)).join(',')); return w.length > 1 && new Set(w).size === 1; }"))
                .Should().BeTrue("the Setting, In effect, From and Default columns are the same width in every group");
            (await page.Locator("#conn-not-visible details").GetAttributeAsync("open")).Should().BeNull("the 'Not visible from here' small print starts closed");

            await page.SetViewportSizeAsync(390, 800);
            await studio.AssertNoSidewaysScrollAsync("Database › Connection at 390 px");

            // At 390 px a settings row is a stacked card, so From and Default are on the screen and not behind a sideways scroll.
            (await page.EvaluateAsync<bool>(
                "() => { const row = document.querySelector('table.ms-conn-settings-table tbody tr'); const f = row.querySelector('td[data-label=\"From\"]').getBoundingClientRect(); const d = row.querySelector('td[data-label=\"Default\"]').getBoundingClientRect(); return getComputedStyle(row).display === 'block' && f.width > 0 && d.width > 0 && f.right <= window.innerWidth && d.right <= window.innerWidth && d.top > f.top; }"))
                .Should().BeTrue("each settings row is a card at 390 px: the setting, its value, then From and Default");

            // The fix blocks wrap, so a long line is read and not cut; the copy button stays.
            (await page.EvaluateAsync<bool>(
                "() => [...document.querySelectorAll('#conn-worth pre.ms-health-remedy-code')].every(p => p.scrollWidth <= p.clientWidth + 1)"))
                .Should().BeTrue("a fix block has no sideways scroll of its own at 390 px");
            (await page.Locator("#conn-worth .ms-conn-fix").First.Locator("button").CountAsync()).Should().BeGreaterThan(0, "the copy button is still there");
            // A tablet (UX-FIX-A2): the table is still a table, and its region holds it - no sideways scroll, From and Default on screen.
            await page.SetViewportSizeAsync(820, 1000);
            await studio.AssertNoSidewaysScrollAsync("Database › Connection at 820 px");
            (await page.EvaluateAsync<bool>(
                "() => { const t = document.querySelector('table.ms-conn-settings-table'); const region = t.closest('[role=\"region\"]') || t.parentElement; const row = t.querySelector('tbody tr'); const f = row.querySelector('td[data-label=\"From\"]').getBoundingClientRect(); const d = row.querySelector('td[data-label=\"Default\"]').getBoundingClientRect(); return getComputedStyle(t).display === 'table' && region.scrollWidth <= region.clientWidth + 1 && f.width > 0 && d.width > 0 && f.right <= window.innerWidth && d.right <= window.innerWidth; }"))
                .Should().BeTrue("at 820 px the settings table fits its region: From and Default are visible without a sideways scroll");
            await page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);

            // A tenant database has its own connection; the page reads it the same way.
            await studio.GoAsync(fixture.Host.StudioUrl("postgres/database/connection?store=tenants&db=tenant_a"));
            await page.Locator("#conn-observed dt").First.WaitForAsync();
            (await page.Locator(".ms-fact-line .ms-fact-value").AllTextContentsAsync()).Should().Contain(static x => x.Contains("tenant_a", StringComparison.Ordinal));

            studio.AssertClean("opening Database › Connection as admin");
        });
    }

    [BrowserFact]
    public async Task Health_reports_what_it_checked_on_a_tenant_database()
    {
        await RunAsync("health", "admin", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Host.StudioUrl("postgres/health?store=tenants&db=tenant_c"));

            // The status table folds (D55): the scenario opens it.
            await page.Locator(".ms-health-checks summary").ClickAsync();
            ILocator checkedRows = page.Locator("table.ms-health-check-table tbody tr.ms-health-check-checked");
            await checkedRows.First.WaitForAsync();
            (await checkedRows.CountAsync()).Should().BeGreaterThan(5, "the core checks ran against tenant_c");

            (await page.Locator("table.ms-health-check-table").InnerTextAsync()).Should().Contain("T03").And.Contain("C01");

            await studio.AssertNoSidewaysScrollAsync("Health");
            studio.AssertClean("opening Health on a tenant database");
        });
    }

    /// <summary>
    /// Hard rule 14's analogue in the browser: every core page, on the admin database and on a tenant database, and the
    /// sample's four databases are exactly as they were before anybody opened the studio.
    /// </summary>
    [BrowserFact]
    public async Task Every_core_page_on_the_admin_database_and_on_a_tenant_database_writes_nothing()
    {
        await RunAsync("first-navigation", "admin", async studio =>
        {
            IPage page = studio.Page;

            // Each scope with a table of its own whose object page and rows are opened too.
            foreach ((string scope, string table) in new[] { ("store=default&db=default", TriggersObject), ("store=tenants&db=tenant_a", "postgres/database/object?schema=public&name=customers") })
            {
                foreach ((string path, string ready) in Pages.Append((table + "&tab=rows", ".ms-row-grid tbody tr.ms-row-item")))
                {
                    string url = fixture.Host.StudioUrl(path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + scope);
                    await studio.GoAsync(url);
                    await page.Locator(ready).First.WaitForAsync();
                }
            }

            studio.AssertClean("walking every core page");
        });

        fixture.Before.ShouldBeUnchangedIn(await ServerSnapshot.ReadAsync(fixture.Databases, BrowserSuiteFixture.SnapshotPrefix, TestContext.Current.CancellationToken));
    }

    /// <summary>Every core page, and what says it has read what it reads.</summary>
    private static readonly (string Path, string Ready)[] Pages =
    [
        ("postgres", ".ms-pg-overview-server"),
        ("postgres/database", ".ms-db-rail-schemas .ms-db-rail-name"),
        ("postgres/database/sessions", ".ms-sessions-stats"),
        ("postgres/database/connection", "#conn-settings tbody tr"),
        ("postgres/relationships", ".ms-graph-toolbar, .ms-graph-bar, .ms-alert"),
        ("postgres/health", ".ms-health-checks"),
        ("postgres/query", "#ms-query-sql"),
        ("postgres/plan", "#ms-plan-sql"),
        ("activity", "h1.ms-page-title"),
    ];

    private Task RunAsync(string name, string user, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, fixture.Host, user, body);

    private static async Task<IReadOnlyList<string>> SchemasAsync(IPage page)
    {
        await page.Locator(".ms-db-rail-schemas .ms-db-rail-name").First.WaitForAsync();

        // The rail's first entry is every schema at once; the rest are the schemas.
        return [.. (await page.Locator(".ms-db-rail-schemas .ms-db-rail-name").AllTextContentsAsync())
            .Select(static x => x.Trim())
            .Where(static x => x != "All schemas")];
    }

    /// <summary>The browser grid's row for one relation, by its qualified name.</summary>
    private static ILocator RelationRow(IPage page, string qualified) =>
        page.Locator("table.ms-db-relations tbody tr")
            .Filter(new LocatorFilterOptions { Has = page.Locator("a.ms-db-name[title='" + qualified + "']") });
}
