using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.StoreKit.Components.Slots;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>
/// What the kit's Overview, Stores, Configuration and Documents pages draw when the module fills no slot (P402-7, MAP-P402 section 2.3): nothing in the places a store module's health, its
/// accepted checks, its connection page and its what-if advice would be - never an empty column, a button that does nothing or a broken page. Fisher fills none in 3.0.
/// </summary>
public sealed class FisherKitWithoutSlotsTests
{
    private static async Task<FisherComponentContext> ContextAsync(FisherStoreFile file) =>
        await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

    [Fact]
    public async Task The_module_fills_no_slot()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        StoreSlots slots = context.Services.GetRequiredService<StoreSlots>();

        slots.Should().BeSameAs(StoreSlots.None);
        slots.HealthBanner.Should().BeNull();
        slots.OverviewHealth.Should().BeNull();
        slots.StoresHealthCell.Should().BeNull();
        slots.DocumentsWhatIf.Should().BeNull();
        slots.ConfigurationAccepted.Should().BeNull();
        slots.ConfigurationConnection.Should().BeNull();
    }

    [Fact]
    public async Task The_overview_has_no_health_tile_and_no_health_region()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/fisher");
        IRenderedComponent<Overview> page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FindAll(".ms-overview-store").Should().ContainSingle());

        // UI-4 D6: the store's heading names it once ("Default" under the key "default" read "DEFAULT DEFAULT"), and its database card names a file, not a server.
        page.Find(".ms-overview-store .ms-section-title").TextContent.Trim().Should().Be("Default");
        page.FindAll(".ms-overview-store .ms-section-key").Should().BeEmpty();
        page.Find(".ms-overview-store").GetAttribute("data-store").Should().Be("default");
        page.Find(".ms-database-card").TextContent.Should().Contain("store.db").And.NotContain("Server");

        page.FindAll(".ms-overview-health-tile").Should().BeEmpty();
        page.FindAll("section.ms-overview-health").Should().BeEmpty();
    }

    [Fact]
    public async Task The_stores_page_has_no_health_column_no_health_link_and_no_Check_all()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/fisher/stores");
        IRenderedComponent<Stores> page = context.Render<Stores>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        page.FindAll("th").Select(static x => x.TextContent.Trim()).Should().Equal("Database", "Name", "Links");
        page.Markup.Should().NotContain("Server", "a file is on no server, so the Stores page draws no server column");
        page.FindAll(".ms-stores-check-all, .ms-stores-check, .ms-stores-health").Should().BeEmpty();
        page.FindAll("tr.ms-table-row a").Select(static x => x.TextContent.Trim()).Should().NotContain("Health");
    }

    [Fact]
    public async Task The_configuration_page_ends_its_connection_sentence_without_a_link_and_has_no_accepted_checks_region()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/fisher/config");
        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Configuration.Configuration> page =
            context.Render<DataStudio.StoreKit.Components.Pages.Configuration.Configuration>();

        page.WaitForAssertion(() => page.FindAll("#config-connections .ms-config-row").Should().NotBeEmpty());

        // UI-4 D5: a database is a file here, identified by the fields a file has, and the table has no server and no port column.
        string intro = string.Join(' ', page.Find(".ms-schema-note").TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        intro.Should().EndWith("identified here by its identity, engine, file name and schema.").And.NotContain("server, port");
        page.Find("[aria-label='Databases table'] table").QuerySelectorAll("th").Select(static x => x.TextContent.Trim())
            .Should().Equal("Identity", "Engine", "Database", "Schema", "Tenants");

        string sentence = string.Join(' ', page.Find("#config-connections").PreviousElementSibling!.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

        sentence.Should().EndWith("about connecting.", "the clause about the connection page is the module's, and Fisher fills none");
        sentence.Should().NotContain("explains");
        page.FindAll("a[href*='database/connection']").Should().BeEmpty();
    }

    [Fact]
    public async Task The_documents_list_skips_the_what_if_region()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/fisher/documents/customer");
        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page =
            context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(parameters => parameters.Add(x => x.Alias, "customer"));

        page.WaitForAssertion(() => page.Markup.Should().Contain("2 documents"));
        page.Markup.Should().NotContain("what-if").And.NotContain("would create");
    }
}
