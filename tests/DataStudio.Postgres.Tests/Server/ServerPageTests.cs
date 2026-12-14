using Bunit;
using DataStudio.Database.Services.Health;

using DataStudio.Marten.Tests.Health;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Postgres.Components.Pages.Server;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Server;
using DataStudio.Postgres.Tests.Components;

using static DataStudio.Postgres.Tests.Server.ServerTestFacts;

using ServerPage = DataStudio.Postgres.Components.Pages.Server.Server;

namespace DataStudio.Postgres.Tests.Server;

/// <summary>System › Server (W5-S2): its sections, the empty platform slot, a hidden setting's sentence, and no capability needed.</summary>
public class ServerPageTests
{
    private sealed class FakeServerPage : IServerPageService
    {
        public ServerPageView View { get; set; } = ServerPageView.Refused(ServerRefusal.Unavailable, "unset");

        public List<StudioScope> Requests { get; } = [];

        public Task<ServerPageView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            Requests.Add(scope);
            return Task.FromResult(View);
        }
    }

    private static ServerPageView View()
    {
        ServerSettingsFacts facts = new(
            Now,
            new PostgresServerFacts(Now, 170011, "17.11", SelfHosted),
            ServerRead<PostgresGrants>.Of(Grants("probe")),
            ServerRead<ServerSettingsRead>.Of(Settings(
                Setting("work_mem", "4096", "kB", "configuration file"),
                Setting("max_connections", "100", null, "configuration file", context: "postmaster") with { PendingRestart = true },
                Setting("enable_seqscan", "on", boot: "on"))),
            ServerRead<ServerExtensionsRead>.Of(new ServerExtensionsRead([new("pg_stat_statements", true, "1.11", "1.11", false)], 1)),
            ServerRead<ServerConnectionPosture>.Of(Posture("app", reading: "probe")),
            [new HealthStatement("select 1 from pg_catalog.pg_settings", [])]);

        return ServerPageService.Build(facts, DataStudio.Postgres.Services.Postgres.PostgresText.Instance, consoleRoleSet: true);
    }

    private static async Task<(PostgresComponentContext Context, FakeServerPage Data)> ContextAsync(ServerPageView view)
    {
        FakeServerPage data = new() { View = view };
        PostgresComponentContext context = new(services => services.AddSingleton<IServerPageService>(data));
        context.Health.WithFindings(
            FakeHealthService.Finding("S04", HealthSeverity.Info, "The application connects to Postgres as a superuser", HealthArea.Server),
            FakeHealthService.Finding("T01", HealthSeverity.Warning, "A table is read whole", HealthArea.Tables));

        return (await context.ReadyAsync(), data);
    }

    [Fact]
    public async Task It_draws_the_server_the_settings_the_extensions_and_the_security_posture()
    {
        (PostgresComponentContext context, FakeServerPage data) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();

        page.WaitForAssertion(() => page.FindAll("section[aria-label='Settings']").Should().ContainSingle());
        page.Find(".ms-page-title").TextContent.Should().Be("Server");
        page.FindAll("section[aria-label]").Select(static x => x.GetAttribute("aria-label"))
            .Should().Equal("Server", "Settings", "Extensions", "Security posture");

        page.Find(".ms-fact-line").TextContent.Should().Contain("PostgreSQL 17.11").And.Contain("self-hosted");
        page.Find(".ms-s2-grants").TextContent.Should().Contain("pg_read_all_stats");
        page.Find(".ms-s2-reading").TextContent.Should().Contain("probe (PostgresOptions.SqlConsoleRole)");

        page.FindAll(".ms-s2-settings-table").Should().NotBeEmpty();
        page.Markup.Should().Contain("4 MB").And.Contain("pending restart");
        page.FindAll(".ms-s2-value").Should().Contain(x => x.GetAttribute("title") == "Changes in postgresql.conf, followed by a reload.");

        page.FindAll(".ms-s2-chip").Select(static x => x.QuerySelector(".ms-s2-chip-name")!.TextContent)
            .Should().Contain("pg_stat_statements").And.Contain("pgstattuple").And.Contain("track_io_timing");

        // The posture is the advisor's own findings for S04-S10 and K05-K08, and nothing else.
        page.FindAll(".ms-s2-finding").Should().ContainSingle().Which.TextContent.Should().Contain("S04");
        page.Markup.Should().NotContain("A table is read whole");

        page.FindAll("table.ms-table").Should().OnlyContain(static x => x.ParentElement!.ClassList.Contains("ms-table-scroll"), "D25");
        data.Requests.Should().NotBeEmpty();
    }

    [Fact]
    public async Task The_platform_slot_is_there_and_renders_nothing()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll("section[aria-label='Security posture']").Should().ContainSingle());

        page.FindComponent<ServerPlatformSlot>().Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public async Task A_hidden_setting_says_which_grant_shows_it()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-setting-hidden").Should().NotBeEmpty());

        page.FindAll(".ms-s2-setting-hidden").Should().Contain(x =>
            x.TextContent.Contains("shared_preload_libraries", StringComparison.Ordinal)
            && x.TextContent.Contains("Hidden from role probe: it needs pg_read_all_settings (pg_monitor includes it).", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_on_the_page_needs_ViewDatabaseActivity()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        context.Options.Capabilities.ViewDatabaseActivity.Should().BeFalse("every capability is off by default (D4)");

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll("section[aria-label]").Should().HaveCount(4));

        page.Markup.Should().NotContain("ViewDatabaseActivity");
        page.FindAll(".ms-s2-refusal").Should().BeEmpty();
        page.FindAll(".ms-s2-unavailable").Should().BeEmpty("every section was read and shown, with no capability on");
        page.Markup.Should().NotContain("10.1.2.3", "the posture's client address is never shown");
    }

    [Fact]
    public async Task A_refusal_is_its_sentence_and_nothing_else()
    {
        (PostgresComponentContext context, _) = await ContextAsync(ServerPageView.Refused(ServerRefusal.StorePolicy, "Your account may not see this database's server."));
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-refusal").Should().ContainSingle());

        page.Find(".ms-s2-refusal").TextContent.Should().Contain("may not see this database's server");
        page.FindAll("section[aria-label]").Should().BeEmpty();
        context.Health.Requests.Should().BeEmpty("a refused visitor's report is not asked for");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // UX3-PG-MONITORS-A: the page's anatomy (D55)
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_shells_header_leads_the_page_the_lead_is_its_About_and_the_settings_are_the_main_content()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-settings-table").Should().NotBeEmpty());

        page.FindAll(".ms-page-head").Should().ContainSingle();
        page.Find(".ms-page-head .ms-page-title").TextContent.Should().Be("Server");

        var about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue();
        System.Text.RegularExpressions.Regex.Replace(about.TextContent, @"\s+", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Should()
            .Contain("What this server is configured to do, what the studio can see of it, and how safely the application and the studio connect to it")
            .And.Contain("It changes nothing.");
        page.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:postgres/server");
        page.FindAll(".ms-s2-lead").Should().ContainSingle().Which.Closest(".ms-about").Should().NotBeNull();

        var main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelectorAll("table.ms-s2-settings-table").Should().NotBeEmpty("the settings tables are the main content");
        main.QuerySelector("table.ms-s2-grants").Should().BeNull();
    }

    [Fact]
    public async Task The_server_facts_are_one_fact_line_and_what_the_studio_can_see_is_a_closed_collapsible()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        page.Find(".ms-fact-line").TextContent.Should().Contain("PostgreSQL 17.11").And.Contain("platform self-hosted").And.Contain("data checksums");

        var fold = page.Find("details.ms-collapsible");
        fold.HasAttribute("open").Should().BeFalse("detail on request");
        fold.GetAttribute("data-ms-remember").Should().Be("postgres/server/studio-can-see");
        fold.TextContent.Should().Contain("pg_read_all_stats");
        fold.QuerySelector(".ms-s2-reading")!.TextContent.Should().Contain("probe (PostgresOptions.SqlConsoleRole)");
    }

    [Fact]
    public async Task The_settings_note_is_a_hint_beside_its_heading_not_a_standing_paragraph()
    {
        (PostgresComponentContext context, _) = await ContextAsync(View());
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-settings-table").Should().NotBeEmpty());

        page.Find("#ms-s2-settings-note").TextContent.Should().Contain("Hover a value for where it changes on");
        page.Find("#ms-s2-settings-note").Closest(".ms-hint").Should().NotBeNull();
        page.FindAll("p.ms-s2-note").Select(static x => x.TextContent).Should().NotContain(static x => x.Contains("Hover a value"));
    }

    [Fact]
    public async Task A_setting_list_that_was_not_read_is_a_notice_outside_any_fold_and_is_still_the_main_content()
    {
        ServerPageView view = View() with { Settings = [], SettingsNote = "The settings were not read: pg_settings is not visible to this role." };
        (PostgresComponentContext context, _) = await ContextAsync(view);
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-settings .ms-s2-unavailable").Should().ContainSingle());

        var notice = page.Find(".ms-s2-settings .ms-s2-unavailable");
        notice.TextContent.Should().Contain("pg_settings is not visible to this role");
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.Contains(notice).Should().BeTrue();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // UX3-PG-MONITORS-A fixes
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_facts_are_short_and_what_they_leave_out_is_a_hint_or_a_title()
    {
        ServerPageView view = View() with
        {
            Server = new PostgresServerFacts(Now, 170006, "17.6 (Debian 17.6-1.pgdg13+1)", SelfHosted),
            DataChecksums = "off",
            DataChecksumsNote = "Pages are not checksummed: a page changed behind Postgres' back is read as good.",
        };
        (PostgresComponentContext context, _) = await ContextAsync(view);
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        var facts = page.FindAll(".ms-fact-line .ms-fact");
        var version = facts.Single(static x => x.TextContent.Contains("PostgreSQL", StringComparison.Ordinal));
        version.QuerySelector(".ms-fact-value")!.TextContent.Should().Be("17.6");
        version.GetAttribute("title").Should().Be("17.6 (Debian 17.6-1.pgdg13+1)", "the full string is the fact's title");

        var platform = facts.Single(static x => x.QuerySelector(".ms-fact-label")?.TextContent == "platform");
        platform.QuerySelector(".ms-fact-value")!.TextContent.Should().Be("self-hosted");
        platform.QuerySelector(".ms-hint-popover")!.TextContent.Should().Be("self-hosted (no provider marker found)", "the phrase is a hint's, which a keyboard reaches");

        var checksums = facts.Single(static x => x.QuerySelector(".ms-fact-label")?.TextContent == "data checksums");
        checksums.QuerySelector(".ms-fact-value")!.TextContent.Should().Be("off");
        checksums.QuerySelector(".ms-hint-popover")!.TextContent.Should().Be("Pages are not checksummed: a page changed behind Postgres' back is read as good.", "word for word");
    }

    [Fact]
    public async Task Grants_that_were_not_read_are_notices_on_the_page_and_there_is_no_fold()
    {
        ServerPageView view = View() with { Grants = [], GrantsNote = "The reading role's grants were not read: pg_roles is not visible to it." };
        (PostgresComponentContext context, _) = await ContextAsync(view);
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-s2-server .ms-s2-unavailable").Should().ContainSingle());

        var unavailable = page.Find(".ms-s2-server .ms-s2-unavailable");
        unavailable.TextContent.Should().Contain("pg_roles is not visible to it");
        unavailable.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();

        var reading = page.Find(".ms-s2-server .ms-s2-reading");
        reading.TextContent.Should().Contain("probe (PostgresOptions.SqlConsoleRole)");
        reading.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();

        page.FindAll("details.ms-collapsible").Should().BeEmpty("there are no grants to fold");
        page.FindAll(".ms-s2-grants").Should().BeEmpty();
    }

    public static TheoryData<string> PlatformKinds => new(Enum.GetNames<PostgresPlatformKind>());

    [Theory]
    [MemberData(nameof(PlatformKinds))]
    public async Task Every_platform_is_a_short_fact_that_fits_a_phones_column_with_its_full_name_in_its_hint(string kindName)
    {
        PostgresPlatformKind kind = Enum.Parse<PostgresPlatformKind>(kindName);
        PostgresPlatform platform = Platform(kind);
        ServerPageView view = View() with { Server = new PostgresServerFacts(Now, 170011, "17.11", platform) };
        (PostgresComponentContext context, _) = await ContextAsync(view);
        await using PostgresComponentContext owned = context;

        var page = context.Render<ServerPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        var fact = page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")?.TextContent == "platform");
        string value = fact.QuerySelector(".ms-fact-value")!.TextContent;
        value.Length.Should().BeLessThanOrEqualTo(12, "a fact never wraps, and a 271 px column holds the label, the value and the hint");
        value.Should().NotContain(" for PostgreSQL").And.NotContain("(no provider marker found)");
        fact.QuerySelector(".ms-hint-popover")!.TextContent.Should().StartWith(platform.Name, "the full name is the hint's");
    }
}
