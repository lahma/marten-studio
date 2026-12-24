using DataStudio.Postgres.Internal.Sql;
using Microsoft.Playwright;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to.
/// </summary>
/// <remarks>
/// One collection, so the scenarios run one after another against one browser and two sample hosts. They
/// are the most expensive tests in the repository — a Chromium, two .NET processes and a Postgres — and
/// running two of them at once would measure the machine rather than the studio. It is also kept out of
/// the parallel run altogether (<c>DisableParallelization</c>): xunit then runs it after every parallel
/// collection has finished, so a sign-in never waits behind six hundred live tests competing for the same
/// cores — which is what made <c>A_viewer_sees_the_write_controls_refused_with_a_reason</c> time out on a
/// loaded machine while it passed in half a second on a quiet one.
/// </remarks>
[CollectionDefinition(BrowserSuite.Name, DisableParallelization = true)]
public sealed class BrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "browser";
}

/// <summary>
/// One Chromium and two sample hosts, shared by every scenario in the collection.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two hosts, two databases.</b> One is mounted at the default <c>/marten</c> and one at
/// <c>/ops/marten</c>, because sub-path mounting is the failure this suite exists for (D11) and it cannot
/// be reconfigured on a running host. They get a database each rather than a schema each: the sample's
/// schema names are constants in <c>SampleStore</c>, so two hosts on one database would race to create
/// the same tables and then seed them twice.
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture(PostgresFixture postgres) : BrowserFixture
{
    /// <summary>The database the default-mount host owns.</summary>
    public const string RootDatabase = "browser_root";

    /// <summary>The database the sub-path host owns.</summary>
    public const string SubPathDatabase = "browser_subpath";

    /// <summary>Where the sub-path host mounts the studio.</summary>
    public const string SubPath = "/ops/marten";

    private SampleHost? root;
    private SampleHost? subPath;
    private string? rootConnectionString;

    /// <summary>The host with the studio at its default <c>/marten</c>.</summary>
    internal SampleHost Root => root
        ?? throw new InvalidOperationException("The default-mount sample host was not started.");

    /// <summary>
    /// The default-mount host's database, for a scenario that has to change something as another client of the server
    /// would - the health advisor's toast scenario puts a HiLo row near its ceiling, which no demo switch does.
    /// </summary>
    internal string RootConnectionString => rootConnectionString
        ?? throw new InvalidOperationException("The default-mount sample host's database was not created.");

    /// <summary>The assembly's Postgres, for a scenario that starts a sample host of its own.</summary>
    internal PostgresFixture Postgres => postgres;

    /// <summary>The host with the studio at <see cref="SubPath" />.</summary>
    internal SampleHost SubPathHost => subPath
        ?? throw new InvalidOperationException("The sub-path sample host was not started.");

    /// <summary>Starts both hosts.</summary>
    protected override async ValueTask StartAsync()
    {
        string rootConnection = await CreateDatabaseAsync(postgres, RootDatabase);
        string subPathConnection = await CreateDatabaseAsync(postgres, SubPathDatabase);
        rootConnectionString = rootConnection;

        root = await SampleHost.StartAsync(rootConnection);
        subPath = await SampleHost.StartAsync(subPathConnection, SubPath);

        await SampleHost.WaitForSeedAsync(rootConnection);
        await SampleHost.WaitForSeedAsync(subPathConnection);

        // Once per host, and outside any scenario's timeout.
        await WarmUpAsync(Browser, root);
        await WarmUpAsync(Browser, subPath);
    }

    /// <summary>
    /// Pays a freshly started host's first sign-in and first studio page outside any scenario's timeout - what the
    /// fixture does for its own two hosts, for a scenario that starts one of its own.
    /// </summary>
    internal static Task WarmUpAsync(IBrowser browser, SampleHost host) => WarmUpAsync(browser, host, host.StudioUrl("marten"));

    /// <summary>Stops both hosts by pid.</summary>
    protected override async ValueTask StopAsync()
    {
        if (root is not null)
        {
            await root.DisposeAsync();
        }

        if (subPath is not null)
        {
            await subPath.DisposeAsync();
        }
    }

    /// <summary>
    /// A database of this suite's own on the assembly's container, dropped first so that a reused
    /// container carrying an earlier run's data still gives this one an empty store.
    /// </summary>
    /// <param name="postgres">The assembly's container.</param>
    /// <param name="name">The database name; a literal constant of this class, never anything typed.</param>
    internal static async Task<string> CreateDatabaseAsync(PostgresFixture postgres, string name)
    {
        ArgumentNullException.ThrowIfNull(postgres);

        // Quoted through the studio's own SqlIdentifier, which is how every identifier reaches SQL
        // anywhere in this repository - the same rule PostgresFixture.CreateSchemaAsync follows.
        string quoted = SqlIdentifier.Quote(name);

        await using (NpgsqlConnection connection = await postgres.OpenAsync())
        {
            // `with (force)` disconnects whatever is still attached from a previous run; without it a
            // reused container with a leaked session makes the drop hang rather than fail.
            await using (var drop = new NpgsqlCommand($"drop database if exists {quoted} with (force)", connection))
            {
                await drop.ExecuteNonQueryAsync();
            }

            await using var create = new NpgsqlCommand($"create database {quoted}", connection);
            await create.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = name }.ConnectionString;
    }
}
