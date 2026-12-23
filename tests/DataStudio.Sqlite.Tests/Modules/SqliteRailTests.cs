using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Live;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Tests.Health;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The SQLite module's rail is the kit's one with health (D34): its links carry the scope, its entries follow the scope's state, and it badges the health findings.
/// </summary>
public class SqliteRailTests
{
    private static (IServiceScope Scope, IStudioModuleRail Rail, StudioState State) Create(ServiceProvider host)
    {
        IServiceScope scope = host.CreateScope();
        return (scope, scope.ServiceProvider.GetServices<IStudioModuleRail>().Single(), scope.ServiceProvider.GetRequiredService<StudioState>());
    }

    [Fact]
    public async Task It_is_the_kits_health_rail_of_the_sqlite_module_and_badges_nothing_with_no_scope()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, _) = Create(host);
        using IServiceScope owner = scope;

        rail.Should().BeOfType<DatabaseModuleRail>();
        rail.ModuleKey.Should().Be("sqlite");
        (await rail.ReadBadgesAsync(TestContext.Current.CancellationToken))!.Should().BeEmpty();
    }

    [Fact]
    public async Task It_badges_what_the_health_sweep_found()
    {
        using HealthBed bed = new() { Version = "3.45.0" };
        bed.Sql("CREATE TABLE a (id INTEGER PRIMARY KEY)");
        using ServiceProvider host = bed.Build();
        (IServiceScope scope, IStudioModuleRail rail, StudioState state) = Create(host);
        using IServiceScope owner = scope;
        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        // The badge starts no sweep: it is what the last look at Health found.
        (await rail.ReadBadgesAsync(TestContext.Current.CancellationToken))!.Should().BeEmpty();
        await scope.ServiceProvider.GetRequiredService<IHealthService>()
            .GetReportAsync(state.ActiveScope!, HealthReportRequest.Regular, TestContext.Current.CancellationToken);

        IReadOnlyDictionary<string, StudioNavBadge> badges = (await rail.ReadBadgesAsync(TestContext.Current.CancellationToken))!;

        badges[StudioNavBadgeKeys.Health].Should().Match<StudioNavBadge>(x => x.Text == "1" && x.Tone == StudioNavBadgeTone.Warning);
    }

    [Fact]
    public void A_link_is_left_as_it_is_while_no_scope_is_active()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, _) = Create(host);
        using IServiceScope owner = scope;

        rail.Decorate("sqlite/storage").Should().Be("sqlite/storage");
    }

    [Fact]
    public async Task A_host_is_told_when_the_scope_moves_and_stops_being_told_when_it_leaves()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, StudioState state) = Create(host);
        using IServiceScope owner = scope;
        int told = 0;
        Func<Task> handler = () =>
        {
            told++;
            return Task.CompletedTask;
        };

        rail.Changed += handler;
        await state.NotifyAsync();
        told.Should().Be(1, "the rail relays the scope's own event, subscribed at the moment the host subscribes");

        rail.Changed -= handler;
        await state.NotifyAsync();
        told.Should().Be(1);
    }

    [Fact]
    public void An_entry_with_no_condition_is_always_shown_and_one_with_an_unknown_key_never_is()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, _) = Create(host);
        using IServiceScope owner = scope;

        rail.IsShown(new StudioNavItem("Overview", "sqlite", "grid")).Should().BeTrue();
        rail.IsShown(new StudioNavItem("Elsewhere", "sqlite/x", "grid") { ShownWhen = "no-such-condition" }).Should().BeFalse("an unknown key fails closed");
    }
}
