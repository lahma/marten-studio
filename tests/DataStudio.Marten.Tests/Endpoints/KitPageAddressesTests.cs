using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;

namespace DataStudio.Marten.Tests.Endpoints;

/// <summary>
/// The database kit's pages are at the addresses they were at before they moved into <c>DataStudio.Database</c> (3.0): in a Marten host they are served at <c>postgres</c>, as
/// they always were, and the kit's front page sends a visitor to the Marten module's own home (<c>HomeRedirectOf</c> for an assembly served at another segment than its root).
/// </summary>
public class KitPageAddressesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication CreateApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddMarten();
        return builder.Build();
    }

    [Fact]
    public void Every_page_of_the_kit_is_served_below_postgres_and_none_below_database()
    {
        using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();

        string[] patterns =
        [
            .. ((IEndpointRouteBuilder) app).DataSources
                .SelectMany(static source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(static x => x.RoutePattern.RawText ?? string.Empty),
        ];

        patterns.Should().Contain(
        [
            "/studio/postgres",
            "/studio/postgres/database",
            "/studio/postgres/database/object",
            "/studio/postgres/database/row",
            "/studio/postgres/relationships",
            "/studio/postgres/query",
            "/studio/marten",
        ], "the kit's pages keep the addresses they had in a Marten host");

        patterns.Should().NotContain(static x => x == "/studio/database" || x.StartsWith("/studio/database/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_kits_front_page_sends_a_Marten_host_to_the_Marten_home_with_the_query_string()
    {
        await using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();
        await app.StartAsync(Token);

        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = new(HttpMethod.Get, new Uri("/studio/postgres?store=main", UriKind.Relative));
            using HttpResponseMessage redirect = await client.SendAsync(request, Token);

            // The test server's client does not follow a redirect: it answers it itself.
            ((int) redirect.StatusCode).Should().BeInRange(300, 399);
            redirect.Headers.Location!.ToString().Should().Be("/studio/marten?store=main", "a path and the visitor's own query string, never an absolute URL");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }
}
