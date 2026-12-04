using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

namespace DataStudio.Marten.Tests.Endpoints;

/// <summary>
/// A Development host with the Marten module builds, starts and stops: ASP.NET Core builds a Development container with every service validated (<c>ValidateOnBuild</c> and
/// <c>ValidateScopes</c>), so a service the kit or the module registers whose dependency nothing registers fails at <c>Build()</c> (REVIEW-2A, finding 1: the kit's Find contributor).
/// </summary>
public class MartenDevelopmentHostTests
{
    [Fact]
    public async Task A_Development_host_with_AddMarten_builds_with_every_service_validated_starts_and_stops()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddMarten();

        await using WebApplication app = builder.Build();
        app.Environment.IsDevelopment().Should().BeTrue();
        app.MapDataStudio().AllowAnonymous();

        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
