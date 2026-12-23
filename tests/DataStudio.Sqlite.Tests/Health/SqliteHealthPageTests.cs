using Bunit;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Services.Health;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Health;

/// <summary>The SQLite module's Health page: the kit's report over the module's checks, with its mutes.</summary>
public sealed class SqliteHealthPageTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_page_lists_what_the_checks_found_with_its_remedy_and_a_way_to_mute_it()
    {
        using TempFolder folder = new();
        string path = folder.File("host.db");

        using (Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE p (id INTEGER PRIMARY KEY)");
            TestDatabase.Execute(connection, "CREATE TABLE c (p INTEGER REFERENCES p)");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)))).ReadyAsync();

        IRenderedComponent<SqliteHealthPage> page = context.Render<SqliteHealthPage>();
        page.WaitForAssertion(() => page.Markup.Should().Contain("A foreign key has no index that serves it"), Wait);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Health");
        string text = string.Concat(page.Nodes.Select(static x => x.TextContent));
        text.Should().Contain("CREATE INDEX \"idx_c_p\" ON \"c\" (\"p\");").And.Contain("For your own migrations");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("button").Should().Contain(static x => x.TextContent.Contains("Mute", StringComparison.Ordinal));
        page.FindAll("button").Should().NotContain(static x => x.TextContent.Contains("deeper", StringComparison.OrdinalIgnoreCase), "SQLite has no deeper check");
    }

    [Fact]
    public async Task A_finding_muted_on_the_page_leaves_the_rails_badge()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        await using SqliteComponentContext context = new(options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path))));

        // One finding, whatever the bundle: a library said to be old.
        context.Services.AddSingleton<IHealthEngine>(provider => new SqliteHealthEngine(
            provider.GetRequiredService<SqliteHealthRegistry>(), provider.GetRequiredService<IHealthSettings>(), null, _ => "3.45.0"));
        await context.ReadyAsync();

        IRenderedComponent<SqliteHealthPage> page = context.Render<SqliteHealthPage>();
        page.WaitForAssertion(() => page.FindAll("button.ms-health-mute").Should().NotBeEmpty(), Wait);

        IStudioModuleRail rail = context.Services.GetServices<IStudioModuleRail>().Single();
        (await rail.ReadBadgesAsync(Xunit.TestContext.Current.CancellationToken))!.Should().ContainKey(StudioNavBadgeKeys.Health);

        while (page.FindAll("button.ms-health-mute").FirstOrDefault(static x => x.TextContent.Trim() != "Unmute") is { } mute)
        {
            int muted = page.FindAll("button.ms-health-mute").Count(static x => x.TextContent.Trim() == "Unmute");
            await mute.ClickAsync(new());
            page.WaitForAssertion(() => page.FindAll("button.ms-health-mute").Count(static x => x.TextContent.Trim() == "Unmute").Should().Be(muted + 1), Wait);
        }

        page.Find(".ms-health-muted summary").TextContent.Should().Contain("muted in this browser");
        (await rail.ReadBadgesAsync(Xunit.TestContext.Current.CancellationToken))!.Should().BeEmpty();
    }

    [Fact]
    public async Task A_database_the_source_policy_refuses_is_not_swept_and_shows_nothing()
    {
        using HealthBed bed = new() { Version = "3.45.0" };
        bed.Sql("CREATE TABLE a (id INTEGER PRIMARY KEY)");

        using ServiceProvider host = bed.Build(
            static options => options.SourceAuthorizationPolicy = "no",
            static services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = host.CreateScope();

        HealthReport report = await scope.ServiceProvider.GetRequiredService<IHealthService>()
            .GetReportAsync(new StudioScope("db", string.Empty, null), HealthReportRequest.Regular, Xunit.TestContext.Current.CancellationToken);

        report.Refusal.Should().Be(HealthRefusal.StorePolicy);
        report.Findings.Should().BeEmpty();
        report.Checks.Should().BeEmpty();
    }
}
