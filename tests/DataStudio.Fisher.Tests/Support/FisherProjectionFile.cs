using Fisher;

using JasperFx.Events;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Live;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// A Fisher file with events and one async projection (<c>Booking</c>, whose one shard is <c>Booking:All</c>), made by Fisher inside the test, and hosts over it with and without the application's own
/// daemon: what the projections area is tested on (no Docker). The file is made, its store disposed, and then it is the host's to run or not.
/// </summary>
internal sealed class FisherProjectionFile : IDisposable
{
    /// <summary>The one shard the projection runs as.</summary>
    public const string Shard = "Booking:All";

    private FisherProjectionFile(string folder, int events, bool sliceIndexed)
    {
        Folder = folder;
        Events = events;
        SliceIndexed = sliceIndexed;
    }

    /// <summary>Whether the store also registers <c>Orders</c>, a multi-stream projection that keeps a slice index (shard <c>Orders:All</c>, table <c>fi_slice_index_orders</c>).</summary>
    public bool SliceIndexed { get; }

    /// <summary>The folder the file is in.</summary>
    public string Folder { get; }

    /// <summary>The file's path.</summary>
    public string FilePath => Path.Combine(Folder, "store.db");

    /// <summary>How many events the file holds, one to a stream: its high-water mark.</summary>
    public int Events { get; }

    /// <summary>The store's configuration: events with string stream ids, and <c>Booking</c> as an async snapshot.</summary>
    /// <param name="options">The store's options.</param>
    /// <param name="file">The file's path.</param>
    /// <param name="sliceIndexed">Whether to register the slice-indexed <c>Orders</c> projection too.</param>
    public static void Configure(StoreOptions options, string file, bool sliceIndexed = false)
    {
        options.Connection("Data Source=" + file);
        options.Events.StreamIdentity = StreamIdentity.AsString;
        options.Projections.Snapshot<Booking>(SnapshotLifecycle.Async);

        if (sliceIndexed)
        {
            options.Projections.Add(new OrdersTallyProjection(), ProjectionLifecycle.Async);
        }
    }

