using Npgsql;

using DataStudio.Postgres.Integration.Tests.Database;
using DataStudio.Sample.Postgres.Data;

namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another.
/// </summary>
/// <remarks>
/// Kept out of the parallel run, as the Marten suite's is: a Chromium, a .NET process and a Postgres are the most
/// expensive things a test here starts, and a sign-in must never wait behind the rest of the suite. It also keeps the
/// sample's tenant databases - <c>tenant_a</c>, <c>tenant_b</c>, <c>tenant_c</c>, fixed names - away from
/// <see cref="TenantDemoLiveTests" />, which drops them: xunit runs non-parallel collections one after the other.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Postgres</c> on real Kestrel over a database of this suite's container.
/// </summary>
/// <remarks>
/// <para>
/// <b>Pointed at the suite's container</b> rather than started zero-config (<see cref="PostgresSampleHostTests" />
/// proves that start): so the scenarios can read what the sample's databases hold. The admin database is
/// <see cref="AdminDatabase" />, and the sample - started with <c>--allow-data-generation</c>, without which it writes nothing
/// to a database it did not start - creates its three tenant databases beside it, as it would on any server.
/// </para>
/// <para>
/// <b>A snapshot before anybody looks.</b> The sample seeds before it listens, so once it answers, its databases hold
/// everything they will hold; <see cref="Before" /> is read then, before the warm-up navigates anywhere, and the
/// first-navigation scenario compares the databases against it after visiting every core page.
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture(PostgresFixture postgres) : BrowserFixture
{
    /// <summary>The sample's admin database on the suite's container.</summary>
    public const string AdminDatabase = "ps_browser_admin";

    private SampleHost? host;
    private ServerSnapshot? before;
    private IReadOnlyList<string> databases = [];

    /// <summary>The sample host.</summary>
    internal SampleHost Host => host ?? throw new InvalidOperationException("The sample host was not started.");

    /// <summary>The admin database and the three tenant databases, by connection string.</summary>
    internal IReadOnlyList<string> Databases => databases;

    /// <summary>What the sample's databases held once it was seeded, before any page was opened.</summary>
    internal ServerSnapshot Before => before ?? throw new InvalidOperationException("The sample's databases were not read.");

    /// <summary>The prefix the snapshot lists the server's databases by: the tenants'.</summary>
    internal const string SnapshotPrefix = "tenant_";

    /// <summary>Starts the sample.</summary>
    protected override async ValueTask StartAsync()
    {
        // A reused container may hold tenant databases an earlier run's sample or TenantDemoLiveTests made.
        await TenantDatabases.DropAsync(postgres, CancellationToken.None);
        string admin = await postgres.CreateDatabaseAsync(AdminDatabase);

        // A database of the suite's, not the sample's own container: the sample writes its demo data only when told to.
        host = await SampleHost.StartAsync(admin, allowDataGeneration: true);

        databases =
        [
            admin,
            .. TenantDemo.TenantNames.Select(tenant => new NpgsqlConnectionStringBuilder(admin) { Database = tenant }.ConnectionString),
        ];

        before = await ServerSnapshot.ReadAsync(databases, SnapshotPrefix, CancellationToken.None);

        await WarmUpAsync(Browser, host, host.StudioUrl("postgres"));
    }

    /// <summary>Stops the host by pid, then drops the databases the sample made.</summary>
    protected override async ValueTask StopAsync()
    {
        if (host is not null)
        {
            await host.DisposeAsync();
            await TenantDatabases.DropAsync(postgres, CancellationToken.None);
            await postgres.DropDatabaseAsync(AdminDatabase);
        }
    }
}
