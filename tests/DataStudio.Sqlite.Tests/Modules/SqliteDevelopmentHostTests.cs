using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// Registering the module changes nothing about how a host starts - in Development too, where ASP.NET Core builds the container with every service validated
/// (<c>ValidateOnBuild</c> and <c>ValidateScopes</c>), so a service whose dependency no registration supplies fails at <c>Build()</c>. REVIEW-2A, finding 1: the kit's Find contributor needed
/// a service only the Postgres module registers, and the other tests of this suite built their container with validation off.
/// </summary>
public class SqliteDevelopmentHostTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_Development_host_with_the_module_builds_starts_and_stops_and_touches_no_database()
    {
        using TempFolder folder = new();
        string path = folder.File("never-created.db");
        int factories = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddSqlite(options => options.AddDataSource(
            "db",
            _ =>
            {
                Interlocked.Increment(ref factories);
                return new SqliteTestDataSource(TestDatabase.HostString(path));
            }));

        await using WebApplication app = builder.Build();
        app.Environment.IsDevelopment().Should().BeTrue("the container above was built with every service validated, which is what a Development host does");
        app.MapDataStudio().AllowAnonymous();

        await app.StartAsync(Token);
        await app.StopAsync(Token);

        factories.Should().Be(0, "nothing connects, and no source is built, until somebody opens a page");
        File.Exists(path).Should().BeFalse("the studio never creates a file");
    }
}
