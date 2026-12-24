using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Firebird.Components.Pages;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>The storage page over a reader and a measure that answer without a server.</summary>
public class FirebirdStoragePageTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static async Task<FirebirdComponentContext> ContextAsync(
        FirebirdPageRead<FirebirdStorageFacts> read,
        Measure? measure = null,
        Action<FirebirdOptions>? configure = null) =>
        await new FirebirdComponentContext(
            options =>
            {
                options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
                options.Capabilities.BrowseDatabase = true;
                configure?.Invoke(options);
            },
            services =>
            {
                services.AddScoped<IFirebirdStorageReader>(_ => new Answer(read));
                services.AddScoped<IFirebirdMeasureService>(_ => measure ?? new Measure(PageSamples.ReadAt));
                services.AddAuthorization(static options => options.AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false)));
            }).ReadyAsync();

    private static async Task<IRenderedComponent<FirebirdStoragePage>> RenderAsync(FirebirdComponentContext context, string until = ".ms-storage-section")
    {
        IRenderedComponent<FirebirdStoragePage> page = context.Render<FirebirdStoragePage>();
        await page.WaitForAssertionAsync(() => page.FindAll(until).Should().NotBeEmpty());
        return page;
    }

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    private static string Setting(IRenderedComponent<FirebirdStoragePage> page, string key) => Text(page.FindAll(".ms-firebird-settings .ms-kv-row")
        .Single(x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() == key).QuerySelector(".ms-firebird-setting-value")!);

    [Theory]
    [InlineData(3, "not reported before Firebird 4.0")]
    [InlineData(4, "not encrypted")]
    [InlineData(5, "not encrypted")]
    public async Task Every_setting_has_its_value_a_sentence_and_a_link(int major, string encryption)
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(major)));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Storage");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        Setting(page, "Size").Should().Be("7.8 MiB");
        Setting(page, "Page size").Should().Be("8,192 bytes");
        Setting(page, "Page cache").Should().Be("2,048 pages");
        Setting(page, "Sweep interval").Should().Be("20,000");
        Setting(page, "Forced writes").Should().Be("on");
        Setting(page, "Linger").Should().Be("60 s");
        Setting(page, "Backup state").Should().Be("normal");
        Setting(page, "Encryption").Should().Be(encryption);
        page.FindAll(".ms-firebird-settings .ms-kv-row").Should().AllSatisfy(
            row => row.QuerySelector("a.ms-firebird-doc")!.GetAttribute("href").Should().StartWith("https://firebirdsql.org/"));
        page.Markup.Should().NotContain("apppw");
    }

    [Fact]
    public async Task Indexes_are_listed_with_their_selectivity_and_the_inactive_ones_marked()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);
        string[] rows = [.. page.FindAll(".ms-firebird-indexes tbody tr").Select(Text)];

        rows.Should().HaveCount(3);
        rows[0].Should().Contain("IX_ORDERS_STATE").And.Contain("0.5");
        rows[1].Should().Contain("unique").And.Contain("0.000001");
        rows[2].Should().Contain("not computed").And.Contain("inactive");
        page.Find(".ms-firebird-formats tbody tr").TextContent.Should().Contain("12 of 255");
    }

    [Fact]
    public async Task Every_tables_name_links_to_its_page_and_the_numbers_headings_are_classed_as_their_cells()
    {
        Measure measure = new(PageSamples.ReadAt)
        {
            Tables = [new("ORDERS", 16000, 92, 320000, 360.67, [new("PK_ORDERS", 2, 236, 320000)])],
        };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), measure);
        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        await page.Find("button[data-action='measure']").ClickAsync();
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-measured tbody tr").Should().NotBeEmpty());

        foreach ((string table, int column) in new[]
        {
            (".ms-firebird-indexes", 1), (".ms-firebird-formats", 0), (".ms-firebird-bounds", 0), (".ms-firebird-measured", 0), (".ms-firebird-measured-indexes", 1),
        })
        {
            page.FindAll(table + " tbody tr").Should().NotBeEmpty().And.AllSatisfy(row =>
            {
                AngleSharp.Dom.IElement link = row.Children[column].QuerySelector("a")!;
                link.GetAttribute("href").Should().Contain("name=" + link.TextContent);
            });

            // A heading over numbers carries the numbers' class, which the stylesheet aligns it by.
            AngleSharp.Dom.IElement[] headings = [.. page.FindAll(table + " thead th")];
            page.FindAll(table + " tbody tr")[0].Children.Select(static x => x.ClassList.Contains("ms-storage-number")).Should()
                .Equal(headings.Select(static x => x.ClassList.Contains("ms-storage-number")), "for {0}", table);
        }

        PageText.AssertSentencesApart(page.Nodes);
    }

    [Fact]
    public async Task The_catalogs_bound_is_said_as_up_to_and_never_as_a_size()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5, pages: 10_000)));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        // Three pointer pages of 1,632 slots of 8 KiB; the table with one, and those the list left out, share a sentence.
        page.FindAll(".ms-firebird-bounds tbody tr").Select(Text).Should().Equal("ORDERS up to 38.3 MiB");
        Text(page.Find(".ms-firebird-bound-rest")).Should().Be("The data pages of every other table take 12.8 MiB at most.");
    }

    [Theory]
    [InlineData(1, "No table's data pages take more than 2.0 MiB.")]
    [InlineData(3, null)]
    public async Task No_bound_is_larger_than_the_database_and_tables_of_one_bound_are_no_list(long pointerPages, string? rest)
    {
        FirebirdStorageFacts facts = PageSamples.Storage(5, pages: 256) with
        {
            PointerPages = new FirebirdListed<FirebirdPointerPagesRow>([new("ORDERS", pointerPages)], rest is null),
        };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(facts));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.FindAll(".ms-firebird-bound-rest").Select(Text).Should().Equal(rest is null ? [] : [rest]);
        page.FindAll(".ms-firebird-bounds tbody tr").Select(Text).Should().Equal(rest is null ? ["ORDERS up to 2.0 MiB"] : []);
        page.FindAll(".ms-firebird-storage").Single().TextContent.Contains(FirebirdWords.ListedFirst(1), StringComparison.Ordinal).Should().Be(rest is null);
    }

    [Fact]
    public async Task A_part_the_login_may_not_read_says_so_in_its_place()
    {
        FirebirdStorageFacts facts = new(PageSamples.Server(5), null, null, null, null);
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(facts));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.FindAll("[data-note$='-unreadable']").Should().HaveCount(4).And.AllSatisfy(x => x.TextContent.Trim().Should().Be("The login may not read this."));
        page.FindAll("button[data-action='measure']").Should().ContainSingle("the measure is not behind what the catalog shows");
    }

    [Fact]
    public async Task A_refusal_and_a_failure_say_why()
    {
        foreach (FirebirdPageRead<FirebirdStorageFacts> read in new[]
        {
            PageSamples.Refused<FirebirdStorageFacts>("You may not."),
            PageSamples.Failed<FirebirdStorageFacts>("The storage could not be read."),
        })
        {
            await using FirebirdComponentContext context = await ContextAsync(read);

            IRenderedComponent<FirebirdStoragePage> page = context.Render<FirebirdStoragePage>();
            await page.WaitForAssertionAsync(() => page.Markup.Should().Contain(read.Refusal ?? read.Failure));

            page.FindAll(".ms-storage-section, button[data-action='measure']").Should().BeEmpty();
        }
    }

    [Fact]
    public async Task The_button_says_how_much_it_reads_and_shows_what_the_measure_gave()
    {
        Measure measure = new(PageSamples.ReadAt)
        {
            Tables =
            [
                new("LINES", 2, 40, 100, 12.5, []),
                new("ORDERS", 16000, 92, 320000, 360.67, [new("PK_ORDERS", 2, 236, 320000)]),
            ],
        };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), measure);
        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        Text(page.Find("button[data-action='measure']")).Should().Be("Measure table sizes (reads 7.8 MiB)");
        page.FindAll(".ms-firebird-measured, [data-note='measured-at']").Should().BeEmpty();

        await page.Find("button[data-action='measure']").ClickAsync();
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-measured tbody tr").Should().HaveCount(2));

        Text(page.FindAll(".ms-firebird-measured tbody tr")[0]).Should().Be("ORDERS 16,000 0 92 % 320,000 361 B");
        Text(page.Find(".ms-firebird-measured-indexes tbody tr")).Should().Be("PK_ORDERS ORDERS 2 236 320,000");

        page.FindAll("[data-note='measured-at']").Should().ContainSingle("what is measured stays through a refresh, and says its own time");

        await page.Find(".ms-firebird-storage-refresh").ClickAsync();
        measure.Runs.Should().Be(1, "a refresh never repeats a measure");
    }

    [Fact]
    public async Task What_was_measured_is_cut_at_the_largest_as_every_list_of_the_page_is()
    {
        Measure measure = new(PageSamples.ReadAt)
        {
            Tables = [.. Enumerable.Range(1, 201).Select(static x => new FirebirdTableSize(
                "T" + x.ToString("000", System.Globalization.CultureInfo.InvariantCulture), x, 50, 10, 20,
                [new("IX" + x.ToString("000", System.Globalization.CultureInfo.InvariantCulture), 1, 1000 - x, 10)]))],
        };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), measure);
        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        await page.Find("button[data-action='measure']").ClickAsync();
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-measured tbody tr").Should().HaveCount(200));

        Text(page.FindAll(".ms-firebird-measured tbody th")[0]).Should().Be("T201");
        page.FindAll(".ms-firebird-measured-indexes tbody tr").Should().HaveCount(200);
        Text(page.FindAll(".ms-firebird-measured-indexes tbody th")[0]).Should().Be("IX001", "the largest index first, whatever its table");
        page.FindAll("p").Count(static x => x.TextContent.Trim() == "The first 200 are shown.").Should().Be(2);
    }

    /// <summary>The numbers are the server's (<c>MON$CRYPT_STATE</c>): 2 is an encryption being taken away, and 3 one being made.</summary>
    [Theory]
    [InlineData(null, "not reported before Firebird 4.0")]
    [InlineData(0, "not encrypted")]
    [InlineData(1, "encrypted")]
    [InlineData(2, "being decrypted")]
    [InlineData(3, "being encrypted")]
    [InlineData(9, "unknown (9)")]
    public void The_encryption_state_is_said_as_the_server_counts_it(int? state, string words) => FirebirdWords.CryptState(state).Should().Be(words);

    [Fact]
    public async Task A_measure_that_is_refused_says_why_below_the_button()
    {
        Measure measure = new(PageSamples.ReadAt) { Message = "The server refused." };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), measure);
        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        await page.Find("button[data-action='measure']").ClickAsync();

        await page.WaitForAssertionAsync(() => page.Find("[data-note='measure-refused']").TextContent.Trim().Should().Be("The server refused."));
    }

    [Theory]
    [InlineData(false, "FirebirdOptions.Capabilities.BrowseDatabase, which is false")]
    [InlineData(true, "FirebirdOptions.ReadOnly is true")]
    public async Task Without_the_capability_the_button_is_off_and_says_which_option_it_needs(bool readOnly, string said)
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), configure: options =>
        {
            options.Capabilities.BrowseDatabase = readOnly;
            options.ReadOnly = readOnly;
        });

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.Find("button[data-action='measure']").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-note='measure-off']").TextContent.Should().Contain(said);
    }

    [Fact]
    public async Task A_visitor_the_write_policy_refuses_finds_the_button_off_with_the_reason()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), configure: static options => options.WriteAuthorizationPolicy = "nobody");

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.Find("button[data-action='measure']").HasAttribute("disabled").Should().BeTrue();
        page.Find(".ms-write-refusal").TextContent.Trim().Should().Be("Your account may not browse the database here.");
        page.FindAll("[data-note='measure-off']").Should().BeEmpty("the capability is on: the refusal is the visitor's, not the application's");
    }

    [Fact]
    public async Task The_size_and_the_tables_lead_the_page_and_the_settings_close_it()
    {
        Measure measure = new(PageSamples.ReadAt) { Tables = [new FirebirdTableSize("MEDIA", 2, 48, 2, 24, []) { BlobPages = 1900 }, new FirebirdTableSize("PLAIN", 9, 60, 90, 20, [])] };
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5)), measure);
        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.FindAll(".ms-storage-section > h2, .ms-storage-section > .ms-heading-row > h2").Select(static x => x.TextContent.Trim())
            .Should().Equal("Table sizes", "Indexes by selectivity", "Record formats", "Settings");
        page.Find("[data-ms-main]").GetAttribute("aria-labelledby").Should().Be("ms-firebird-tables");

        // A section and the region its table scrolls in are both landmarks, so no two of them share a name.
        page.FindAll("section[aria-labelledby], [role='region']")
            .Select(x => x.GetAttribute("aria-label") ?? page.Find("#" + x.GetAttribute("aria-labelledby")).TextContent.Trim())
            .Should().OnlyHaveUniqueItems();
        Text(page.Find(".ms-firebird-size .ms-kv-key")).Should().Be("Size");
        Text(page.Find(".ms-firebird-bounds thead tr")).Should().Be("Table Size of data pages");

        await page.Find("button[data-action='measure']").ClickAsync();
        await page.WaitForAssertionAsync(() => page.FindAll(".ms-firebird-measured tbody tr").Should().HaveCount(2));

        page.FindAll(".ms-firebird-measured thead th").Select(static x => x.TextContent.Trim()).Take(3).Should().Equal("Table", "Data pages", "Blob pages");
        page.FindAll(".ms-firebird-measured tbody tr").Select(static x => x.QuerySelector("th")!.TextContent.Trim()).Should().Equal("MEDIA", "PLAIN");
        page.FindAll(".ms-firebird-measured tbody tr:first-child td").Select(static x => x.TextContent.Trim()).Take(2).Should().Equal("2", "1,900");
    }

    [Fact]
    public async Task Above_four_gibibytes_there_is_the_command_and_no_button()
    {
        await using FirebirdComponentContext context = await ContextAsync(PageSamples.Read(PageSamples.Storage(5, 600_000)));

        IRenderedComponent<FirebirdStoragePage> page = await RenderAsync(context);

        page.FindAll("button[data-action='measure']").Should().BeEmpty();
        page.Find("[data-note='measure-too-large']").TextContent.Should().Contain("gstat -d -i -r \"/data/orders.fdb\"");
    }

    private sealed class Answer(FirebirdPageRead<FirebirdStorageFacts> read) : IFirebirdStorageReader
    {
        public Task<FirebirdPageRead<FirebirdStorageFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) => Task.FromResult(read);
    }

    private sealed class Measure(DateTimeOffset at) : IFirebirdMeasureService
    {
        public IReadOnlyList<FirebirdTableSize>? Tables { get; init; }

        public string? Message { get; init; }

        public int Runs { get; private set; }

        public Task<FirebirdMeasureResult> MeasureAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            Runs++;
            return Task.FromResult(new FirebirdMeasureResult(Tables, Message, at));
        }
    }
}