    /// <summary>Makes the file: its tables, and <paramref name="events" /> streams of one event each. The store that made it is gone when this returns.</summary>
    /// <param name="events">How many streams.</param>
    /// <param name="sliceIndexed">Whether the store also registers the slice-indexed <c>Orders</c> projection.</param>
    public static async Task<FisherProjectionFile> CreateAsync(int events = 3, bool sliceIndexed = false)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        FisherProjectionFile file = new(folder, events, sliceIndexed);

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, file.FilePath, sliceIndexed)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync();

            await using IDocumentSession session = store.LightweightSession();

            for (int i = 1; i <= events; i++)
            {
                session.Events.StartStream<Booking>("booking-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), new Booking_Made(i, 5));
            }

            await session.SaveChangesAsync();
        }

        SqliteConnection.ClearAllPools();

        return file;
    }

    /// <summary>
    /// A host as an application with the Fisher module builds it, over the file. <paramref name="daemon" /> registers Fisher's own coordinator (<c>AddAsyncDaemon()</c>), which is not started: a test
    /// starts it, or leaves it as a host that has not started yet.
    /// </summary>
    /// <param name="daemon">Whether the application registers a coordinator.</param>
    /// <param name="options">The module's options; every capability is on when none is given.</param>
    /// <param name="register">The host's own registrations, before the studio's.</param>
    public ServiceProvider Host(bool daemon, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(
            options ?? (static o => o.Capabilities = FisherCapabilities.All()),
            services =>
            {
                // No cache to hide a change behind: a test reads, acts and reads again.
                services.AddSingleton(new StudioSnapshotCache(TimeProvider.System, TimeSpan.Zero));

                AddKitSingletons(services);

                FisherConfigurationExpression expression = services.AddFisher(o => Configure(o, FilePath, SliceIndexed));

                if (daemon)
                {
                    expression.AddAsyncDaemon();
                }

                register?.Invoke(services);
            });

    /// <summary>
    /// The kit's singletons the projections' service asks the container for when it uses them - the detached operations, the pause this process issued and the lag samples. The kit's own
    /// registration is the module's last step, and it also registers the pages' services of every other area, which this worktree's host has not got.
    /// </summary>
    /// <param name="services">The host's service collection.</param>
    public static void AddKitSingletons(IServiceCollection services)
    {
        services.AddSingleton<StudioOperationTracker>();
        services.AddSingleton<DaemonControlState>();
        services.AddSingleton<ProjectionLagHistory>();
    }

    /// <summary>Writes one progression row, as a daemon of an earlier deployment would have left it.</summary>
    /// <param name="name">The row's name.</param>
    /// <param name="sequence">Its position.</param>
    public async Task InsertProgressionAsync(string name, long sequence)
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "insert into fi_event_progression (name, last_seq_id) values ($name, $seq)";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$seq", sequence);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Runs one statement on a connection of the test's own: the rows a daemon of an earlier deployment would have left.</summary>
    /// <param name="sql">The statement.</param>
    public async Task ExecuteAsync(string sql)
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>How many rows a table of the file holds.</summary>
    /// <param name="table">The table's name.</param>
    public async Task<long> CountAsync(string table)
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select count(*) from " + table;

        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Every progression row of the file, name to position, read on a connection of the test's own.</summary>
    public async Task<Dictionary<string, long>> ProgressionAsync()
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select name, last_seq_id from fi_event_progression";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();

        Dictionary<string, long> rows = new(StringComparer.Ordinal);

        while (await reader.ReadAsync())
        {
            rows[reader.GetString(0)] = reader.GetInt64(1);
        }

        return rows;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The application's coordinator, started over a host's file: the daemon runs until this is disposed.</summary>
internal sealed class RunningDaemon : IAsyncDisposable
{
    private readonly IProjectionCoordinator coordinator;

    private RunningDaemon(IProjectionCoordinator coordinator, IProjectionDaemon daemon)
    {
        this.coordinator = coordinator;
        Daemon = daemon;
    }

    /// <summary>The file's daemon.</summary>
    public IProjectionDaemon Daemon { get; }

    /// <summary>Starts the host's coordinator and waits until the daemon has caught up with every event the file holds.</summary>
    /// <param name="host">The host, built with a daemon.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    public static async Task<RunningDaemon> StartAsync(IServiceProvider host, CancellationToken cancellationToken)
    {
        IProjectionCoordinator coordinator = host.GetRequiredService<IProjectionCoordinator>();
        await coordinator.StartAsync(cancellationToken);

        IProjectionDaemon daemon = coordinator.DaemonForMainDatabase();
        await daemon.WaitForNonStaleData(TimeSpan.FromSeconds(30));

        return new RunningDaemon(coordinator, daemon);
    }

    public async ValueTask DisposeAsync()
    {
        await coordinator.StopAsync(CancellationToken.None);
        SqliteConnection.ClearAllPools();
    }
}

/// <summary>What the slice-indexed projection keeps.</summary>
public class OrderTally
{
    public Guid Id { get; set; }

    public int Count { get; set; }

    public void Apply(OrderPlaced placed) => Count++;
}

/// <summary>A multi-stream projection grouped by a delegate, which keeps a slice index (<c>fi_slice_index_orders</c>) and parks failing identities.</summary>
public partial class OrdersTallyProjection : global::Fisher.Projections.MultiStreamProjection<OrderTally, Guid>
{
    public static readonly Guid Shared = Guid.Parse("6a9e05a4-41d1-4b3b-9a4c-6c3c4b1d2e02");

    public OrdersTallyProjection()
    {
        Name = "Orders";
        Identity<OrderPlaced>(_ => Shared);
        Options.UseSliceIndex();
    }
}
