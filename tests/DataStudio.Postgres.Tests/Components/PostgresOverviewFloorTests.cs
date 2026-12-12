using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Database.Components.Pages;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>The Overview's server line says when the server is below the supported floor (15), and only then.</summary>
public class PostgresOverviewFloorTests
{
    [Theory]
    [InlineData(130023, "13.23", "PostgreSQL 13.23, below the supported floor (15)")]
    [InlineData(140024, "14.24", "PostgreSQL 14.24, below the supported floor (15)")]
    [InlineData(150019, "15.19", "PostgreSQL 15.19")]
    [InlineData(180006, "18.6", "PostgreSQL 18.6")]
    public async Task The_version_line_names_the_floor_below_it(int versionNumber, string version, string line)
    {
        FakeServerReader reader = new() { Facts = new PostgresServerFacts(DateTimeOffset.UnixEpoch, versionNumber, version, PostgresPlatform.SelfHosted) };

        await using PostgresComponentContext context = await new PostgresComponentContext(
            services => services.AddSingleton<IPostgresServerReader>(reader)).ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-facts").Should().ContainSingle());

        // The version stands in the line of facts at the top; a server below the floor says so as well, in the Server section, because that changes how to read it.
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "PostgreSQL")
            .QuerySelector(".ms-fact-value")!.TextContent.Should().Be(version);

        var versionRows = page.FindAll(".ms-pg-overview-facts .ms-kv-row")
            .Where(static x => x.QuerySelector(".ms-kv-key")!.TextContent == "Version").ToList();

        if (line.Contains("below", StringComparison.Ordinal))
        {
            versionRows.Should().ContainSingle().Which.QuerySelector(".ms-kv-value")!.TextContent.Should().Be(line);
        }
        else
        {
            versionRows.Should().BeEmpty("the version is said once, in the line of facts");
        }
    }
}
