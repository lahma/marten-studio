using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Health;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The kit holds the health report's view, which has no route: a module with no health has none of its services and no address for it.
/// </summary>
public class FisherNoHealthTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_Fisher_module_has_no_health_service_and_no_health_address()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddFisher();

        await using WebApplication app = builder.Build();
        app.MapDataStudio("/studio").AllowAnonymous();

        app.Services.GetService<IHealthEngine>().Should().BeNull();
        app.Services.GetService<HealthSweeper>().Should().BeNull();

        await app.StartAsync(Token);
        using HttpClient client = app.GetTestClient();

        foreach (string address in new[] { "/studio/fisher/health", "/studio/sqlite/health", "/studio/health" })
        {
            using HttpResponseMessage response = await client.GetAsync(address, Token);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, address + " is no page of a Fisher host");
        }

        await app.StopAsync(Token);
    }
}
