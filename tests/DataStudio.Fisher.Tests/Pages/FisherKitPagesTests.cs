using AngleSharp.Dom;

using Bunit;

using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Components.Pages.Relationships;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Modules;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>
/// The SQLite pages a Fisher host draws say Fisher's words: the owner badges of the classification (P401E), the Rows card of a table the store keeps for itself, and the Relationships hint of a
/// flat table. Each is rendered over a real Fisher file as the circuit renders it, and the SQLite module's own render of the same part (<c>BrowserPagesTests</c>, <c>SqliteWordsTests</c>) keeps today's text.
/// </summary>
public sealed class FisherKitPagesTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static async Task<FisherComponentContext> ContextAsync(ClassifiedFisherFile file) =>
        await new FisherComponentContext(
            options => ClassifiedFisherFile.Configure(options, file.FilePath, file.SchemaName, withGhost: false),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

    private static IElement RowOf(IRenderedComponent<DatabaseObjects> page, string table) =>
        page.FindAll(".ms-db-relations tbody tr")
            .Single(row => row.QuerySelector(".ms-db-name")?.TextContent.EndsWith(table, StringComparison.Ordinal) == true);

    [Fact]
    public async Task The_browser_draws_whose_each_table_is_with_Fishers_name()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await ContextAsync(file);
        context.Services.GetRequiredService<IDatabaseSettings>().Text.HasObjectOwners.Should().BeTrue();

        context.Navigate("studio/sqlite/database");
        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        page.FindAll(".ms-db-relations thead th").Select(static x => x.TextContent.Trim()).Should().Contain("Owner");

        // A document table is a collection chip; a flat table the store's, browsable; bookkeeping is the store's own; the application's is "not a store's" (#292: whose design it is is Storage's to say).
        RowOf(page, "doc_customer").QuerySelector(".ms-db-owner-document").Should().NotBeNull();
        RowOf(page, ClassifiedFisherFile.ApplicationTable).QuerySelector(".ms-db-owner")!.TextContent.Trim().Should().Be("not a store's");
        RowOf(page, file.FlatTable).QuerySelector(".ms-db-owner-managed")!.TextContent.Trim().Should().Be("Fisher-managed");

        IElement[] internals = [.. page.FindAll(".ms-db-relations .ms-db-owner-internal")];

        internals.Should().NotBeEmpty("the event store's bookkeeping and the full-text objects are the store's own");
        internals.Select(static x => x.TextContent.Trim()).Should().OnlyContain(static x => x == "Fisher internal");
        page.Markup.Should().NotContain("the store library");
    }

    [Fact]
    public async Task The_owner_filter_is_drawn_with_Fishers_words_because_its_configuration_declares_tables()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/sqlite/database");
        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        DatabaseText text = FisherText.Instance;

        text.ConfigurationDeclaresTables.Should().BeTrue();
        page.FindAll("[title]").Select(static x => x.GetAttribute("title")).Should().Contain([text.OwnerFilterStoreTitle, text.OwnerFilterOtherTitle]);
        text.OwnerFilterStoreTitle.Should().Contain("Fisher");
    }

    [Fact]
    public async Task A_table_the_store_keeps_for_itself_says_so_in_Fishers_name_and_its_rows_are_not_read()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await ContextAsync(file);
        string bookkeeping = file.Objects().Where(static x => x.Type == "table").Select(static x => x.Name)
            .First(static x => x.StartsWith("fi_", StringComparison.Ordinal) && !x.StartsWith("fi_doc_", StringComparison.Ordinal));

        context.Navigate("studio/sqlite/database/object?schema=main&tab=rows&name=" + bookkeeping);
        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-rows-card").Should().NotBeNull(), Wait);

        page.Find(".ms-db-rows-card-title").TextContent.Should().Be("Fisher's own bookkeeping is never browsed raw");
        page.Find(".ms-db-rows-card .ms-muted").TextContent.Should().Be(FisherText.Instance.StoreInfrastructureRowsDenial);
        page.FindAll(".ms-db-flag-marten").Select(static x => x.TextContent).Should().NotBeEmpty().And.OnlyContain(static x => x == "F", "the rail marks the store's tables with its initial");
        page.Markup.Should().NotContain("the store library");
    }

    [Fact]
    public async Task A_document_tables_card_and_badge_open_its_collection_in_Documents()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/sqlite/database/object?schema=main&tab=rows&name=fi_doc_customer");
        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-rows-card a").Should().NotBeNull(), Wait);

        IElement open = page.Find(".ms-db-rows-card a");
        open.TextContent.Should().Be("Open customer in Documents");
        open.GetAttribute("href").Should().StartWith("fisher/documents/customer?").And.Contain("store=default");
        page.Find("a.ms-db-owner-document").GetAttribute("href").Should().Be(open.GetAttribute("href"));
    }

    [Theory]
    [InlineData("fi_events")]
    [InlineData("fi_streams")]
    public async Task An_event_store_tables_card_opens_Streams_the_Feed_and_Projections(string table)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/sqlite/database/object?schema=main&tab=rows&name=" + table);
        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-rows-card a").Should().HaveCount(3), Wait);

        IElement[] links = [.. page.FindAll(".ms-db-rows-card a")];
        links.Select(static x => x.TextContent).Should().Equal(["Open Streams", "Feed", "Projections"]);
        links.Select(static x => x.GetAttribute("href")!.Split('?')[0]).Should().Equal(["fisher/events/streams", "fisher/events/feed", "fisher/projections"]);
        page.Find("a.ms-db-owner-events").GetAttribute("href").Should().Be(links[0].GetAttribute("href"));
    }

    [Fact]
    public async Task Another_stores_document_table_in_a_shared_file_links_to_nothing()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();

        await using (DocumentStore archive = DocumentStore.For(FisherStoreOwnershipTests.ConfigureArchive(file.FilePath)))
        {
            await archive.ApplyAllConfiguredChangesToDatabaseAsync(Xunit.TestContext.Current.CancellationToken);
        }

        await using FisherComponentContext context = new(
            options => ClassifiedFisherFile.Configure(options, file.FilePath, null, withGhost: false),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true });
        context.Services.AddFisherStore<IArchiveStore>(FisherStoreOwnershipTests.ConfigureArchive(file.FilePath));
        await context.ReadyAsync();

        context.Navigate("studio/sqlite/database/object?schema=main&tab=rows&name=reports_fi_doc_part");
        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-rows-card").Should().NotBeNull(), Wait);

        // This store's Documents does not hold that store's table, and the visitor is not told whose it is.
        page.FindAll(".ms-db-rows-card a").Should().BeEmpty();
        page.FindAll("a.ms-db-owner").Should().BeEmpty();
    }

    [Fact]
    public async Task A_flat_tables_relationships_hint_says_Fisher_manages_it()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();

        // A key from a table of the application's to the flat table, so that the flat table is a node of the graph.
        await using (SqliteConnectionScope connection = new(file.ConnectionString))
        {
            connection.Execute("create table app_links (id integer primary key, metric text references " + file.FlatTable + " (id))");
        }

        await using FisherComponentContext context = await ContextAsync(file);

        context.Navigate("studio/sqlite/database/relationships");
        IRenderedComponent<Relationships> page = context.Render<Relationships>();

        page.WaitForAssertion(() => page.Markup.Should().Contain("main." + file.FlatTable + " - Fisher-managed"), Wait);
        page.Markup.Should().NotContain("the store library-managed");
    }

    [Fact]
    public void The_words_name_Fisher_where_a_store_is_named_and_the_options_of_the_module()
    {
        DatabaseText text = FisherText.Instance;

        text.StoreName.Should().Be("Fisher");
        text.HasObjectOwners.Should().BeTrue();
        text.ConfigurationDeclaresTables.Should().BeTrue();

        string[] sentences =
        [
            text.StoreInternalTitle, text.OwnerFilterStoreTitle, text.OwnerFilterOtherTitle, text.StoreDependencyDenial, text.StoreOwnObjects, text.StoreDocumentRowsDenial,
            text.StoreEventStoreRowsDenial, text.StoreInfrastructureRowsDenial, text.OutboundStoreDocumentReason, text.InboundStoreDocumentReason,
        ];

        sentences.Should().OnlyContain(static x => x.Contains("Fisher", StringComparison.Ordinal) && !x.Contains("store library", StringComparison.OrdinalIgnoreCase));
        text.BrowseCapabilityDenial.Should().Contain("FisherOptions.Capabilities.BrowseDatabase").And.Contain("Fisher does not own");
        text.DefinitionCapabilityDenial.Should().Contain("FisherOptions.Capabilities.ViewDefinitions");
    }
}
