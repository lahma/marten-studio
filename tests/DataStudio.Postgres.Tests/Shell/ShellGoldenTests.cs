using DataStudio.Marten.Tests.Conventions;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace DataStudio.Postgres.Tests.Shell;

/// <summary>
/// The golden files of the chrome the Postgres module prerenders around a page: the anonymous banner, the rail (every section and entry) and the
/// header (scope selector, capability chip, preferences). They hold the shell's markup still while it is restructured: no rendered word,
/// attribute or class may move, so a later packet never re-accepts these baselines.
/// </summary>
/// <remarks>
/// The data source points at a port nothing listens on: prerendering reads nothing, because a page's body starts only once its circuit is
/// interactive, and a request that did connect would fail rather than pass.
/// </remarks>
public class ShellGoldenTests
{
    private const string ConnectionString = "Host=127.0.0.1;Port=1;Database=app;Username=app;Password=secret;Timeout=1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication CreateApp(Action<PostgresOptions>? configure = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnectionString));
        builder.Services.AddDataStudio().AddPostgres(configure);

        WebApplication app = builder.Build();
        app.MapDataStudio().AllowAnonymous();
        return app;
    }

    [Theory]
    [InlineData("/studio/postgres")]
    [InlineData("/studio/postgres/health")]
    [InlineData("/studio/activity")]
    public async Task The_prerendered_chrome_of_a_page_is_stable(string path)
    {
        await using WebApplication app = CreateApp();

        string golden = await ShellGolden.GoldenAsync(app, path, Token);

        Baseline.Verify("Shell/ShellGoldenTests.The_prerendered_chrome_of_a_page_is_stable_path=" + path.Replace('/', '-') + ".txt", golden);
    }

    [Fact]
    public async Task The_capability_chip_of_the_front_page_lists_every_capability()
    {
        await using WebApplication app = CreateApp(static options => options.Capabilities = PostgresCapabilities.All());

        string golden = await ShellGolden.GoldenAsync(app, "/studio/postgres", Token);

        Baseline.Verify("Shell/ShellGoldenTests.The_capability_chip_of_the_front_page_lists_every_capability.txt", golden);
    }
}
