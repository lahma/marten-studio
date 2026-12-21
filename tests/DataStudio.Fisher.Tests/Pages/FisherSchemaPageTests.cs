using System.Reflection;
using DataStudio.Marten.Tests.Support;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Components.Pages.Schema;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services.Settings;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>The Schema page (<c>/fisher/schema</c>) over real Fisher files: nothing runs until a button is pressed, and every state says its words.</summary>
public class FisherSchemaPageTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static async Task<(FisherComponentContext Context, IRenderedComponent<Schema> Page)> RenderAsync(
        Action<global::Fisher.StoreOptions> store,
        Action<FisherOptions>? configure = null,
        Action<IServiceCollection>? register = null)
    {
        FisherComponentContext context = await new FisherComponentContext(store, configure, register).ReadyAsync();

        return (context, context.Render<Schema>());
    }

    private static void ApplyAllowed(FisherOptions options) => options.Capabilities = new FisherCapabilities { ApplySchemaChanges = true };

    private static Action<global::Fisher.StoreOptions> Outdated(FisherStoreFile file) =>
        options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false, withExtraDuplicate: true, withGhost: true);

    [Fact]
    public async Task Nothing_runs_until_a_button_is_pressed_and_the_page_says_what_it_compares()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), ApplyAllowed);
        await using FisherComponentContext _ = context;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        page.WaitForElement("[data-state='not-checked']", Wait);

        page.Find("[data-note='lead']").TextContent.Should().Be(FisherWords.SchemaLead);
        page.Find("[data-state='not-checked'] .ms-empty-description").TextContent.Should().Be(FisherWords.SchemaCheckNote);
        page.Find("[data-badge='status']").TextContent.Should().Be("Not checked");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().BeEmpty("nothing is checked yet, so the badge has no tone");
        page.FindAll("[data-section='compare']").Should().BeEmpty();
        page.Find("[data-action='apply']").HasAttribute("disabled").Should().BeTrue("there is no preview to apply");
        page.Find("[data-note='preview-first']").TextContent.Should().Contain("Preview the migration first");
        FisherFileProof.Of(file.Folder).Should().BeEquivalentTo(before, "rendering the page read nothing and wrote nothing");
    }

    [Fact]
    public async Task A_matching_file_says_so_and_shows_the_file_and_the_host_side_by_side()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));
        await using FisherComponentContext _ = context;

        await page.InvokeAsync(() => page.Find("[data-action='check']").Click());
        page.WaitForElement("[data-section='compare']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Matches the options");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().Be("success", "a file that matches is drawn in the success tone");
        page.Find("[data-fact='verdict'] .ms-kv-value").TextContent.Should().Be(FisherWords.SchemaMatches);
        page.Find("[data-fact='file'] .ms-kv-value").TextContent.Should().Be("store.db");
        page.Find("[data-fact='size'] .ms-kv-value").TextContent.Should().EndWith("bytes");
        page.Find("[data-fact='journal'] .ms-kv-value").TextContent.Should().NotBeNullOrEmpty();
        page.Find("[data-fact='user-version']").Should().NotBeNull();
        page.Find("[data-fact='application-id']").Should().NotBeNull();
        page.Find("[data-fact='fisher-version'] .ms-kv-value").TextContent.Should().StartWith("2.");
        page.Find("[data-fact='store']").Should().NotBeNull();
        page.Find("[data-fact='schema-name']").Should().NotBeNull();
        page.Find("[data-fact='auto-create']").Should().NotBeNull();
        page.FindAll("[data-table='differences']").Should().BeEmpty();
    }

    [Fact]
    public async Task An_outdated_file_lists_what_differs_and_the_preview_shows_the_sql_and_offers_the_apply()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), ApplyAllowed);
        await using FisherComponentContext _ = context;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        await page.InvokeAsync(() => page.Find("[data-action='check']").Click());
        page.WaitForElement("[data-table='differences']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Differs from the options");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().Be("warning", "a file that differs is drawn in the warning tone");
        page.FindAll("[data-table='differences'] tbody tr").Select(static x => x.TextContent).Should().Contain(static x => x.Contains("ghost", StringComparison.OrdinalIgnoreCase) && x.Contains(FisherWords.SchemaObjectMissing, StringComparison.Ordinal));

        await page.InvokeAsync(() => page.Find("[data-action='preview']").Click());
        page.WaitForElement("[data-section='preview'] .ms-sql-body", Wait);

        page.Find("[data-section='preview']").TextContent.Should().Contain(FisherWords.SchemaPreviewNote);
        page.Find("[data-action='apply']").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-action='apply']").TextContent.Trim().Should().MatchRegex(@"^Apply \d+ change\(s\)$");
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task The_apply_says_it_rewrites_the_file_and_never_calls_it_additive_or_safe()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), ApplyAllowed);
        await using FisherComponentContext _ = context;

        page.WaitForElement("[data-note='caution']", Wait);

        page.Find("[data-note='apply']").TextContent.Should().Be(FisherWords.SchemaApplyNote).And.Contain("AutoCreate.CreateOrUpdate").And.Contain("never uses AutoCreate.All");
        page.Find("[data-note='caution']").TextContent.Should().Be(FisherWords.SchemaApplyCaution).And.Contain("rewrites the file");

        // Every sentence of the page's words about the schema, whatever its parameters.
        string[] sentences =
        [
            .. typeof(FisherWords).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(static x => x.PropertyType == typeof(string)).Select(static x => (string) x.GetValue(null)!),
            FisherWords.SchemaDynamicTenantNote("acme"),
            FisherWords.SchemaApplyFailed("x"),
            FisherWords.SchemaApplied("store.db", "Update"),
        ];

        sentences.Should().NotContain(static x => x.Contains("additive", StringComparison.OrdinalIgnoreCase) || x.Contains("safe", StringComparison.OrdinalIgnoreCase), "nothing here is named safe or additive");
    }

    [Fact]
    public async Task A_missing_file_is_shown_as_not_created_and_nothing_is_made()
    {
        using TempFiles files = new();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(
            options => FisherStoreFile.Configure(options, files.FileNamed("store.db"), tenanted: false),
            ApplyAllowed);
        await using FisherComponentContext _ = context;

        await page.InvokeAsync(() => page.Find("[data-action='check']").Click());
        page.WaitForElement("[data-section='compare']", Wait);
        await page.InvokeAsync(() => page.Find("[data-action='preview']").Click());
        page.WaitForElement("[data-note='preview']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Not created");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().BeEmpty("a file that is not created cannot be compared, so the badge has no tone");
        page.Find("[data-note='check']").TextContent.Should().Be(FisherWords.SchemaNotCreated("store.db"));
        page.Find("[data-note='preview']").TextContent.Should().Be(FisherWords.SchemaPreviewNotCreated);
        page.Find("[data-action='apply']").HasAttribute("disabled").Should().BeTrue();
        files.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task Without_the_capability_the_apply_is_replaced_by_the_sentence_that_names_the_option()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file));
        await using FisherComponentContext _ = context;

        page.WaitForElement(".ms-capability-disabled", Wait);

        page.Find(".ms-capability-disabled").TextContent.Should().Contain("Applying schema changes is not enabled").And.Contain("FisherOptions.Capabilities.ApplySchemaChanges");
        page.FindAll("[data-action='apply']").Should().BeEmpty();
    }

    [Fact]
    public async Task Typing_the_files_name_applies_the_migration_and_the_page_reads_the_file_again()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), ApplyAllowed);
        await using FisherComponentContext _ = context;

        await page.InvokeAsync(() => page.Find("[data-action='preview']").Click());
        page.WaitForElement("[data-section='preview'] .ms-sql-body", Wait);

        await page.InvokeAsync(() => page.Find("[data-action='apply']").Click());
        page.WaitForElement(".ms-confirm-dialog", Wait);
        page.Find(".ms-confirm-dialog .ms-confirm-label code").TextContent.Should().Be("store.db in default/store.db");
        page.Find(".ms-confirm-dialog p").TextContent.Should().Contain("rewrites the file").And.Contain("every tenant's tables included").And.Contain("store default, database store.db");

        await page.InvokeAsync(() => page.Find("#ms-confirm-input").Input("store.db in default/store.db"));
        await page.InvokeAsync(() => page.Find(".ms-confirm-actions .ms-btn-danger").Click());

        page.WaitForElement("[data-state='applied']", Wait);
        page.Find("[data-state='applied']").TextContent.Should().StartWith("Applied to 'store.db'");
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Matches the options"), Wait);
        context.Activity.GetLatest(10).Should().Contain(static x => x.Action == FisherWords.ApplySchemaAction && x.Outcome == StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task Switching_the_database_throws_the_check_and_the_preview_away_and_the_second_file_is_read_afresh()
    {
        using TempFiles files = new();
        Directory.CreateDirectory(files.FileNamed("a"));
        Directory.CreateDirectory(files.FileNamed("b"));
        files.Touch("b/store.db");
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(
            options =>
            {
                options.Events.TenancyStyle = JasperFx.MultiTenancy.TenancyStyle.Conjoined;
                options.MultiTenantedDatabases(tenants => tenants
                    .AddTenant("a", files.ConnectionStringFor("a/store.db"))
                    .AddTenant("b", files.ConnectionStringFor("b/store.db")));
                options.Schema.For<Sighting>();
            },
            ApplyAllowed);
        await using FisherComponentContext _ = context;

        // File a does not exist: the check says so.
        await context.State.SetScopeAsync("default", "a", null, Xunit.TestContext.Current.CancellationToken);
        await page.InvokeAsync(() => page.Find("[data-action='check']").Click());
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not created"), Wait);

        // File b, of the same name, is a different file: the page starts again, with nothing of a's on it.
        await context.State.SetScopeAsync("default", "b", null, Xunit.TestContext.Current.CancellationToken);
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not checked"), Wait);
        page.WaitForElement("[data-state='not-checked']", Wait);
        page.FindAll("[data-section='compare']").Should().BeEmpty();

        await page.InvokeAsync(() => page.Find("[data-action='preview']").Click());
        page.WaitForElement("[data-section='preview'] .ms-sql-body", Wait);
        page.Find("[data-action='apply']").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-fact='file'] .ms-kv-value").TextContent.Should().Be("store.db");
        page.Find("[data-badge='status']").TextContent.Should().Be("Differs from the options");

        // And back: b's preview and its Apply do not stay on a's page.
        await context.State.SetScopeAsync("default", "a", null, Xunit.TestContext.Current.CancellationToken);
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not checked"), Wait);
        page.FindAll("[data-section='preview']").Should().BeEmpty();
        page.Find("[data-action='apply']").HasAttribute("disabled").Should().BeTrue("there is no preview to apply for this file");
    }

    [Fact]
    public void The_modules_sidebar_lists_the_Schema_page_in_its_Database_section()
    {
        using ServiceProvider host = FisherHost.Build();

        StudioNavSection database = FisherDescriptor.Instance.Navigation(host.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>()).Single(static x => x.Title == "Database");

        database.Items.Select(static x => x.Label).Should().Equal("Tables", "Connection", "Relationships", "Storage", "Schema");
        database.Items[^1].Route.Should().Be("fisher/schema");
        FisherRoutes.SchemaRoute.Should().Be("fisher/schema");
    }

    /// <summary>UX3-STORE-REPORTS (D55): the header, the About holding the lead word for word, one marked main content, and apply as a neutral button where the panel stood.</summary>
    [Fact]
    public async Task The_page_leads_with_a_header_whose_about_holds_the_lead_and_apply_is_a_neutral_button()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), ApplyAllowed);
        await using FisherComponentContext _ = context;

        page.WaitForElement("[data-state='not-checked']", Wait);

        page.Find("h1.ms-page-title").TextContent.Should().Be("Schema");
        page.Find(".ms-about [data-note='lead']").TextContent.Should().Be(FisherWords.SchemaLead);
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.Find("[data-ms-main] .ms-schema-toolbar").Should().NotBeNull();

        page.FindAll(".ms-menu-button").Should().BeEmpty("a menu with one item is no menu");
        page.Find(".ms-schema-apply").ClassList.Should().NotContain("ms-btn-danger");
        page.FindAll(".ms-btn-danger").Should().BeEmpty("the danger style is the dialog's confirming button's");

        // The caution stays a visible line; what an apply is opens in the hint beside the button.
        page.Find("[data-note='caution']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        page.Find(".ms-hint-popover [data-note='apply']").TextContent.Should().Be(FisherWords.SchemaApplyNote);

        // The empty state is a notice that stays visible, with the words it had.
        page.Find("[data-state='not-checked']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }
}
