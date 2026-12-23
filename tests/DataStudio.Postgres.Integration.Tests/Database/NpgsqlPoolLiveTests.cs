using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Postgres.Integration.Tests.Database;

/// <summary>
/// NPG10, live: Database › Sessions' pool panel and C01 read a real pool of a real data source, through
/// <c>AddPostgres()</c> and the application's own unkeyed <see cref="NpgsqlDataSource" />, at the Npgsql this
/// project restored - the floor (9.0.4) in the whole-solution pass, the latest-tested 10.x in the Npgsql pass over
/// <c>data-studio-postgres.slnf</c>.
/// </summary>
/// <remarks>
/// At Npgsql 10, reading the older instrument names alone, both came back empty and nothing said why: the panel's pool
/// "not matched to this database", and C01 unavailable because the pool "is not among the pools Npgsql reports in this
/// process". Moved here from <c>tests/DataStudio.Postgres.Tests</c> (PS-5), so the fast suite needs no Docker again; the
/// database is this class's own, so no other test's sessions are in it.
/// </remarks>
[Collection(NamedPools.Name)]
public sealed class NpgsqlPoolLiveTests(PostgresFixture postgres)
{
    private static readonly StudioScope Scope = new("default", "default", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task The_Sessions_pool_panel_and_C01_read_a_real_pool()
    {
        string npgsql = typeof(NpgsqlDataSource).Assembly.GetName().Version!.ToString(3);
        TestContext.Current.TestOutputHelper?.WriteLine("Npgsql " + npgsql);

        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, ["ps_npg10_pool"], Token);

        await using NpgsqlDataSource source = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(owned[0])
            {
                MaxPoolSize = 5,
                ApplicationName = "DataStudio.Postgres.Tests.npg10",
            }.ConnectionString);

        TestAuthenticationStateProvider visitor = new();
        visitor.SignIn("operator");

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider>(visitor);
        services.AddSingleton(source);
        services.AddDataStudio().AddPostgres();

        await using ServiceProvider provider = services.BuildServiceProvider();
        SessionPoolObserver observer = provider.GetRequiredService<SessionPoolObserver>();

        // Two of the pool's five lent out to the application, and held while the studio reads.
        await using NpgsqlConnection first = await source.OpenConnectionAsync(Token);
        await using NpgsqlConnection second = await source.OpenConnectionAsync(Token);

        // The panel: "This process's pool" on Database › Sessions, read while the page's lease is held.
        await using (AsyncServiceScope circuit = provider.CreateAsyncScope())
        {
            using SessionPoolLease lease = observer.Lease();

            SessionActivitySummary summary = await circuit.ServiceProvider.GetRequiredService<ISessionActivityService>()
                .GetSummaryAsync(Scope, Token);

            summary.Refusal.Should().Be(DatabaseRefusal.None, summary.Reason);
            summary.SessionCount.Should().BeGreaterThanOrEqualTo(2, "the two held connections are sessions of this database");
            summary.Pool.Should().Be(
                new SessionPoolSummary(true, 2, summary.Pool?.Idle, 5, true),
                "Npgsql " + npgsql + " reported the pool and it was found by its connection string; the summary's own read gave "
                + "its connection back, so the two held are the two in use");
        }

        // C01, as the Health page's report runs it.
        await using (AsyncServiceScope circuit = provider.CreateAsyncScope())
        {
            HealthReport report = await circuit.ServiceProvider.GetRequiredService<IHealthService>()
                .GetReportAsync(Scope, HealthReportRequest.Regular, Token);

            report.Refusal.Should().Be(HealthRefusal.None, report.Reason);

            HealthCheckStatus c01 = report.Checks.Should().ContainSingle(static x => x.Code == "C01").Subject;
            c01.Outcome.Should().Be(HealthCheckOutcome.Checked, c01.Problem);
            c01.Note.Should().MatchRegex(
                "^[23] of 5 connections of this process's pool are in use\\.$",
                "the two held, and the sweep's own connection when one of its checks has opened it");
            report.Findings.Should().NotContain(static x => x.Code == "C01", "two or three of five is room in the pool");
        }

        observer.IsListening.Should().BeFalse("the listener lives only while a sweep or a page holds a lease");
    }

    /// <summary>
    /// Issue #86: a data source the host gave a name (<c>NpgsqlDataSourceBuilder.Name</c>) and registered with <c>AddDataSource</c>
    /// reports its pool to Npgsql's meter under that name, and Sessions, the Connection page and C01 find it there.
    /// </summary>
    [PostgresFact]
    public async Task A_named_data_sources_pool_is_found_by_its_name()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, ["ps_named_pool"], Token);

        NpgsqlDataSourceBuilder builder = new(new NpgsqlConnectionStringBuilder(owned[0])
        {
            MaxPoolSize = 5,
            ApplicationName = "DataStudio.Postgres.Tests.named",
        }.ConnectionString)
        {
            Name = "reports-pool",
        };

        await using NpgsqlDataSource source = builder.Build();

        TestAuthenticationStateProvider visitor = new();
        visitor.SignIn("operator");

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider>(visitor);
        services.AddDataStudio().AddPostgres(options => options.AddDataSource("reports", _ => source));

        await using ServiceProvider provider = services.BuildServiceProvider();
        SessionPoolObserver observer = provider.GetRequiredService<SessionPoolObserver>();
        StudioScope scope = new("reports", "reports", null);

        await using NpgsqlConnection first = await source.OpenConnectionAsync(Token);
        await using NpgsqlConnection second = await source.OpenConnectionAsync(Token);

        // Sessions' panel: "n of max in use", not "not matched to this database".
        await using (AsyncServiceScope circuit = provider.CreateAsyncScope())
        {
            using SessionPoolLease lease = observer.Lease();

            SessionActivitySummary summary = await circuit.ServiceProvider.GetRequiredService<ISessionActivityService>()
                .GetSummaryAsync(scope, Token);

            summary.Refusal.Should().Be(DatabaseRefusal.None, summary.Reason);
            summary.Pool.Should().Be(new SessionPoolSummary(true, 2, summary.Pool?.Idle, 5, true), "the pool is found by the data source's name");

            // The Connection page: the same pool's usage beside its settings.
            ConnectionPageView page = await circuit.ServiceProvider.GetRequiredService<IConnectionInsightService>().GetAsync(scope, Token);

            page.Refusal.Should().Be(ConnectionRefusal.None, page.Reason);
            page.Header.Single(static x => x.Label == "Pool").Value.Should().StartWith("max 5 · 2 in use, ");
        }

        // C01, as the Health page's report runs it: checked, not "not among the pools Npgsql reports".
        await using (AsyncServiceScope circuit = provider.CreateAsyncScope())
        {
            HealthReport report = await circuit.ServiceProvider.GetRequiredService<IHealthService>()
                .GetReportAsync(scope, HealthReportRequest.Regular, Token);

            report.Refusal.Should().Be(HealthRefusal.None, report.Reason);

            HealthCheckStatus c01 = report.Checks.Should().ContainSingle(static x => x.Code == "C01").Subject;
            c01.Outcome.Should().Be(HealthCheckOutcome.Checked, c01.Problem);
        }
    }
}

/// <summary>
/// The classes that open a data source with a <c>Name</c>, in one collection, so that they run one after another. Npgsql's meter is the process's, so C18 counts the named pools of
/// every class that is running, and <c>ConnectionChecksLiveTests</c> pins that count. A class that gives a data source a name belongs here.
/// </summary>
[CollectionDefinition(Name)]
public sealed class NamedPools
{
    /// <summary>The collection's name.</summary>
    public const string Name = "named-pools";
}
