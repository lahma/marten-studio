using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Firebird.Components.Pages;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>The overview over a reader that answers without a server: what it shows of a database on each server, and what it shows when there is nothing to show.</summary>
public class FirebirdOverviewPageTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static async Task<FirebirdComponentContext> ContextAsync(
        Task<FirebirdPageRead<FirebirdOverviewFacts>> read, Action<FirebirdOptions>? configure = null) =>
        await new FirebirdComponentContext(
            options =>
            {
                options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
                configure?.Invoke(options);
            },
            services => services.AddScoped<IFirebirdOverviewReader>(_ => new Answer(read))).ReadyAsync();

    private static Task<FirebirdComponentContext> ContextAsync(FirebirdPageRead<FirebirdOverviewFacts> read, Action<FirebirdOptions>? configure = null) =>
        ContextAsync(Task.FromResult(read), configure);

    private static string Row(IRenderedComponent<FirebirdOverview> page, string key) => page.FindAll(".ms-firebird-overview-facts .ms-kv-row")
        .Single(x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() == key).QuerySelector(".ms-kv-value")!.TextContent.Trim();

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    private static async Task<IRenderedComponent<FirebirdOverview>> RenderAsync(FirebirdComponentContext context)
    {
        IRenderedComponent<FirebirdOverview> page = context.Render<FirebirdOverview>();
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-overview-facts").Should().NotBeEmpty());
        return page;
    }

    [Theory]
    [InlineData(3, "3.0.14", "12.0")]
    [InlineData(4, "4.0.7", "13.0")]
    [InlineData(5, "5.0.4", "13.1")]
    public async Task The_database_is_the_main_content_under_the_shared_header(int major, string version, string structure)
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Overview(major)));

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Overview");
        page.Find(".ms-page-head-actions .ms-overview-refresh").TextContent.Trim().Should().Be("Refresh");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-firebird-overview-database");

        // Written out, never with the current culture: the suite runs in fi-FI.
        Row(page, "Database").Should().Be("/data/orders.fdb");
        Row(page, "Firebird").Should().Be(version);
        Row(page, "ODS version").Should().Be(structure);
        Row(page, "SQL dialect").Should().Be("3");
        Row(page, "Page size").Should().Be("8,192 bytes");
        Row(page, "Pages").Should().Be("1,048,576");
        Row(page, "Size").Should().Be("8.0 GiB");
        Row(page, "Default character set").Should().Be("UTF8");
        Row(page, "Owner").Should().Be("APPOWNER");
        Row(page, "Created or restored (server time)").Should().Be("2026-12-20 08:15");
        page.Markup.Should().NotContain("apppw");
    }

    [Fact]
    public async Task The_counts_name_one_in_the_singular_and_link_to_the_browser()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Overview(5)));

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);
        string[] counts = [.. page.FindAll(".ms-fact-line .ms-fact").Select(Text)];

        counts.Should().Contain("12 tables").And.Contain("1 view").And.Contain("3 functions and procedures").And.Contain("1 package").And.Contain("0 domains");
        page.FindAll(".ms-fact-line a").Should().NotBeEmpty();
    }

    [Fact]
    public async Task The_pages_sections_have_headings_of_one_level_and_sentences_that_are_apart()
    {
        await using FirebirdComponentContext context = await ContextAsync(
            PageSamples.Read(PageSamples.Overview(5)), static options => options.Capabilities.ViewDatabaseActivity = true);

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);

        page.FindAll("h2.ms-section-title").Select(Text).Should().Contain("Database").And.Contain("Transactions");
        page.FindAll("h3.ms-section-title").Should().BeEmpty();
        PageText.AssertSentencesApart(page.Nodes);
    }

    /// <summary>The numbers stand once, in the picture with their names; the sentence beside it says what they mean.</summary>
    [Fact]
    public async Task The_transaction_numbers_are_drawn_once_with_one_sentence_of_what_they_mean()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Overview(5)));

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);

        Text(page.Find(".ms-firebird-overview-gap")).Should().Be("Cleanup of old record versions waits behind 193,689 transactions.");

        AngleSharp.Dom.IElement picture = page.Find(".ms-fbact-gap");
        Text(picture).Should().Contain("1,204,118").And.Contain("1,204,331").And.Contain("1,398,020");
        picture.HasAttribute("aria-hidden").Should().BeFalse("it is the one place the numbers stand, so it is read out");
        picture.GetAttribute("aria-label").Should().Be("Transaction numbers");
        page.FindAll(".ms-firebird-overview-monitoring").Should().BeEmpty("the Monitoring page is not drawn without its capability");
    }

    [Fact]
    public async Task With_the_capability_the_numbers_link_to_the_Monitoring_page_with_the_scope()
    {
        await using FirebirdComponentContext context = await ContextAsync(
            PageSamples.Read(PageSamples.Overview(5)), static options => options.Capabilities.ViewDatabaseActivity = true);

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);

        page.Find(".ms-firebird-overview-monitoring").GetAttribute("href").Should().Contain("firebird/activity").And.Contain("orders");
    }

    [Fact]
    public async Task Nothing_the_database_records_is_not_recorded()
    {
        FirebirdOverviewFacts facts = PageSamples.Overview(5) with { Owner = null, Created = null, CharacterSet = null };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(facts));

        IRenderedComponent<FirebirdOverview> page = await RenderAsync(context);

        Row(page, "Owner").Should().Be("not recorded");
        Row(page, "Created or restored (server time)").Should().Be("not recorded");
        Row(page, "Default character set").Should().Be("not recorded");
    }

    [Fact]
    public async Task While_the_database_is_read_the_page_says_so()
    {
        TaskCompletionSource<FirebirdPageRead<FirebirdOverviewFacts>> pending = new();
        await using FirebirdComponentContext context = await ContextAsync(pending.Task);

        IRenderedComponent<FirebirdOverview> page = context.Render<FirebirdOverview>();

        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-overview-facts").Should().BeEmpty());
        page.Markup.Should().Contain("Reading…");
        pending.SetResult(PageSamples.Read(PageSamples.Overview(5)));
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-overview-facts").Should().NotBeEmpty());
    }

    [Fact]
    public async Task A_refusal_and_a_failure_say_why_and_show_no_facts()
    {
        foreach (FirebirdPageRead<FirebirdOverviewFacts> read in new[]
        {
            PageSamples.Refused<FirebirdOverviewFacts>("You may not."),
            PageSamples.Failed<FirebirdOverviewFacts>("The database could not be read."),
        })
        {
            await using FirebirdComponentContext context = await ContextAsync(read);

            IRenderedComponent<FirebirdOverview> page = context.Render<FirebirdOverview>();
            await page.WaitForAssertionAsync(() => page.Markup.Should().Contain(read.Refusal ?? read.Failure));

            page.FindAll(".ms-firebird-overview-facts, .ms-fbact-gap").Should().BeEmpty();
        }
    }

    private sealed class Answer(Task<FirebirdPageRead<FirebirdOverviewFacts>> read) : IFirebirdOverviewReader
    {
        public Task<FirebirdPageRead<FirebirdOverviewFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) => read;
    }
}
