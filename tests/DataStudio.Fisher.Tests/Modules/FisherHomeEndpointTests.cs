using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Every way into a Fisher host lands on a page that answers: the module's key is its home route, so the mount's root and the SQLite overview's address are sent to <c>{mount}/fisher</c>, where a
/// placeholder draws the SQLite overview until the store kit's home replaces it.
/// </summary>
public class FisherHomeEndpointTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication CreateApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddFisher();
        WebApplication app = builder.Build();
        app.MapDataStudio("/studio").AllowAnonymous();
        return app;
    }

    [Fact]
    public async Task The_mount_root_the_module_home_and_the_sqlite_overview_all_end_on_a_page_that_answers_200()
    {
        await using WebApplication app = CreateApp();
        await app.StartAsync(Token);

        try
        {
            using HttpClient client = app.GetTestClient();

            foreach (string start in new[] { "/studio/", "/studio/fisher", "/studio/sqlite" })
            {
                string path = start;
                HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);

                // The test server's client does not follow a redirect: the studio's own are paths, followed here by hand.
                for (int hops = 0; (int) response.StatusCode is >= 300 and < 400 && hops < 4; hops++)
                {
                    path = response.Headers.Location!.ToString();
                    response.Dispose();
                    response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);
                }

                using (response)
                {
                    response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, start + " ended on " + path);
                    path.Should().Be("/studio/fisher", "the module's home is where every way in ends");
                }
            }
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    [Fact]
    public async Task The_module_home_is_served_where_it_is_asked_for_and_is_not_a_redirect()
    {
        await using WebApplication app = CreateApp();
        await app.StartAsync(Token);

        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpResponseMessage response = await client.GetAsync(new Uri("/studio/fisher", UriKind.Relative), Token);

            response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }
}
