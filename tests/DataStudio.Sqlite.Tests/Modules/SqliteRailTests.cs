using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The SQLite module's rail is the kit's plain one (D34): its links carry the scope, its entries follow the scope's state, and it badges nothing.
/// </summary>
public class SqliteRailTests
{
    private static (IServiceScope Scope, IStudioModuleRail Rail, StudioState State) Create(ServiceProvider host)
    {
        IServiceScope scope = host.CreateScope();
        return (scope, scope.ServiceProvider.GetServices<IStudioModuleRail>().Single(), scope.ServiceProvider.GetRequiredService<StudioState>());
    }

    [Fact]
    public async Task It_is_the_plain_rail_of_the_sqlite_module_and_badges_nothing()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, _) = Create(host);
        using IServiceScope owner = scope;

        rail.Should().BeOfType<PlainDatabaseModuleRail>();
        rail.ModuleKey.Should().Be("sqlite");
        (await rail.ReadBadgesAsync(TestContext.Current.CancellationToken))!.Should().BeEmpty();
        await rail.StartAsync(null!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_link_is_left_as_it_is_while_no_scope_is_active()
    {
        using ServiceProvider host = SqliteHost.Build();
        (IServiceScope scope, IStudioModuleRail rail, _) = Create(host);
        using IServiceScope owner = scope;

        rail.Decorate("sqlite/database/storage").Should().Be("sqlite/database/storage");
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
