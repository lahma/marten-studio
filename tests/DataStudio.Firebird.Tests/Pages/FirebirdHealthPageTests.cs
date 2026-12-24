using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Components.Pages.Health;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Health;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Services.Settings;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>The module's Health page: the kit's report over the module's checks, with its mutes and the rail's badge.</summary>
public sealed class FirebirdHealthPageTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly FirebirdActivitySnapshot SweepOff = ActivitySamples.Empty() with
    {
        State = new FirebirdDatabaseState(0, true, false, 0),

        // Past the server's own interval, so that the finding is a warning and the rail's badge counts it.
        Gap = new FirebirdTransactionGap(100, 30_101, 30_101, 30_102),
        OwnWire = new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", true),
    };

    private static FirebirdComponentContext Context() => new(
        static options => options.AddDataSource("db", static _ => new CountingFirebirdDataSource(HealthBed.ConnectionString)),
        static services => services.AddSingleton<IFirebirdActivitySnapshots>(new HealthBed.Snapshots(SweepOff)));

    [Fact]
    public async Task The_page_lists_what_the_checks_found_with_its_remedy_and_Firebirds_own_page()
    {
        await using FirebirdComponentContext context = await Context().ReadyAsync();

        IRenderedComponent<FirebirdHealthPage> page = context.Render<FirebirdHealthPage>();
        page.WaitForAssertion(() => page.Markup.Should().Contain("The database is never swept by itself"), Wait);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Health");
        page.Markup.Should().Contain("gfix -housekeeping 20000 &lt;database&gt;").And.Contain("A one-off repair, run by hand");
        page.Find(".ms-health-reference a").GetAttribute("href").Should().Contain("firebird-gfix.html#gfix-housekeeping-sweep");
        page.Find(".ms-health-reference a").GetAttribute("rel").Should().Contain("noopener");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("button").Should().NotContain(static x => x.TextContent.Contains("deeper", StringComparison.OrdinalIgnoreCase), "Firebird has no deeper check");
    }

    [Fact]
    public async Task The_pages_sentences_are_apart()
    {
        await using FirebirdComponentContext context = await Context().ReadyAsync();

        IRenderedComponent<FirebirdHealthPage> page = context.Render<FirebirdHealthPage>();
        page.WaitForAssertion(() => page.Markup.Should().Contain("The database is never swept by itself"), Wait);

        PageText.AssertSentencesApart(page.Nodes);
    }

    [Fact]
    public async Task A_finding_muted_on_the_page_leaves_the_rails_badge_and_stays_muted_after_a_reload()
    {
        string? stored = null;

        await using (FirebirdComponentContext context = await Context().ReadyAsync())
        {
            IRenderedComponent<FirebirdHealthPage> page = context.Render<FirebirdHealthPage>();
            page.WaitForAssertion(() => page.FindAll("button.ms-health-mute").Should().NotBeEmpty(), Wait);

            IStudioModuleRail rail = context.Services.GetServices<IStudioModuleRail>().Single();
            (await rail.ReadBadgesAsync(Xunit.TestContext.Current.CancellationToken))!.Should().ContainKey(StudioNavBadgeKeys.Health);

            while (page.FindAll("button.ms-health-mute").FirstOrDefault(static x => x.TextContent.Trim() != "Unmute") is { } mute)
            {
                int muted = page.FindAll("button.ms-health-mute").Count(static x => x.TextContent.Trim() == "Unmute");
                await mute.ClickAsync(new());
                page.WaitForAssertion(() => page.FindAll("button.ms-health-mute").Count(static x => x.TextContent.Trim() == "Unmute").Should().Be(muted + 1), Wait);
            }

            (await rail.ReadBadgesAsync(Xunit.TestContext.Current.CancellationToken))!.Should().BeEmpty();
            stored = (string?) context.JSInterop.Invocations["martenStudio.health.setMuted"][^1].Arguments[0];
        }

        // A new circuit of the same browser reads what the last one stored.
        await using FirebirdComponentContext reloaded = Context();
        reloaded.JSInterop.Setup<string?>("martenStudio.health.getMuted").SetResult(stored);
        await reloaded.ReadyAsync();

        IRenderedComponent<FirebirdHealthPage> after = reloaded.Render<FirebirdHealthPage>();
        after.WaitForAssertion(() => after.Markup.Should().Contain("muted in this browser"), Wait);
        after.FindAll("button.ms-health-mute").Should().OnlyContain(static x => x.TextContent.Trim() == "Unmute");
    }

    [Fact]
    public async Task A_database_the_source_policy_refuses_is_not_swept_and_shows_nothing()
    {
        using ServiceProvider host = HealthBed.Build(
            SweepOff,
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
