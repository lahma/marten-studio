using DataStudio.Database.Services.Database;
using Bunit;

using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Schema;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using SchemaPage = DataStudio.Marten.Components.Pages.Schema.Schema;

namespace DataStudio.Marten.Tests.Schema;

/// <summary>
/// The Schema page: five tabs, a drift badge that is three states rather than two, and no write on any of
/// them, whatever the host enabled.
/// </summary>
/// <remarks>
/// The page component is reached through an alias because it is called <c>Schema</c> inside a namespace
/// whose last segment is also <c>Schema</c>: from this test's own namespace the bare name would bind to
/// the namespace and not compile.
/// </remarks>
public class SchemaPageTests
{
    [Fact]
    public void The_five_tabs_are_rendered_and_Drift_is_the_default()
    {
        using var context = NewContext(out _);

        var page = context.Render<SchemaPage>();

        page.TextOfAll(".ms-tab").Should().Equal("Drift", "Tables", "Indexes", "Functions", "DDL");
        page.Find(".ms-tab-active").TextContent.Trim().Should().Be("Drift");
    }

    [Fact]
    public void Every_tab_link_carries_the_scope_so_a_pasted_link_reopens_the_same_thing()
    {
        using var context = NewContext(out _);

        var page = context.Render<SchemaPage>();

        foreach (var link in page.FindAll(".ms-tab"))
        {
            string href = link.GetAttribute("href") ?? string.Empty;
            href.Should().Contain("store=default");
            href.Should().Contain("db=localhost.marten");
            href.Should().Contain("tab=");
        }
    }

    [Fact]
    public async Task The_tab_query_parameter_selects_the_tab()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Ddl = new DdlScript("create schema studio;", null);
        context.Navigate("/marten/schema?tab=ddl");

        var page = context.Render<SchemaPage>();

