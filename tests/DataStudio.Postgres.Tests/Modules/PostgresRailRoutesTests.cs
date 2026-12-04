using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Services;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;
using DataStudio.Database.Components.Pages;

namespace DataStudio.Postgres.Tests.Modules;

/// <summary>
/// v2 step 5 in a Postgres host: every rail entry and every route constant of the engine's and the module's link classes is a page below
/// <c>postgres</c>, the module's segment, and a 1.x address is not one.
/// </summary>
public class PostgresRailRoutesTests
{
    private static ServiceProvider Host() => new ServiceCollection().AddLogging().AddDataStudio().AddPostgres().Services.BuildServiceProvider();

    [Fact]
    public void Every_rail_route_of_a_postgres_host_matches_a_page_of_the_composed_route_table()
    {
        using ServiceProvider host = Host();

        StudioShellDescriptor shell = ComposedRailAssertions.EveryRailRouteMatchesAPage(host);

        shell.Navigation.SelectMany(static x => x.Items).Select(static x => x.Route).Should().OnlyContain(static x => x == "activity" || x!.StartsWith("postgres", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_route_constant_of_the_engine_and_the_postgres_module_is_a_page()
    {
        using ServiceProvider host = Host();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        ComposedRailAssertions.EveryRouteConstantIsAPage(shell, typeof(PostgresRoutes).Assembly, typeof(DataStudio.Postgres.Services.Postgres.PostgresDescriptor).Assembly, typeof(StudioHome).Assembly);
    }

    [Fact]
    public void Every_page_the_database_kit_serves_is_a_page_of_the_composed_route_table()
    {
        using ServiceProvider host = Host();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        DataStudio.Database.Services.Settings.StudioDescriptor descriptor = DataStudio.Postgres.Services.Postgres.PostgresDescriptor.Instance;
        (string Name, string Route)[] routes =
        [
            (nameof(DataStudio.Database.Services.Database.DatabaseLinks.BrowserRoute), DataStudio.Database.Services.Database.DatabaseLinks.BrowserRoute(descriptor)),
            (nameof(DataStudio.Database.Services.Database.DatabaseLinks.ObjectRoute), DataStudio.Database.Services.Database.DatabaseLinks.ObjectRoute(descriptor)),
            (nameof(DataStudio.Database.Services.Database.DatabaseLinks.RowRoute), DataStudio.Database.Services.Database.DatabaseLinks.RowRoute(descriptor)),
            (nameof(DataStudio.Database.Services.Database.DatabaseLinks.RelationshipsRoute), DataStudio.Database.Services.Database.DatabaseLinks.RelationshipsRoute(descriptor)),
            (nameof(DataStudio.Database.Services.Database.DatabaseLinks.QueryRoute), DataStudio.Database.Services.Database.DatabaseLinks.QueryRoute(descriptor)),
        ];

        foreach ((string name, string route) in routes)
        {
            shell.Routes.Match(route).Should().NotBeNull("{0} = '{1}' opens a page of the composed route table", name, route);
        }
    }

    [Fact]
    public void A_1x_address_is_not_a_page()
    {
        using ServiceProvider host = Host();

        ComposedRailAssertions.NoOneDotXAddressIsAPage(host.GetRequiredService<StudioShellDescriptor>());
    }
}
