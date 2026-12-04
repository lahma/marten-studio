using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace DataStudio.Postgres.Tests.Endpoints;

/// <summary>
/// The database kit's pages are at the addresses they were at before they moved into <c>DataStudio.Database</c> (3.0): the kit's <c>@page</c> templates are rooted at
/// <c>/database</c>, and the Postgres module serves them at its own segment, so every page of the browser, Relationships and the console's page is below
/// <c>{mount}/postgres</c> - and nothing is served at <c>{mount}/database</c>.
/// </summary>
public class KitPageAddressesTests
{
    private const string ConnectionString = "Host=127.0.0.1;Port=1;Database=app;Username=app;Password=secret;Timeout=1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication CreateApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnectionString));
        builder.Services.AddDataStudio().AddPostgres();
        return builder.Build();
    }

    private static string[] Patterns(WebApplication app) =>
    [
        .. ((IEndpointRouteBuilder) app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(static x => x.RoutePattern.RawText ?? string.Empty),
    ];

    [Fact]
    public void Every_page_of_the_kit_is_served_below_the_modules_segment_and_none_below_database()
    {
        using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();

        string[] patterns = Patterns(app);

        patterns.Should().Contain(
        [
            "/studio/postgres",
            "/studio/postgres/database",
            "/studio/postgres/database/object",
            "/studio/postgres/database/row",
            "/studio/postgres/relationships",
            "/studio/postgres/query",
        ], "the kit's pages keep the addresses they had");

        patterns.Should().NotContain(static x => x == "/studio/database" || x.StartsWith("/studio/database/", StringComparison.Ordinal),
            "the kit's compile-time root is not an address: the module's segment is");
        patterns.Should().NotContain(static x => x == "/database" || x.StartsWith("/database/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_front_page_of_a_Postgres_host_is_the_kit_page_and_draws_the_modules_home()
    {
        await using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();
        await app.StartAsync(Token);

        try
        {
            using HttpClient client = app.GetTestClient();
            client.DefaultRequestHeaders.Add("Accept", "text/html");

            using HttpResponseMessage home = await client.GetAsync(new Uri("/studio/postgres", UriKind.Relative), Token);
            home.StatusCode.Should().Be(HttpStatusCode.OK, "the module's own home is its segment: nothing to send a visitor to");

            using HttpResponseMessage elsewhere = await client.GetAsync(new Uri("/studio/database", UriKind.Relative), Token);
            elsewhere.StatusCode.Should().Be(HttpStatusCode.NotFound, "the kit's root is not served");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }
}
