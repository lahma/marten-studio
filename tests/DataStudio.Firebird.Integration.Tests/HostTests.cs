using System.Data.Common;
using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>A host with the module, against the server: what opens a connection and what does not, and the module's first reads.</summary>
public abstract class HostTests(FirebirdServer server)
{
    [FirebirdFact]
    public async Task A_host_that_adds_the_module_opens_no_connection_until_something_reads()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "host");
        DbDataSource dataSource = FirebirdClientFactory.Instance.CreateDataSource(probe.Database.Owner);

        foreach (bool mapped in new[] { false, true })
        {
            WebApplicationBuilder web = WebApplication.CreateBuilder();
            web.WebHost.UseUrls("http://127.0.0.1:0");
            web.Logging.ClearProviders();
            web.Services.AddSingleton(dataSource);
            web.Services.AddDataStudio().AddFirebird();

            await using WebApplication app = web.Build();

            if (mapped)
            {
                // No request is made: who may see it is not what this asks.
                app.MapDataStudio().AllowAnonymous();
            }

            await app.StartAsync();
            (await OtherAttachmentsAsync(probe)).Should().Be(0, mapped ? "mapping opens nothing" : "registering opens nothing");

            // Listing the sources recognises the data source and names its database, and still opens nothing.
            using (IServiceScope scope = app.Services.CreateScope())
            {
                IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
                StudioSourceRegistration registration = sources.Registrations().Should().ContainSingle().Subject;
                sources.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
                (await source!.DatabasesAsync(CancellationToken.None)).Should().ContainSingle();
            }

            (await OtherAttachmentsAsync(probe)).Should().Be(0);
            await app.StopAsync();
        }

        // Anti-vacuity: the query does see a connection of the host's own.
        await using DbConnection own = await dataSource.OpenConnectionAsync();
        (await OtherAttachmentsAsync(probe)).Should().Be(1);
    }

    [FirebirdFact]
    public async Task The_overview_and_the_reach_map_are_read_from_the_server()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "overview");
        FirebirdReader reader = ProbeDatabase.Reader();

        FirebirdOverviewFacts facts = await reader.ReadAsync(probe.Source, FirebirdPageQueries.ReadOverviewAsync, CancellationToken.None);

        facts.ServerVersion.Major.Should().Be(probe.Major);
        facts.OdsVersion.Major.Should().BeGreaterThanOrEqualTo(12);
        facts.Database.Should().Be(probe.Database.Path);
        facts.PageSize.Should().Be(8192);
        facts.Bytes.Should().BeGreaterThan(0);

        FirebirdReachSource reach = new(reader);
        FirebirdReachMap map = await reach.GetAsync(probe.Source, CancellationToken.None);

        map.OfRelation("V_NESTED").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfColumn("C1", "N").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfColumn("C1", "ID").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfRoutine("F_SUB").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("F_DYN").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("T").Kind.Should().Be(FirebirdReachKind.Safe);
        (await reach.GetAsync(probe.Source, CancellationToken.None)).Should().BeSameAs(map);
    }

    /// <summary>The server's attachments of users, the observer's own aside.</summary>
    private static async Task<long> OtherAttachmentsAsync(ProbeDatabase probe) =>
        Convert.ToInt64(
            await FirebirdServer.ScalarAsync(
                probe.Database.Observer,
                "select count(*) from mon$attachments where coalesce(mon$system_flag, 0) = 0 and mon$attachment_id <> current_connection"),
            CultureInfo.InvariantCulture);
}

/// <summary>The host on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultHostTests(DefaultFirebird server) : HostTests(server);

/// <summary>The host on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4HostTests(Firebird4 server) : HostTests(server);

/// <summary>The host on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3HostTests(Firebird3 server) : HostTests(server);
