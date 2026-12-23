using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres.Integration.Tests.Database;
using DataStudio.Postgres.Integration.Tests.Health;
using DataStudio.Postgres.Integration.Tests.Storage;
using DataStudio.Postgres.Integration.Tests.Versions;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Postgres.Integration.Tests.Server;

/// <summary>
/// 1.1-NP2 on real servers: C16 (a role's <c>idle_session_timeout</c> under a default pool), C17 (a data source with pooling off,
/// and session churn) and C18 (two data sources to one database) through the studio's own sweep. Each class of server is its
/// own container, since <c>ALTER ROLE</c> is the cluster's and a pool's identity is its host, port, database and login: a shared
/// matrix server would count the pools of other classes' hosts.
/// </summary>
[Collection(NamedPools.Name)]
public class ConnectionChecksLiveTests(PostgresVersionMatrix matrix)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// <c>ALTER ROLE app SET idle_session_timeout = '60s'</c>: the studio's own connection starts with it, so the check reads it as
    /// the application's pool would meet it - and a default pool (300 s idle lifetime) outlasts it. The same role with
    /// <c>Keepalive=30</c>, which keeps an idle connection alive, is quiet.
    /// </summary>
    [PostgresFact]
    [HealthFires("C16")]
    [HealthQuiet("C16")]
    public async Task C16_fires_for_a_roles_idle_session_timeout_a_default_pool_outlasts_and_is_quiet_with_a_Keepalive()
    {
        MatrixServer server = await matrix.IsolatedServerAsync(17, "np2-c16");
        server.SkipIfUnavailable();

        await server.ExecuteAsync("alter role app set idle_session_timeout = '60s'", cancellationToken: Token);

        await using (MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App))
        {
            HealthCheckResult result = PostureHost.Result(await host.SweepAsync(HealthSweepKind.Regular), "C16");

            result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
            HealthFinding finding = result.Findings.Should().ContainSingle().Subject;
            finding.Variant.Should().Be("idle-session-timeout");
            finding.Severity.Should().Be(HealthSeverity.Warning);
            finding.Evidence.Should().Contain(x => x.Label == "idle_session_timeout" && x.Value.StartsWith("60 s", StringComparison.Ordinal));
            finding.Remedy!.Code.Should().Contain("Keepalive=30").And.Contain("b.ConnectionStringBuilder.KeepAlive = 30;");
        }

        await using (MatrixHost kept = await MatrixHost.CreateAsync(server, MatrixRole.App, connection: static b => b.KeepAlive = 30))
        {
            HealthCheckResult result = PostureHost.Result(await kept.SweepAsync(HealthSweepKind.Regular), "C16");

            result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
            result.Findings.Should().BeEmpty();
            result.Note.Should().Contain("before idle_session_timeout");
        }
    }

    /// <summary>
    /// A data source with <c>Pooling=false</c> and thirty sessions that come and go: C17 fires as a Warning because the database's
    /// sessions last milliseconds, and C16 is not applicable to a data source with no pool. The same host accepted with
    /// <c>AcceptedChecks</c> still runs C17 and marks its finding. With pooling on (the default) C17 is quiet.
    /// </summary>
    [PostgresFact]
    [HealthFires("C17")]
    [HealthQuiet("C17")]
    public async Task C17_fires_for_a_data_source_with_pooling_off_and_session_churn_and_is_quiet_with_a_pool()
    {
        MatrixServer server = await matrix.IsolatedServerAsync(17, "np2-pools");
        server.SkipIfUnavailable();

        await using (MatrixHost host = await MatrixHost.CreateAsync(
            server,
            MatrixRole.App,
            options: static o => o.AcceptedChecks["C17"] = "pooling is the sidecar's job here",
            connection: static b => b.Pooling = false))
        {
            NpgsqlDataSource source = host.Services.GetRequiredService<NpgsqlDataSource>();

            for (int i = 0; i < 30; i++)
            {
                await using NpgsqlConnection connection = await source.OpenConnectionAsync(Token);
                await using NpgsqlCommand command = new("select 1", connection);
                await command.ExecuteScalarAsync(Token);
            }

            await StorageLive.UntilAsync(
                async () => await StorageLive.ScalarAsync<long>(server.ConnectionString(MatrixRole.Superuser), "select sessions from pg_catalog.pg_stat_database where datname = current_database()") >= 30,
                TimeSpan.FromSeconds(30),
                "pg_stat_database to count the thirty sessions");

            HealthSweep sweep = await host.SweepAsync(HealthSweepKind.Regular);
            HealthCheckResult result = PostureHost.Result(sweep, "C17");

            result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
            HealthFinding finding = result.Findings.Should().ContainSingle().Subject;
            finding.Severity.Should().Be(HealthSeverity.Warning, "the database's sessions last milliseconds");
            finding.Evidence.Should().Contain(x => x.Label == "Average session");
            finding.Remedy!.Code.Should().Contain("Pooling=true");
            finding.Accepted.Should().BeTrue("AcceptedChecks still runs the check and marks its findings");
            finding.AcceptedReason.Should().Be("pooling is the sidecar's job here");

            HealthCheckResult c16 = PostureHost.Result(sweep, "C16");
            c16.Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
            c16.Note.Should().Contain("Pooling is off");
        }

        await using MatrixHost pooled = await MatrixHost.CreateAsync(server, MatrixRole.App);
        HealthCheckResult quiet = PostureHost.Result(await pooled.SweepAsync(HealthSweepKind.Regular), "C17");

        quiet.Outcome.Should().Be(HealthCheckOutcome.Checked, quiet.Problem?.Reason);
        quiet.Findings.Should().BeEmpty();
        quiet.Note.Should().Contain("Pooling is on");
    }

    /// <summary>
    /// One pool of the process to the database is quiet; a second <c>NpgsqlDataSource</c> to the same host, port, database and login
    /// (its own <c>Application Name</c> makes it a pool of its own) makes two, and C18 says how many and what their ceilings add
    /// up to - without a name, a host or a connection string.
    /// </summary>
    [PostgresFact]
    [HealthFires("C18")]
    [HealthQuiet("C18")]
    public async Task C18_fires_for_two_data_sources_to_one_database_and_is_quiet_with_one()
    {
        MatrixServer server = await matrix.IsolatedServerAsync(17, "np2-pools");
        server.SkipIfUnavailable();

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App);

        HealthCheckResult alone = PostureHost.Result(await host.SweepAsync(HealthSweepKind.Regular), "C18");

        alone.Outcome.Should().Be(HealthCheckOutcome.Checked, alone.Problem?.Reason);
        alone.Findings.Should().BeEmpty();

        // Npgsql 11 reports a pool under its Application Name when it has one (NpgsqlDataSource.Name), which is no connection string, and
        // every host of this suite has one: the other hosts' pools of this process are then "named" pools the studio does not hold, and the
        // note says it did not judge them (2026-11-28 entry of the package budget changes) instead of "Only one". No finding either way.
        if (NpgsqlSettingsReader.LoadedMajor >= 11)
        {
            alone.Note.Should().Contain("one pool of this process connects to this database as this login", "the sweep's own pool, identified through its data source");
        }
        else
        {
            alone.Note.Should().Contain("Only one Npgsql pool");
        }

        // A second data source of the same connection string: on Npgsql 11 it has no Application Name, so its pool is named by the
        // connection string and counted; on 9 and 10 the keyword only tells it from the host's own and names nothing.
        NpgsqlConnectionStringBuilder second = new(server.ConnectionString(MatrixRole.App));

        if (NpgsqlSettingsReader.LoadedMajor >= 11)
        {
            second.Remove("Application Name");
        }
        else
        {
            second.ApplicationName = "np2-second-pool";
        }

        await using NpgsqlDataSource other = NpgsqlDataSource.Create(second.ConnectionString);
        await using (NpgsqlConnection warm = await other.OpenConnectionAsync(Token))
        {
            await using NpgsqlCommand command = new("select 1", warm);
            await command.ExecuteScalarAsync(Token);
        }

        HealthCheckResult result = PostureHost.Result(await host.SweepAsync(HealthSweepKind.Regular), "C18");

        result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
        HealthFinding finding = result.Findings.Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Evidence.Should().Contain(x => x.Label == "Pools to this database as this login" && x.Value == "2");
        finding.Evidence.Should().Contain(x => x.Label == "Maximum Pool Size, added up" && x.Value == "200 connections at most from 2 pools");

        string everything = string.Join('\n', finding.Title, finding.WhyItMatters, finding.Caveat, finding.Remedy!.Code, string.Join('\n', finding.Evidence.Select(static x => x.Value)));
        everything.Should().NotContain("np2-second-pool").And.NotContain("ms-matrix-host-").And.NotContain("Host=").And.NotContain("Password");
    }

    /// <summary>
    /// Issue #56: a second pool built with <c>NpgsqlDataSourceBuilder.Name</c> reports to Npgsql's meter under that name, which is
    /// no connection string. With the data source registered in the container (a keyed registration, listed under a name of the
    /// studio's own) the studio identifies the pool by its connection string and C18 fires with two pools; with the data source
    /// the studio does not resolve the check stays quiet and says it did not judge the pool - not "nothing found".
    /// </summary>
    [PostgresFact]
    [HealthFires("C18")]
    [HealthQuiet("C18")]
    public async Task C18_counts_a_named_data_source_the_studio_resolves_and_says_it_did_not_judge_one_it_does_not()
    {
        // On Npgsql 11 every host of this suite has an Application Name, which names its pool: the process holds more "named" pools than
        // the one this test builds, so the count of what was not judged is not this test's to pin, and no other test's.
        bool at11 = NpgsqlSettingsReader.LoadedMajor >= 11;

        MatrixServer server = await matrix.IsolatedServerAsync(17, "i56-named");
        server.SkipIfUnavailable();

        NpgsqlConnectionStringBuilder scheduler = new(server.ConnectionString(MatrixRole.App)) { ApplicationName = "i56-scheduler" };
        await using NpgsqlDataSource named = new NpgsqlDataSourceBuilder(scheduler.ConnectionString) { Name = "i56-scheduler-pool" }.Build();
        await using (NpgsqlConnection warm = await named.OpenConnectionAsync(Token))
        {
            await using NpgsqlCommand command = new("select 1", warm);
            await command.ExecuteScalarAsync(Token);
        }

        await using (MatrixHost unresolved = await MatrixHost.CreateAsync(server, MatrixRole.App))
        {
            HealthCheckResult result = PostureHost.Result(await unresolved.SweepAsync(HealthSweepKind.Regular), "C18");

            result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
            result.Findings.Should().BeEmpty("the pool is the studio's to identify, and it cannot");
            result.Note.Should().Contain(at11 ? "Not judged for " : "Not judged for 1 named pool(s)").And.Contain("one pool of this process connects to this database as this login");
        }

        await using MatrixHost resolved = await MatrixHost.CreateAsync(
            server,
            MatrixRole.App,
            services: s => s.AddKeyedSingleton("scheduler", named),
            options: static o => o.AddDataSource("scheduler", static sp => sp.GetRequiredKeyedService<NpgsqlDataSource>("scheduler")));

        HealthCheckResult counted = PostureHost.Result(await resolved.SweepAsync(HealthSweepKind.Regular), "C18");

        counted.Outcome.Should().Be(HealthCheckOutcome.Checked, counted.Problem?.Reason);
        HealthFinding finding = counted.Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().Contain(x => x.Label == "Pools to this database as this login" && x.Value == "2");
        finding.Evidence.Should().Contain(x => x.Label == "Maximum Pool Size, added up" && x.Value == "200 connections at most from 2 pools");

        if (!at11)
        {
            finding.Evidence.Should().NotContain(static x => x.Label.StartsWith("Named pools", StringComparison.Ordinal));
        }

        string everything = string.Join('\n', finding.Title, finding.WhyItMatters, finding.Caveat, finding.Remedy!.Code, string.Join('\n', finding.Evidence.Select(static x => x.Label + x.Value)));
        everything.Should().NotContain("i56-scheduler").And.NotContain("Host=").And.NotContain("Password");
    }

    /// <summary>
    /// Issue #209: a host keeps four pools to one database as one login, one <c>Application Name</c> each, and gives the studio a pool
    /// of its own that the studio lists. On Npgsql 11 each pool is named after its Application Name, which says nothing of where it
    /// connects, so C18 says "not judged" for them; the host's <see cref="IPostgresPoolIdentitySource" /> hands the studio those
    /// data sources - they are never listed - and C18 adds the five ceilings. Below Npgsql 11 a pool without a <c>Name</c> is named by
    /// its connection string, which names the Application Name too and parses: C18 judges the five either way, and the identity source
    /// is never asked.
    /// </summary>
    [PostgresFact]
    public async Task C18_judges_four_application_named_pools_of_the_host_once_it_registers_an_identity_source_and_never_lists_them()
    {
        bool at11 = NpgsqlSettingsReader.LoadedMajor >= 11;

        MatrixServer server = await matrix.IsolatedServerAsync(17, "i209-pools");
        server.SkipIfUnavailable();

        List<NpgsqlDataSource> pools = [];

        try
        {
            foreach (string purpose in (string[]) ["web/sql", "web/orm", "web/scheduler", "web/monitor"])
            {
                NpgsqlConnectionStringBuilder builder = new(server.ConnectionString(MatrixRole.App)) { ApplicationName = purpose };
                NpgsqlDataSource pool = NpgsqlDataSource.Create(builder.ConnectionString);
                pools.Add(pool);

                await using NpgsqlConnection warm = await pool.OpenConnectionAsync(Token);
                await using NpgsqlCommand command = new("select 1", warm);
                await command.ExecuteScalarAsync(Token);
            }

            HeldPools identity = new(pools);

            await using (MatrixHost without = await MatrixHost.CreateAsync(server, MatrixRole.App))
            {
                HealthCheckResult result = PostureHost.Result(await without.SweepAsync(HealthSweepKind.Regular), "C18");

                result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);

                if (at11)
                {
                    result.Findings.Should().BeEmpty("the four pools are named after their Application Names, which the studio cannot identify");
                    result.Note.Should().MatchRegex(@"Not judged for ([4-9]|[1-9][0-9]+) named pool\(s\) of this process that the studio cannot identify");
                }
                else
                {
                    result.Findings.Should().ContainSingle("below Npgsql 11 the pools are named by their connection strings, which parse");
                }
            }

            await using MatrixHost with = await MatrixHost.CreateAsync(
                server,
                MatrixRole.App,
                services: s => s.AddSingleton<IPostgresPoolIdentitySource>(identity));

            HealthCheckResult counted = PostureHost.Result(await with.SweepAsync(HealthSweepKind.Regular), "C18");

            counted.Outcome.Should().Be(HealthCheckOutcome.Checked, counted.Problem?.Reason);
            HealthFinding finding = counted.Findings.Should().ContainSingle().Subject;
            finding.Evidence.Should().Contain(x => x.Label == "Pools to this database as this login" && x.Value == "5", "the four of the host and the studio's own");
            finding.Evidence.Should().Contain(x => x.Label == "Maximum Pool Size, added up" && x.Value == "500 connections at most from 5 pools");

            if (at11)
            {
                identity.Calls.Should().BeGreaterThan(0, "the pools' names do not parse, so the studio asked the host");
            }
            else
            {
                identity.Calls.Should().Be(0, "every pool name parses: the identity source is not asked");
            }

            string everything = string.Join('\n', finding.Title, finding.WhyItMatters, finding.Caveat, finding.Remedy!.Code, string.Join('\n', finding.Evidence.Select(static x => x.Label + x.Value)));
            everything.Should().NotContain("web/").And.NotContain("Host=").And.NotContain("Password");
        }
        finally
        {
            foreach (NpgsqlDataSource pool in pools)
            {
                await pool.DisposeAsync();
            }
        }
    }

    private sealed class HeldPools(IReadOnlyList<NpgsqlDataSource> pools) : IPostgresPoolIdentitySource
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public IEnumerable<NpgsqlDataSource> GetDataSources()
        {
            Interlocked.Increment(ref calls);
            return pools;
        }
    }
}
