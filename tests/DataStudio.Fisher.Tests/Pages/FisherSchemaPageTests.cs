using System.Reflection;
using DataStudio.Marten.Tests.Support;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Components.Pages.Schema;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services.Settings;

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

    /// <summary>Every capability on: the page has no write to offer even then.</summary>
    private static void Everything(FisherOptions options) => options.Capabilities = FisherCapabilities.All();

    private static Action<global::Fisher.StoreOptions> Outdated(FisherStoreFile file) =>
        options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false, withExtraDuplicate: true, withGhost: true);

    [Fact]
    public async Task Nothing_runs_until_a_button_is_pressed_and_the_page_says_what_it_compares()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), Everything);
        await using FisherComponentContext _ = context;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        page.WaitForElement("[data-state='not-checked']", Wait);

        page.Find("[data-note='lead']").TextContent.Should().Be(FisherWords.SchemaLead);
        page.Find("[data-state='not-checked'] .ms-empty-description").TextContent.Should().Be(FisherWords.SchemaCheckNote);
        page.Find("[data-badge='status']").TextContent.Should().Be("Not checked");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().BeEmpty("nothing is checked yet, so the badge has no tone");
        page.FindAll("[data-section='compare']").Should().BeEmpty();
        FisherFileProof.Of(file.Folder).Should().BeEquivalentTo(before, "rendering the page read nothing and wrote nothing");
    }

    [Fact]
    public async Task A_matching_file_says_so_and_shows_the_file_and_the_host_side_by_side()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));
        await using FisherComponentContext _ = context;

        await page.InvokeAsync(() => page.Find("[data-action='check']").ClickAsync());
        page.WaitForElement("[data-section='compare']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Matches the options");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().Be("success", "a file that matches is drawn in the success tone");
        page.Find("[data-fact='verdict'] .ms-kv-value").TextContent.Should().Be(FisherWords.SchemaMatches);
        page.Find("[data-fact='file'] .ms-kv-value").TextContent.Should().Be("store.db");
        page.Find("[data-fact='size'] .ms-kv-value").TextContent.Should().MatchRegex("^[0-9.]+ KiB$", "the database pages' format");
        page.Find("[data-fact='journal'] .ms-kv-value").TextContent.Should().NotBeNullOrEmpty();
        page.Find("[data-fact='user-version']").Should().NotBeNull();
        page.Find("[data-fact='application-id']").Should().NotBeNull();
        page.Find("[data-fact='fisher-version'] .ms-kv-value").TextContent.Should().StartWith("2.");
        page.Find("[data-fact='store'] .ms-kv-value").TextContent.Should().Be("Default", "the name the header's picker shows the store under");
        page.Find("[data-fact='library-store-name'] .ms-kv-key").TextContent.Should().Be("Fisher's store name");
        page.Find("[data-fact='library-store-name'] .ms-kv-value").TextContent.Should().Be("Main");
        page.Find("[data-fact='schema-name']").Should().NotBeNull();
        page.Find("[data-fact='auto-create']").Should().NotBeNull();
        page.FindAll("[data-table='differences']").Should().BeEmpty();
    }

    [Fact]
    public async Task An_outdated_file_lists_what_differs_and_the_preview_shows_the_sql_and_offers_no_write_with_every_capability_on()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), Everything);
        await using FisherComponentContext _ = context;
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        await page.InvokeAsync(() => page.Find("[data-action='check']").ClickAsync());
        page.WaitForElement("[data-table='differences']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Differs from the options");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().Be("warning", "a file that differs is drawn in the warning tone");
        page.FindAll("[data-table='differences'] tbody tr").Select(static x => x.TextContent).Should().Contain(static x => x.Contains("ghost", StringComparison.OrdinalIgnoreCase) && x.Contains(FisherWords.SchemaObjectMissing, StringComparison.Ordinal));

        await page.InvokeAsync(() => page.Find("[data-action='preview']").ClickAsync());
        page.WaitForElement("[data-section='preview'] .ms-sql-body", Wait);

        page.Find("[data-section='preview']").TextContent.Should().Contain(FisherWords.SchemaPreviewNote);
        page.Find("[data-note='caution']").TextContent.Should().Be(FisherWords.SchemaMigrationCaution).And.Contain("rewrites the file");
        page.Find("[data-note='caution']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("what the migration does to the file is a visible line over its SQL");
        page.Find(".ms-hint-popover [data-note='migration']").TextContent.Should().Be(FisherWords.SchemaMigrationNote).And.Contain("AutoCreate.CreateOrUpdate").And.Contain("never with AutoCreate.All");
        page.FindAll(".ms-fisher-schema button[data-action]").Select(static x => x.GetAttribute("data-action")).Should().Equal("check", "preview");
        page.FindAll(".ms-confirm-dialog, .ms-btn-danger, .ms-menu-button, .ms-capability-disabled, .ms-write-refusal").Should().BeEmpty();
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public void No_sentence_of_the_module_calls_a_migration_additive_or_safe()
    {
        string[] sentences =
            [.. typeof(FisherWords).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(static x => x.PropertyType == typeof(string)).Select(static x => (string) x.GetValue(null)!)];

        sentences.Should().NotBeEmpty().And.NotContain(static x => x.Contains("additive", StringComparison.OrdinalIgnoreCase) || x.Contains("safe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_missing_file_is_shown_as_not_created_and_nothing_is_made()
    {
        using TempFiles files = new();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(
            options => FisherStoreFile.Configure(options, files.FileNamed("store.db"), tenanted: false));
        await using FisherComponentContext _ = context;

        await page.InvokeAsync(() => page.Find("[data-action='check']").ClickAsync());
        page.WaitForElement("[data-section='compare']", Wait);
        await page.InvokeAsync(() => page.Find("[data-action='preview']").ClickAsync());
        page.WaitForElement("[data-note='preview']", Wait);

        page.Find("[data-badge='status']").TextContent.Should().Be("Not created");
        ChipTones.Of(page.Find("[data-badge='status']")).Should().BeEmpty("a file that is not created cannot be compared, so the badge has no tone");
        page.Find("[data-note='check']").TextContent.Should().Be(FisherWords.SchemaNotCreated("store.db"));
        page.Find("[data-note='preview']").TextContent.Should().Be(FisherWords.SchemaPreviewNotCreated);
        page.FindAll("[data-note='caution']").Should().BeEmpty("there is no SQL to warn about");
        files.Entries().Should().BeEmpty();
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
            });
        await using FisherComponentContext _ = context;

        // File a does not exist: the check says so.
        await context.State.SetScopeAsync("default", "a", null, Xunit.TestContext.Current.CancellationToken);
        await page.InvokeAsync(() => page.Find("[data-action='check']").ClickAsync());
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not created"), Wait);

        // File b, of the same name, is a different file: the page starts again, with nothing of a's on it.
        await context.State.SetScopeAsync("default", "b", null, Xunit.TestContext.Current.CancellationToken);
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not checked"), Wait);
        page.WaitForElement("[data-state='not-checked']", Wait);
        page.FindAll("[data-section='compare']").Should().BeEmpty();

        await page.InvokeAsync(() => page.Find("[data-action='preview']").ClickAsync());
        page.WaitForElement("[data-section='preview'] .ms-sql-body", Wait);
        page.Find("[data-fact='file'] .ms-kv-value").TextContent.Should().Be("store.db");
        page.Find("[data-badge='status']").TextContent.Should().Be("Differs from the options");

        // And back: b's preview does not stay on a's page.
        await context.State.SetScopeAsync("default", "a", null, Xunit.TestContext.Current.CancellationToken);
        page.WaitForAssertion(() => page.Find("[data-badge='status']").TextContent.Should().Be("Not checked"), Wait);
        page.FindAll("[data-section='preview']").Should().BeEmpty();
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

    /// <summary>UX3-STORE-REPORTS (D55): the header, the About holding the lead word for word, and one marked main content.</summary>
    [Fact]
    public async Task The_page_leads_with_a_header_whose_about_holds_the_lead()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        (FisherComponentContext context, IRenderedComponent<Schema> page) = await RenderAsync(Outdated(file), Everything);
        await using FisherComponentContext _ = context;

        page.WaitForElement("[data-state='not-checked']", Wait);

        page.Find("h1.ms-page-title").TextContent.Should().Be("Schema");
        page.Find(".ms-about [data-note='lead']").TextContent.Should().Be(FisherWords.SchemaLead);
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.Find("[data-ms-main] .ms-schema-toolbar").Should().NotBeNull();

        // The empty state is a notice that stays visible, with the words it had.
        page.Find("[data-state='not-checked']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }
}
