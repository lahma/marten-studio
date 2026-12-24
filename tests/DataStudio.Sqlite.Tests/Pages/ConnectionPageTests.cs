using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>The Connection page (<c>/sqlite/database/connection</c>): its sections over a real file, and every state the readers can hand it.</summary>
public class ConnectionPageTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static async Task<(SqliteComponentContext Context, IRenderedComponent<SqliteConnectionPage> Page)> Over(string connectionString)
    {
        SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(connectionString))).ReadyAsync();

        return (context, context.Render<SqliteConnectionPage>());
    }

    private static async Task<(SqliteComponentContext Context, IRenderedComponent<SqliteConnectionPage> Page)> With(ISqliteConnectionReader reader)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path))),
            services => services.AddScoped(_ => reader)).ReadyAsync();

        return (context, context.Render<SqliteConnectionPage>());
    }

    private static string Text(IRenderedComponent<SqliteConnectionPage> page) => page.Find(".ms-sqlite-conn").TextContent;

    [Fact]
    public async Task It_draws_every_section_over_a_real_file()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await Over(TestDatabase.HostString(path) + ";Foreign Keys=True");
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-library", Wait);

        page.FindAll(".ms-fact-line .ms-fact-label").Select(static x => x.TextContent).Should().Equal("Database", "SQLite", "Journal", "Opened as");
        page.Find(".ms-fact-line .ms-fact-value").TextContent.Should().Be(path);
        page.FindAll(".ms-fact-line .ms-fact-value").Select(static x => x.TextContent).Should().Contain(["WAL", "ReadWriteCreate"]);

        page.Find("[data-keyword='Foreign Keys'] .ms-conn-value").TextContent.Should().Be("True");
        page.Find("[data-keyword='Mode'] .ms-conn-value").TextContent.Should().Be("not set");
        page.Find("[data-keyword='Mode'] .ms-conn-default").TextContent.Should().Be("ReadWriteCreate");

        page.Find("#conn-opens").TextContent.Should().Contain("Mode=ReadOnly").And.Contain("Pooling=False").And.Contain("2 seconds").And.Contain("query_only").And.Contain("64 MiB").And.Contain("QueryTimeout (30 s)");

        string file = page.Find("#conn-file").TextContent;
        file.Should().Contain("page_size").And.Contain("auto_vacuum").And.Contain("encoding").And.Contain("user_version").And.Contain("application_id").And.Contain("WAL");

        string library = page.Find("#conn-library").TextContent;
        library.Should().Contain("sqlite_version()").And.Contain("sqlite_source_id()");
        page.Find("#conn-library details").HasAttribute("open").Should().BeFalse("the compile options are collapsed");
        page.Find("#conn-library details [role='region']").GetAttribute("aria-label").Should().Be("Compile options");
    }

    [Fact]
    public async Task The_keyword_table_has_the_shape_the_stylesheets_stacked_cards_expect()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await Over(TestDatabase.HostString(path));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-conn-settings-table", Wait);

        // Under 720px a row is a card (display: block, which takes a table's meaning away), so the roles say it again and each cell names itself.
        page.Find(".ms-conn-settings-table").GetAttribute("role").Should().Be("table");
        page.FindAll(".ms-conn-settings-table tbody th[scope='row'][role='rowheader'].ms-conn-keyword").Should().NotBeEmpty();
        page.FindAll(".ms-conn-settings-table tbody tr").Should().OnlyContain(static x => x.GetAttribute("role") == "row" && x.QuerySelectorAll("th").Length == 1);
        page.FindAll(".ms-conn-settings-table tbody td").Should().OnlyContain(static x => x.GetAttribute("role") == "cell");
        page.FindAll(".ms-conn-settings-table td.ms-conn-default").Should().OnlyContain(static x => x.GetAttribute("data-label") == "Default");
    }

    [Fact]
    public async Task The_settings_that_belong_to_each_connection_are_a_sentence_and_never_a_value()
    {
        using TempFolder folder = new();
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await Over(TestDatabase.HostString(TestDatabase.Create(folder)));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-per-connection", Wait);

        page.Find("#conn-per-connection").TextContent.Should().Contain("belong to each connection").And.Contain("Foreign Keys").And.Contain("Entity Framework Core");
        page.FindAll("#conn-per-connection table, #conn-per-connection dl").Should().BeEmpty("the studio's own values are not the application's");
        Text(page).Should().NotContain("synchronous =").And.NotContain("cache_size =");
    }

    [Fact]
    public async Task A_rollback_journal_gets_the_sentence_about_each_connections_own_choice()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(PageFacts.Connection(journal: "delete"), PageFacts.Description("Data Source=host.db"))));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-file", Wait);

        page.Find(".ms-fact-line .ms-fact:nth-child(3) .ms-fact-value").TextContent.Should().Be("rollback journal");
        page.Find("#conn-file").TextContent.Should().Contain("each application connection chooses delete, truncate, persist, memory or off for itself");
    }

    [Fact]
    public async Task A_password_is_only_set_or_not_set_and_the_connection_string_is_never_shown()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        // The password makes the studio's own connection ask for a key, which a read-only guard does not allow: the read fails, and the settings are still described.
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await Over(TestDatabase.HostString(path) + ";Password=hunter2");
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-string", Wait);

        page.Find("[data-keyword='Password'] .ms-conn-value").TextContent.Should().Be("set");
        page.Markup.Should().NotContain("hunter2").And.NotContain("Password=").And.NotContain(TestDatabase.HostString(path), "the string itself is never on the page, only its settings");
    }

    [Fact]
    public async Task A_uri_is_its_path_and_its_parameters_with_an_undocumented_value_withheld()
    {
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            description: PageFacts.Description("Data Source=file:app.db?mode=ro&vfs=unix&key=hunter2&hexkey=ABCD"));

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-sqlite-uri-parameters", Wait);

        page.FindAll(".ms-sqlite-uri-parameters tbody tr").Select(static x => (x.Children[0].TextContent, x.Children[1].TextContent)).Should().Equal(
            ("mode", "ro"), ("vfs", "unix"), ("key", "withheld"), ("hexkey", "withheld"));
        page.Markup.Should().NotContain("hunter2").And.NotContain("ABCD");
    }

    [Fact]
    public async Task A_uri_that_repeats_a_parameter_renders_each_occurrence()
    {
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            description: PageFacts.Description("Data Source=file:app.db?key=a&key=b&vfs=x&vfs=x"));

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-sqlite-uri-parameters", Wait);

        page.FindAll(".ms-sqlite-uri-parameters tbody tr").Select(static x => (x.Children[0].TextContent, x.Children[1].TextContent)).Should().Equal(
            ("key", "withheld"), ("key", "withheld"), ("vfs", "x"), ("vfs", "x"));
    }

    [Fact]
    public async Task A_library_older_than_3_50_2_gets_the_cve_notice_which_stays_visible()
    {
        SqliteConnectionFacts facts = PageFacts.Connection(version: "3.50.1");
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            facts,
            PageFacts.Description("Data Source=host.db"),
            native: "e_sqlite3",
            notices: SqliteConnectionNotices.For("3.50.1", sharedMemory: false, "30").ToArray());

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-notice='old-library']", Wait);

        page.Find("[data-notice='old-library']").TextContent.Should().Contain("SQLite 3.50.1 is older than 3.50.2").And.Contain("CVE-2025-6965");
        page.Find("[data-notice='old-library']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the notice that changes how the version is read is one line on the page, not folded");
    }

    [Fact]
    public async Task A_current_library_has_no_notice()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(PageFacts.Connection(version: "3.50.2"), PageFacts.Description("Data Source=host.db"))));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-library", Wait);

        page.FindAll(".ms-conn-notice").Should().BeEmpty();
        page.Find(".ms-fact-line .ms-fact:nth-child(2) .ms-fact-value").TextContent.Should().Be("3.50.2");
    }

    [Fact]
    public async Task A_shared_memory_database_is_named_as_one_and_carries_the_locking_notice()
    {
        SqliteConnectionDescription description = PageFacts.Description("Data Source=cache;Mode=Memory;Cache=Shared");
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            description: description,
            notices: SqliteConnectionNotices.For("3.50.4", sharedMemory: true, "30").ToArray());

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-notice='shared-memory']", Wait);

        page.Find(".ms-fact-line .ms-fact-value").TextContent.Should().Be("shared memory database cache");
        page.Find("[data-notice='shared-memory']").TextContent.Should().Contain("SQLITE_LOCKED").And.Contain("shared cache");
    }

    [Fact]
    public async Task The_native_library_row_is_left_out_when_there_is_no_name()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db"), native: null)));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-library", Wait);

        page.Find("#conn-library").TextContent.Should().NotContain("Native library");
    }

    [Fact]
    public async Task A_native_library_is_named_when_there_is_one()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db"), native: "e_sqlite3")));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-library", Wait);

        page.Find("#conn-library").TextContent.Should().Contain("Native library").And.Contain("e_sqlite3");
    }

    [Fact]
    public async Task A_refused_visitor_is_told_so_and_sees_no_section()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(SqliteConnectionRead.Refused(SqliteWords.ConnectionNotAuthorized, DateTimeOffset.UnixEpoch)));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-conn-refusal", Wait);

        page.Find(".ms-conn-refusal").TextContent.Should().Contain("Your account may not see how this database is connected to");
        page.FindAll("section.ms-section").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: the refusal is the page's main content").Which.ClassList.Should().Contain("ms-conn-refusal");
    }

    /// <summary>UX3-POLISH-2 6 (D55): a loading line carries no marker, because the browser tests wait on the marker as the sign that the page has loaded; the settled page has exactly one.</summary>
    [Fact]
    public async Task While_the_read_runs_there_is_no_main_content_and_once_it_ends_there_is_one()
    {
        FakeConnectionReader reader = new(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db")))
        {
            Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForAssertion(() => reader.Reads.Should().BeGreaterThan(0), Wait);
        page.FindAll(".ms-loading-spinner").Should().ContainSingle("the read is still running");
        page.FindAll("[data-ms-main]").Should().BeEmpty("a loading line is not a main content");

        reader.Gate.SetResult();
        page.WaitForElement("section.ms-section", Wait);
        page.FindAll(".ms-loading-spinner").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }

    [Fact]
    public async Task A_source_that_cannot_be_resolved_says_why_in_the_resolvers_words()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(SqliteConnectionRead.Refused(SqliteWords.NoDataSourceRegistered("elsewhere"), DateTimeOffset.UnixEpoch)));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-conn-refusal", Wait);

        page.Find(".ms-conn-refusal").TextContent.Should().Contain("No data source is registered under 'elsewhere'");
    }

    [Fact]
    public async Task A_database_that_cannot_be_read_still_has_its_settings_and_the_sentence()
    {
        SqliteConnectionRead read = new(
            null, "db", PageFacts.Description("Data Source=host.db"), null, SqliteWords.OverviewUnreadable("x"), null, [], DateTimeOffset.UnixEpoch);

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-conn-unreadable", Wait);

        page.Find(".ms-conn-unreadable").TextContent.Should().Be("The database could not be read: x");
        page.FindAll("[data-keyword]").Should().NotBeEmpty();
        page.FindAll("#conn-library, #conn-file").Should().BeEmpty("they are what the database itself says");
    }

    [Fact]
    public async Task Refresh_reads_again()
    {
        FakeConnectionReader reader = new(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db")));
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-string", Wait);
        reader.Reads.Should().Be(1);

        await page.InvokeAsync(() => page.Find(".ms-conn-actions button").ClickAsync());
        page.WaitForAssertion(() => reader.Reads.Should().Be(2), Wait);
    }

    // -------------------------------------------------------------------------------------------------
    // Page anatomy (D55): a report, whose settings are its main content
    // -------------------------------------------------------------------------------------------------

    private static string Collapse(string text) => string.Join(' ', text.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task The_lead_is_the_about_of_the_shells_header_and_stands_nowhere_else()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db"))));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-string", Wait);

        page.Find(".ms-page-head h1.ms-page-title").TextContent.Should().Be("Connection");
        AngleSharp.Dom.IElement about = page.Find("#ms-about-sqlite-connection");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");
        Collapse(about.TextContent).Should().Be(SqliteWords.ConnectionLead);
        page.FindAll(".ms-conn-lead").Should().OnlyContain(static x => x.Closest(".ms-about") != null);
        page.FindAll(".ms-page-head .ms-conn-actions button").Select(static x => x.TextContent.Trim()).Should().Equal("Refresh");
    }

    [Fact]
    public async Task The_connection_strings_settings_are_the_one_main_content()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(PageFacts.ConnectionRead(description: PageFacts.Description("Data Source=host.db"))));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-string", Wait);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.Id.Should().Be("conn-string");
    }

    [Fact]
    public async Task A_sections_explanation_is_a_hint_beside_its_title_and_the_two_long_notes_are_folded()
    {
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            description: PageFacts.Description("Data Source=file:app.db?mode=ro&key=hunter2"));

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-sqlite-uri-parameters", Wait);

        Collapse(page.Find("h3.ms-conn-subtitle .ms-hint [popover]").TextContent).Should().Be(SqliteWords.UriParametersNote);
        Collapse(page.Find("#conn-library-title .ms-hint [popover]").TextContent).Should().Be(SqliteWords.CompileOptionsNote);
        page.FindAll(".ms-conn-section > p.ms-muted").Should().BeEmpty("no explanation stands as text");

        foreach (string id in new[] { "#conn-opens", "#conn-per-connection" })
        {
            AngleSharp.Dom.IElement fold = page.Find(id + " details.ms-collapsible");
            fold.HasAttribute("open").Should().BeFalse(id + " is detail on request");
            fold.GetAttribute("data-ms-remember").Should().StartWith("sqlite/connection/");
        }
    }

    [Fact]
    public async Task The_notices_the_page_keeps_are_visible_lines_outside_the_about_and_any_fold()
    {
        SqliteConnectionRead read = PageFacts.ConnectionRead(
            PageFacts.Connection(version: "3.50.1"),
            PageFacts.Description("Data Source=cache;Mode=Memory;Cache=Shared"),
            notices: SqliteConnectionNotices.For("3.50.1", sharedMemory: true, "30").ToArray()) with { Failure = "The database could not be read: x" };

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-notice='shared-memory']", Wait);

        foreach (string selector in new[] { "[data-notice='old-library']", "[data-notice='shared-memory']", ".ms-conn-unreadable" })
        {
            AngleSharp.Dom.IElement notice = page.Find(selector);
            notice.TextContent.Should().NotBeNullOrWhiteSpace(selector);
            notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull(selector + " changes how the page is read, so it is not folded");
        }
    }

    [Fact]
    public async Task A_connection_string_the_provider_cannot_read_is_a_visible_line_in_the_main_content()
    {
        SqliteConnectionRead read = PageFacts.ConnectionRead(description: null);

        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(new FakeConnectionReader(read));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("#conn-string", Wait);

        AngleSharp.Dom.IElement line = page.Find("#conn-string p");
        line.TextContent.Should().Be(SqliteWords.ConnectionStringUnreadable);
        line.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
    }

    [Fact]
    public async Task A_refusal_is_a_visible_line_and_the_main_content()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteConnectionPage> page) = await With(
            new FakeConnectionReader(SqliteConnectionRead.Refused(SqliteWords.ConnectionNotAuthorized, DateTimeOffset.UnixEpoch)));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-conn-refusal", Wait);

        page.Find(".ms-conn-refusal").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        page.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: a settled state draws one main content, and here it is the refusal").Which.ClassList.Should().Contain("ms-conn-refusal");
        page.FindAll(".ms-fact-line").Should().BeEmpty("there is nothing to describe");
    }
}
