using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

namespace DataStudio.Postgres.Tests.Endpoints;

/// <summary>
/// A Development host with the Postgres module builds, starts and stops: ASP.NET Core builds a Development container with every service validated (<c>ValidateOnBuild</c> and
/// <c>ValidateScopes</c>), so a service the kit or the module registers whose dependency nothing registers fails at <c>Build()</c> (REVIEW-2A, finding 1: the kit's Find contributor).
/// </summary>
public class PostgresDevelopmentHostTests
{
    private const string ConnectionString = "Host=127.0.0.1;Port=1;Database=app;Username=app;Password=secret;Timeout=1";

    [Fact]
    public async Task A_Development_host_with_AddPostgres_builds_with_every_service_validated_starts_and_stops()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnectionString));
        builder.Services.AddDataStudio().AddPostgres();

        await using WebApplication app = builder.Build();
        app.Environment.IsDevelopment().Should().BeTrue();
        app.MapDataStudio().AllowAnonymous();

        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