        page.Find(".ms-tab-active").TextContent.Trim().Should().Be("DDL");
        await ClickButtonAsync(page, "Generate script");
        page.Markup.Should().Contain("create");
    }

    [Fact]
    public void An_unknown_tab_falls_back_to_Drift_rather_than_rendering_nothing()
    {
        using var context = NewContext(out _);
        context.Navigate("/marten/schema?tab=nonsense");

        var page = context.Render<SchemaPage>();

        page.Find(".ms-tab-active").TextContent.Trim().Should().Be("Drift");
    }

    /// <summary>
    /// Acceptance 7: creating a migration opens connections and reads the whole catalog, so navigating
    /// to the tab must not do it.
    /// </summary>
    [Fact]
    public void Opening_the_Drift_tab_runs_nothing_until_somebody_asks()
    {
        using var context = NewContext(out FakeSchemaDataService schema);

        var page = context.Render<SchemaPage>();

        schema.Checks.Should().Be(0);
        schema.Previews.Should().Be(0);
        page.Markup.Should().Contain("Not checked yet");
        page.Find(".ms-drift-badge").TextContent.Trim().Should().Be("Not checked");
        ChipTones.Of(page.Find(".ms-drift-badge")).Should().BeEmpty("nothing is checked yet, so the badge has no tone");
    }

    [Fact]
    public async Task Checking_an_in_sync_database_shows_the_in_sync_badge_and_Martens_own_message()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Check = SchemaCheck.Matches(["studio", "studio_events"], "Marten reports that this database matches its configuration.");

        var page = context.Render<SchemaPage>();
        await page.Find(".ms-schema-toolbar .ms-btn-primary").ClickAsync();

        schema.Checks.Should().Be(1);
        page.Find(".ms-drift-badge").TextContent.Trim().Should().Be("In sync");
        page.Find(".ms-drift-badge").ClassList.Should().Contain("ms-drift-badge-ok");
        ChipTones.Of(page.Find(".ms-drift-badge")).Should().Be("success", "a schema that matches is drawn in the success tone");
        page.KeyValue("Marten says").Should().Contain("matches its configuration");
        page.KeyValue("Schemas").Should().Be("studio, studio_events");
    }

    [Fact]
    public async Task Checking_a_drifted_database_counts_the_differences_and_lists_the_objects()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Check = SchemaCheck.Differences(
            [
                new SchemaObjectDifference("studio.mt_doc_customer", "Table", "Update"),
                new SchemaObjectDifference("studio.mt_upsert_customer", "Function", "Update"),
            ],
            ["studio"],
            "Configured database does not match...");

        var page = context.Render<SchemaPage>();
        await page.Find(".ms-schema-toolbar .ms-btn-primary").ClickAsync();

        page.Find(".ms-drift-badge").TextContent.Trim().Should().Be("2 differences");
        page.Find(".ms-drift-badge").ClassList.Should().Contain("ms-drift-badge-warn");
        ChipTones.Of(page.Find(".ms-drift-badge")).Should().Be("warning", "a schema that differs is drawn in the warning tone");
        page.Markup.Should().Contain("studio.mt_doc_customer");
        page.Markup.Should().Contain("studio.mt_upsert_customer");
    }

    /// <summary>"Cannot report" is a value, drawn differently from "in sync" (plan §4.8).</summary>
    [Fact]
    public async Task A_database_that_could_not_answer_is_drawn_differently_from_one_that_matches()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Check = SchemaCheck.Unavailable("28P01: password authentication failed");

        var page = context.Render<SchemaPage>();
        await page.Find(".ms-schema-toolbar .ms-btn-primary").ClickAsync();

        page.Find(".ms-drift-badge").TextContent.Trim().Should().Be("Cannot report");
        page.Find(".ms-drift-badge").ClassList.Should().Contain("ms-drift-badge-unknown");
        ChipTones.Of(page.Find(".ms-drift-badge")).Should().BeEmpty("a check that cannot report is the quiet chip, with no tone");
        page.KeyValue("Could not report").Should().Contain("28P01");
    }

    [Fact]
    public async Task Previewing_renders_the_SQL()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Preview = new MigrationPreview(
            "create index mt_doc_customer_idx_email on studio.mt_doc_customer (email);",
            1,
            [new SchemaObjectDifference("studio.mt_doc_customer", "Table", "Update")],
            "Update",
            null);

        var page = context.Render<SchemaPage>();
        await ClickPreviewAsync(page);

        schema.Previews.Should().Be(1);
        page.Markup.Should().Contain("mt_doc_customer_idx_email");
        page.FindAll(".ms-sql-keyword").Select(x => x.TextContent).Should().Contain("create");
    }

    /// <summary>A preview that fails is an error on the page, and the button works again (AGENTS.md hard rule 6).</summary>
    [Fact]
    public async Task A_preview_that_fails_says_so_on_the_page_and_can_be_asked_for_again()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Failure = new InvalidOperationException("the server went away");

        var page = context.Render<SchemaPage>();
        await ClickPreviewAsync(page);

        page.WaitForAssertion(() => page.Find(".ms-error-alert").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why"));

        schema.Failure = null;
        await page.Find(".ms-error-alert button").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-error-alert").Should().BeEmpty());
        schema.Previews.Should().Be(2, "Retry asks for what failed again, the preview");
    }

    [Fact]
    public void The_Tables_tab_lists_the_document_tables_with_their_sizes_and_links_the_collection()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Tables = new SchemaTables(
            [
                new TableStats("studio", "mt_doc_customer", 98304, 65536, 32768, 1200, 1200, 3, 4, 500,
                    DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "customer", "Customer",
                    new DatabaseObjectOwnership(DatabaseObjectOwner.StoreDocument, "default", "customer")),
                new TableStats("studio_events", "mt_events", 16384, 8192, 8192, -1, null, null, null, null,
                    null, null, null, null,
                    new DatabaseObjectOwnership(DatabaseObjectOwner.StoreEventStore, "default")),
            ],
            ["studio", "studio_events"],
            1048576,
            null);

        context.Navigate("/marten/schema?tab=tables");
        var page = context.Render<SchemaPage>();

        page.Markup.Should().Contain("studio.mt_doc_customer");
        page.Markup.Should().Contain("96.0 KiB");
        page.Markup.Should().Contain("~1,200");
        page.Markup.Should().Contain("not analyzed");
        page.Find(".ms-schema-owner .ms-collection-link").GetAttribute("href").Should().Contain("marten/documents/customer");
        page.Find(".ms-schema-owner .ms-collection-link").GetAttribute("href").Should().Contain("store=default");
    }

    [Fact]
    public void The_Indexes_tab_flags_a_never_used_index_and_a_primary_key_only_collection()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Indexes = new SchemaIndexes(
            [
                new IndexInfo("studio", "mt_doc_customer", "mt_doc_customer_idx_name",
                    "btree (name)", 8192, 0, 0, false, false, true, "customer", IndexAdvice.NeverUsedSuggestion),
            ],
            [],
            [new UnindexedCollection("note", "Note", "studio", "mt_doc_note",
                IndexAdvice.SuggestionsFor(new DeclaredCollection("note", "Note", "studio", "mt_doc_note", "Text")))],
            null);

        context.Navigate("/marten/schema?tab=indexes");
        var page = context.Render<SchemaPage>();

        page.TextOfAll(".ms-index-flag-warn").Should().Contain("never used");
        page.FindAll(".ms-index-flag-warn").Should().OnlyContain(static x => ChipTones.Of(x) == "warning", "a hint is drawn in the warning tone");
        page.Markup.Should().Contain("pg_stat_reset()");
        page.Markup.Should().Contain("opts.Schema.For&lt;Note&gt;().Index(x =&gt; x.Text);");
    }

    /// <summary>
    /// 1.2-LOCKS (D27): the list shows an index's keys and no statement, and reads the statement of one index only when its
    /// row's disclosure is opened - and says why when that read gave up on a migration's lock.
    /// </summary>
    [Fact]
    public async Task The_Indexes_tab_shows_keys_and_reads_one_statement_when_its_disclosure_is_opened()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Indexes = new SchemaIndexes(
            [
                new IndexInfo("studio", "mt_doc_customer", "mt_doc_customer_idx_name", "btree (data, (expression)), partial",
                    8192, 3, 3, false, false, true, "customer", null),
                new IndexInfo("studio", "mt_doc_customer", "mt_doc_customer_idx_email", "btree (email)",
                    8192, 3, 3, false, false, true, "customer", null),
            ],
            [],
            [],
            null);
        schema.IndexDefinitions["mt_doc_customer_idx_name"] = SchemaIndexDefinition.Read(
            "CREATE INDEX mt_doc_customer_idx_name ON studio.mt_doc_customer USING btree (data, ((data ->> 'Name'::text))) WHERE (data IS NOT NULL)");
        schema.IndexDefinitions["mt_doc_customer_idx_email"] = SchemaIndexDefinition.Locked(SchemaDataService.DefinitionLockedSentence);

        context.Navigate("/marten/schema?tab=indexes");
        var page = context.Render<SchemaPage>();

        page.Markup.Should().Contain("btree (data, (expression)), partial");
        page.Markup.Should().NotContain("CREATE INDEX", "the list carries no statement");
        schema.IndexDefinitionRequests.Should().BeEmpty("a statement is read when its row is opened, not on arrival");

        await page.FindAll("details.ms-index-statement")[0].TriggerEventAsync("ontoggle", EventArgs.Empty);

        schema.IndexDefinitionRequests.Should().Equal("mt_doc_customer_idx_name");
        page.Markup.Should().Contain("CREATE").And.Contain("USING").And.Contain("WHERE");

        await page.FindAll("details.ms-index-statement")[1].TriggerEventAsync("ontoggle", EventArgs.Empty);

        schema.IndexDefinitionRequests.Should().Equal("mt_doc_customer_idx_name", "mt_doc_customer_idx_email");
        page.Markup.Should().Contain("is locked right now");
    }

    [Fact]
    public async Task The_Functions_tab_renders_each_definition_through_the_tokenizer()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Functions = new SchemaFunctions(
            [
                new FunctionInfo("studio", "mt_upsert_customer", "jsonb, uuid", DatabaseObjectKind.Function, true,
                    new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure), true, null),
            ],
            null);
        context.DatabaseObjects.Definition = new DatabaseObjectDefinition(
            new DatabaseObjectRef(DatabaseObjectKind.Function, "studio", "mt_upsert_customer", "jsonb, uuid"),
            "CREATE FUNCTION studio.mt_upsert_customer() RETURNS void AS $function$ BEGIN END; $function$;",
            null,
            DatabaseRefusal.None,
            null);

        context.Navigate("/marten/schema?tab=functions");
        var page = context.Render<SchemaPage>();

        page.Markup.Should().Contain("studio.mt_upsert_customer");

        // Read when the row is opened, and not before (DB-7).
        await page.Find("details.ms-function").TriggerEventAsync("ontoggle", EventArgs.Empty);

        page.FindAll(".ms-sql-string").Select(x => x.TextContent).Should()
            .Contain(x => x.Contains("$function$", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_DDL_tab_offers_the_script_for_copy_and_download_once_it_is_generated()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Ddl = new DdlScript("create table studio.mt_doc_customer (id uuid);", null);

        context.Navigate("/marten/schema?tab=ddl");
        var page = context.Render<SchemaPage>();

        await ClickButtonAsync(page, "Generate script");

        schema.Ddls.Should().Be(1);
        page.TextOfAll(".ms-schema-toolbar .ms-btn").Should().Contain("Download .sql");
        page.Markup.Should().Contain("mt_doc_customer");
    }

    /// <summary>
    /// P7-fix B1. <c>ToDatabaseScript()</c> walks <c>AllObjects()</c>, which builds Marten's feature
    /// schemas - including the lazy HiLo <c>Sequences</c> feature, whose initialiser applies a migration.
    /// Opening a tab must never do that, so the DDL tab arrives with a button and a sentence saying what
    /// pressing it may create.
    /// </summary>
    [Fact]
    public void Opening_the_DDL_tab_produces_no_script_until_somebody_asks_and_says_what_it_may_create()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Ddl = new DdlScript("create table studio.mt_doc_customer (id uuid);", null);

        context.Navigate("/marten/schema?tab=ddl");
        var page = context.Render<SchemaPage>();

        schema.Ddls.Should().Be(0);
        page.Markup.Should().Contain("Not generated yet");
        page.Markup.Should().Contain("mt_hilo");
        page.Markup.Should().NotContain("mt_doc_customer");
    }

    /// <summary>The same for the Drift tab's two buttons, which reach Weasel the same way.</summary>
    [Fact]
    public void The_Drift_tab_says_that_checking_may_create_Martens_own_bookkeeping_objects()
    {
        using var context = NewContext(out _);

        var page = context.Render<SchemaPage>();

        page.Markup.Should().Contain("mt_hilo");
        page.Markup.Should().Contain("mt_get_next_hi");
    }

    /// <summary>
    /// The three navigation paths take a scope and answer from <c>pg_catalog</c> plus <c>StoreOptions</c>;
    /// none of them may reach Check, Preview or the DDL script.
    /// </summary>
    [Theory]
    [InlineData("tables")]
    [InlineData("indexes")]
    [InlineData("functions")]
    public void Navigating_to_a_read_tab_calls_none_of_the_migration_building_methods(string tab)
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        context.Navigate("/marten/schema?tab=" + tab);

        context.Render<SchemaPage>();

        schema.Checks.Should().Be(0);
        schema.Previews.Should().Be(0);
        schema.Ddls.Should().Be(0);
    }

    /// <summary>
    /// The page reads and never writes: with every capability on and a migration previewed, each tab's buttons are the ones that check, preview, generate, copy and download.
    /// </summary>
    [Theory]
    [InlineData("drift", "Check schema|Preview migration|Copy SQL|Download .sql")]
    [InlineData("tables", "")]
    [InlineData("indexes", "")]
    [InlineData("functions", "")]
    [InlineData("ddl", "Rebuild script|Copy SQL|Download .sql")]
    public async Task No_tab_offers_a_write_with_every_capability_on(string tab, string buttons)
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        context.WithAllCapabilities();
        schema.Preview = new MigrationPreview("drop index studio.hand_rolled_idx;", 1, [], "Update", null);
        schema.Ddl = new DdlScript("create table studio.mt_doc_customer (id uuid);", null);
        context.Navigate("/marten/schema?tab=" + tab);

        var page = context.Render<SchemaPage>();
        if (tab is "drift")
        {
            await ClickPreviewAsync(page);
        }
        else if (tab is "ddl")
        {
            await ClickButtonAsync(page, "Generate script");
        }

        page.FindAll("[data-ms-main] button.ms-btn").Select(static x => string.Join(' ', x.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries)))
            .Should().Equal(buttons.Split('|', StringSplitOptions.RemoveEmptyEntries));
        page.FindAll("[data-ms-main] input, .ms-btn-danger, .ms-menu-button, .ms-confirm-dialog, .ms-capability-disabled, .ms-write-refusal").Should().BeEmpty();
    }

    /// <summary>
    /// P7-fix B2: every statement of the preview that removes or rewrites an object is listed in red, to every visitor who sees the preview, over the SQL it comes from.
    /// </summary>
    [Fact]
    public async Task A_destructive_migration_is_listed_in_red_over_its_SQL_without_a_capability()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Preview = new MigrationPreview(
            "drop index studio.hand_rolled_idx;\nalter table studio.mt_doc_customer drop column legacy_code;",
            1,
            [],
            "Update",
            null);

        var page = context.Render<SchemaPage>();
        await ClickPreviewAsync(page);

        var alert = page.Find(".ms-schema-destructive");
        alert.TextContent.Should().Contain("removes or rewrites objects");
        alert.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a destructive list is a notice that stays visible");
        page.TextOfAll(".ms-destructive-kind").Should().Equal("drops an index", "drops a column");

        string markup = page.Markup;
        markup.IndexOf("ms-schema-destructive", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("Migration SQL", StringComparison.Ordinal), "it is read before the script is copied");
    }

    [Fact]
    public async Task A_migration_that_only_creates_things_has_no_red_list()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Preview = new MigrationPreview("create index x on y (z);", 1, [], "Update", null);

        var page = context.Render<SchemaPage>();
        await ClickPreviewAsync(page);

        page.FindAll(".ms-schema-destructive").Should().BeEmpty("a warning on the harmless case is a warning nobody reads");
    }

    /// <summary>What the migration is and reaches opens beside the preview's heading, and it is never called additive (hard rule 14).</summary>
    [Fact]
    public async Task The_hint_beside_the_previews_heading_says_what_the_migration_reaches_and_that_it_is_not_additive()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Preview = new MigrationPreview("create index x on y (z);", 1, [], "Update", null);

        var page = context.Render<SchemaPage>();
        page.FindAll(".ms-heading-row").Should().BeEmpty("there is no migration to explain before a preview");
        await ClickPreviewAsync(page);

        var row = page.Find(".ms-heading-row");
        row.QuerySelector("h2")!.TextContent.Should().Be("Migration preview");
        string hint = string.Join(' ', row.QuerySelector(".ms-hint-popover")!.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        hint.Should().Contain("this database only").And.Contain("every tenant's tables and partitions")
            .And.Contain("AutoCreate.CreateOrUpdate, never with AutoCreate.All")
            .And.Contain("Data Studio runs none of it: the application does")
            .And.Contain("CreateOrUpdate is not additive.").And.Contain("drop an index or a column")
            .And.Contain("IgnoreIndex");
    }

    /// <summary>
    /// P7-fix follow-up 4. A read that could not answer must say so. The declaration set used to come
    /// from <c>AllObjects()</c> with its failure swallowed into an empty list, which drew every index in
    /// the database as undeclared - and that verdict now means "an apply drops this".
    /// </summary>
    [Fact]
    public void An_Indexes_tab_that_could_not_read_says_why_instead_of_calling_everything_undeclared()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Indexes = SchemaIndexes.Unavailable("42501: permission denied for schema studio");

        context.Navigate("/marten/schema?tab=indexes");
        var page = context.Render<SchemaPage>();

        page.Find(".ms-error-alert").TextContent.Should().Contain("42501");
        page.FindAll(".ms-index-flag-danger").Should().BeEmpty();
        page.Markup.Should().NotContain("would be dropped");
    }

    /// <summary>The Indexes tab has to say the same thing the advice does.</summary>
    [Fact]
    public void The_Indexes_tab_counts_the_indexes_a_migration_would_drop()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Indexes = new SchemaIndexes(
            [
                new IndexInfo("studio", "mt_doc_customer", "hand_rolled_idx",
                    "btree (legacy_code)", 8192, 400, 900, false, false, false, "customer",
                    IndexAdvice.UndeclaredSuggestion),
            ],
            [],
            [],
            null);

        context.Navigate("/marten/schema?tab=indexes");
        var page = context.Render<SchemaPage>();

        page.TextOfAll(".ms-index-flag-danger").Should().Contain("would be dropped");
        page.FindAll(".ms-index-flag-danger").Should().OnlyContain(static x => ChipTones.Of(x) == "danger", "a loss is drawn in the danger tone");
        page.Markup.Should().Contain("1 index would be dropped");
        page.Markup.Should().Contain("IgnoreIndex");
    }

    /// <summary>
    /// A closed browser tab throws <see cref="Microsoft.JSInterop.JSDisconnectedException" /> out of
    /// <c>martenStudio.clipboard.copyText</c>, and it derives from <see cref="Exception" /> rather than
    /// from <see cref="Microsoft.JSInterop.JSException" />. <c>SqlActions</c>' own copy button has to say
    /// it failed the same honest way a refused clipboard does, not escape the page.
    /// </summary>
    [Fact]
    public async Task Copying_the_generated_script_survives_a_lost_circuit()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Ddl = new DdlScript("create table studio.mt_doc_customer (id uuid);", null);
        context.JSInterop.Disconnect<bool>("martenStudio.clipboard.copyText");

        context.Navigate("/marten/schema?tab=ddl");
        var page = context.Render<SchemaPage>();
        await ClickButtonAsync(page, "Generate script");

        Func<Task> copy = () => ClickButtonAsync(page, "Copy SQL");

        await copy.Should().NotThrowAsync();
        page.Markup.Should().Contain("Copy failed");
    }

    // --------------------------------------------------------------------------------------------
    // The width of them
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// The Tables tab is twelve columns and measured 1424px inside a 1200px column: INDEX SCANS was cut
    /// in half and the two vacuum timestamps past it were not on the screen at all. The Indexes tab was
    /// 1104px inside 1040px. Both scroll now rather than being clipped.
    /// </summary>
    [Fact]
    public void The_Tables_tab_scrolls_rather_than_being_clipped()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Tables = new SchemaTables(
            [
                new TableStats("studio", "mt_doc_customer", 98304, 65536, 32768, 1200, 1200, 3, 4, 500,
                    DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "customer", "Customer",
                    new DatabaseObjectOwnership(DatabaseObjectOwner.StoreDocument, "default", "customer")),
            ],
            ["studio"],
            1048576,
            null);

        context.Navigate("/marten/schema?tab=tables");

        context.Render<SchemaPage>().ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>
    /// Both of the Indexes tab's tables - the installed ones and the declared-but-missing ones - and not
    /// only whichever of them a test happened to populate.
    /// </summary>
    [Fact]
    public void Both_of_the_Indexes_tabs_tables_scroll_rather_than_being_clipped()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Indexes = new SchemaIndexes(
            [
                new IndexInfo("studio", "mt_doc_customer", "mt_doc_customer_idx_name",
                    "btree (name)", 8192, 12, 40, false, false, true, "customer", null),
            ],
            [new MissingIndex("studio", "mt_doc_note", "mt_doc_note_idx_text", "CREATE INDEX ...", "note")],
            [],
            null);

        context.Navigate("/marten/schema?tab=indexes");

        var page = context.Render<SchemaPage>();

        page.FindAll("table.ms-table").Should().HaveCount(2, "the missing indexes are a table of their own");
        page.ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>Both difference tables on the Drift tab: the check's, and the preview's deltas.</summary>
    [Fact]
    public async Task The_Drift_tabs_difference_tables_scroll_rather_than_being_clipped()
    {
        using var context = NewContext(out FakeSchemaDataService schema);
        schema.Check = SchemaCheck.Differences(
            [new SchemaObjectDifference("studio.mt_doc_customer", "Table", "Update")],
            ["studio"],
            "Marten reports differences.");
        schema.Preview = new MigrationPreview(
            "alter table studio.mt_doc_customer add column mt_version uuid;",
            1,
            [new SchemaObjectDifference("studio.mt_doc_customer", "Table", "Update")],
            "Update",
            null);

        // Neither table exists until the button that reads the database has been pressed: nothing on
        // this tab runs on navigation, because building Marten's feature schemas can create its own
        // bookkeeping objects (AGENTS.md hard rule 14).
        var page = context.Render<SchemaPage>();
        await ClickButtonAsync(page, "Check schema");
        await ClickPreviewAsync(page);

        page.FindAll("table.ms-table").Should().HaveCount(2, "the check's differences and the preview's deltas");
        page.ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>
    /// Clicks the Drift tab's Preview button, found by its text.
    /// </summary>
    /// <remarks>
    /// Re-found on every call rather than held: clicking it re-renders the toolbar, and an element
    /// captured before the render is an element that is no longer in the document.
    /// </remarks>
    private static async Task ClickPreviewAsync(IRenderedComponent<SchemaPage> page) => await ClickButtonAsync(page, "Preview");

    /// <summary>Clicks the toolbar button whose text contains <paramref name="text" />.</summary>
    private static async Task ClickButtonAsync(IRenderedComponent<SchemaPage> page, string text)
    {
        foreach (var button in page.FindAll(".ms-schema-toolbar .ms-btn"))
        {
            if (button.TextContent.Contains(text, StringComparison.Ordinal))
            {
                await button.ClickAsync();
                return;
            }
        }

        throw new InvalidOperationException($"No toolbar button matching '{text}' was rendered.");
    }

    private static StudioComponentContext NewContext(out FakeSchemaDataService schema)
    {
        var fake = new FakeSchemaDataService();
        var context = new StudioComponentContext(services => services.AddSingleton<ISchemaDataService>(fake));
        context.WithStores("default");

        schema = fake;
        return context;
    }

    /// <summary>UX3-STORE-REPORTS (D55): the header, the About on the Drift tab holding the words the empty state's description had, and the tab as the marked main content.</summary>
    [Fact]
    public void The_page_leads_with_a_header_and_the_drift_about_holds_what_the_empty_state_explained()
    {
        using var context = NewContext(out _);

        var page = context.Render<SchemaPage>();

        page.Find("h1.ms-page-title").TextContent.Should().Be("Schema");
        string about = string.Join(' ', page.Find(".ms-about").TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        about.Should().Contain("Check schema asks Marten whether this database matches its configuration")
            .And.Contain("nothing on this page runs until you press a button.");
        page.Find(".ms-empty-title").TextContent.Should().Be("Not checked yet");
        page.Find(".ms-empty-title").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the empty state is a notice that stays visible");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.Find("[data-ms-main]").QuerySelector(".ms-schema-toolbar").Should().NotBeNull();
    }

    /// <summary>Only the Drift tab explains its buttons; the other tabs carry no About, and still one marked main content.</summary>
    [Fact]
    public void The_other_tabs_carry_no_about_and_still_one_main_content()
    {
        using var context = NewContext(out _);
        context.Navigate("/marten/schema?tab=tables");

        var page = context.Render<SchemaPage>();

        page.FindAll(".ms-about").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }
}
