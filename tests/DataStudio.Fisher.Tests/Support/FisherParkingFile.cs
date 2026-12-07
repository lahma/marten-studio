using Fisher;

using JasperFx.Events;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Tests.Sql;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>How a <see cref="FisherParkingFile" /> spreads its data.</summary>
internal enum ParkingLayout
{
    /// <summary>One file, events that are not conjoined.</summary>
    Single,

    /// <summary>One file, events conjoined by tenant: the tenant is a value in the rows.</summary>
    Conjoined,

    /// <summary>A file per tenant (<c>acme.db</c> and <c>globex.db</c>), events not conjoined.</summary>
    FilePerTenant,

    /// <summary>
    /// A dynamic tenancy over a tenant source of the application's own, which the studio never lists (<c>default.db</c> for the default tenant and <c>acme.db</c> for <c>acme</c>), events not
    /// conjoined. Fisher 2.0.0-rc.6 refuses two tenants in one file unless the events are conjoined, so the files are apart, but the studio knows only the default tenant's file and
    /// cannot say its tenant list is whole: a visitor pinned to the default tenant is not told that file is exclusively theirs.
    /// </summary>
    UnlistedSource,
}

/// <summary>An event a poisoned stream's aggregate folds.</summary>
public record ParkTallied;

/// <summary>An event whose fold throws, so that the daemon parks the stream's identity (Fisher's default error policy).</summary>
/// <param name="Reason">Said in the exception's message.</param>
public record ParkPoisoned(string Reason);

/// <summary>An async snapshot that parks its identity when it folds a <see cref="ParkPoisoned" />.</summary>
public class ParkTally
{
    public string Id { get; set; } = string.Empty;

    public int Count { get; set; }

    public void Apply(ParkTallied tallied) => Count++;

    public void Apply(ParkPoisoned poisoned)
    {
        Count = -1;

        throw new InvalidOperationException("The stream is poisoned: " + poisoned.Reason);
    }
}

/// <summary>
/// A real Fisher file (or several) in which an async projection (<c>ParkTally</c>, whose one shard is <c>ParkTally:All</c>) has parked the identities of the streams that were poisoned: Fisher's own
/// daemon ran over it inside the test, so <c>fi_parked_identities</c> holds what Fisher writes (no Docker). The file is made, its store disposed, and then it is the host's to read.
/// </summary>
internal sealed class FisherParkingFile : IDisposable
{
    /// <summary>The shard the projection runs as.</summary>
    public const string Shard = "ParkTally:All";

    private FisherParkingFile(string folder, ParkingLayout layout)
    {
        Folder = folder;
        Layout = layout;
    }

    /// <summary>The folder the file or files are in.</summary>
    public string Folder { get; }

    /// <summary>How the data is spread over files.</summary>
    public ParkingLayout Layout { get; }

    /// <summary>The path of the file named <paramref name="name" /> in the folder.</summary>
    /// <param name="name">The file's name.</param>
    public string PathOf(string name) => Path.Combine(Folder, name);

    /// <summary>The store's configuration for a layout, over files in <paramref name="folder" />.</summary>
    /// <param name="options">The store's options.</param>
    /// <param name="folder">The folder the files are in.</param>
    /// <param name="layout">How the data is spread.</param>
    public static void Configure(StoreOptions options, string folder, ParkingLayout layout)
    {
        options.Events.StreamIdentity = StreamIdentity.AsString;
        options.Projections.Snapshot<ParkTally>(SnapshotLifecycle.Async);

        switch (layout)
        {
            case ParkingLayout.Single:
                options.Connection(UnpooledSqlite.For(Path.Combine(folder, "store.db")));
                break;

            case ParkingLayout.Conjoined:
                options.Connection(UnpooledSqlite.For(Path.Combine(folder, "store.db")));
                options.Events.TenancyStyle = TenancyStyle.Conjoined;
                options.Schema.For<ParkTally>().MultiTenanted();
                break;

            case ParkingLayout.FilePerTenant:
                options.MultiTenantedDatabases(tenants => tenants
                    .AddTenant(FisherStoreFile.Acme, UnpooledSqlite.For(Path.Combine(folder, "acme.db")))
                    .AddTenant(FisherStoreFile.Globex, UnpooledSqlite.For(Path.Combine(folder, "globex.db"))));
                break;

            case ParkingLayout.UnlistedSource:
                options.MultiTenantedDatabasesFrom(new UnlistedTenantSource(
                    UnpooledSqlite.For(Path.Combine(folder, "default.db")),
                    UnpooledSqlite.For(Path.Combine(folder, "acme.db"))));
                break;
        }
    }

    /// <summary>
    /// Makes the files and runs Fisher's own daemon until it has parked every poisoned identity: <paramref name="poisoned" /> are the (tenant, stream) pairs whose stream gets a poisoned event, and
    /// every tenant also gets one healthy stream. A layout with no tenant takes a <see langword="null" /> tenant. The store that made the files is gone when this returns.
    /// </summary>
    /// <param name="layout">How the data is spread.</param>
    /// <param name="poisoned">The streams to poison, by tenant.</param>
    public static async Task<FisherParkingFile> CreateAsync(ParkingLayout layout, params (string? Tenant, string Stream)[] poisoned)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        FisherParkingFile file = new(folder, layout);

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, folder, layout)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync();

            foreach (string? tenant in poisoned.Select(static x => x.Tenant).Append(layout == ParkingLayout.Single ? null : FisherStoreFile.Acme).Distinct())
            {
                await using IDocumentSession session = tenant is null ? store.LightweightSession() : store.LightweightSession(tenant);
                session.Events.Append("healthy-" + (tenant ?? "none"), new ParkTallied(), new ParkTallied());
                await session.SaveChangesAsync();
            }

            foreach ((string? tenant, string stream) in poisoned)
            {
                await using IDocumentSession session = tenant is null ? store.LightweightSession() : store.LightweightSession(tenant);
                session.Events.Append(stream, new ParkTallied(), new ParkPoisoned("the " + stream + " event"));
                await session.SaveChangesAsync();
            }

            IReadOnlyList<IProjectionDaemon> daemons = await store.BuildProjectionDaemonsAsync();

            try
            {
                foreach (IProjectionDaemon daemon in daemons)
                {
                    await daemon.StartAllAsync();
                }

                foreach (global::Fisher.Storage.FisherDatabase database in store.Tenancy.AllDatabases())
                {
                    await database.WaitForNonStaleProjectionDataAsync(TimeSpan.FromSeconds(30));
                }
            }
            finally
            {
                foreach (IProjectionDaemon daemon in daemons)
                {
                    await daemon.StopAllAsync();
                    daemon.Dispose();
                }
            }
        }

        return file;
    }

    /// <summary>A tenant source of the application's own: it answers for the default tenant and <c>acme</c>, and the studio never asks it to list (<c>FisherTenancyReader</c> knows only Fisher's own sources).</summary>
    private sealed class UnlistedTenantSource(string defaultConnectionString, string acmeConnectionString) : global::Fisher.Storage.ITenantSource
    {
        public bool TryFind(string tenantId, out global::Fisher.Storage.TenantRegistration registration)
        {
            string? connectionString = tenantId == global::JasperFx.StorageConstants.DefaultTenantId
                ? defaultConnectionString
                : tenantId == FisherStoreFile.Acme ? acmeConnectionString : null;

            registration = new global::Fisher.Storage.TenantRegistration(tenantId, connectionString ?? string.Empty);
            return connectionString is not null;
        }

        public ValueTask<IReadOnlyList<global::Fisher.Storage.TenantRegistration>> AllAsync(CancellationToken token = default) =>
            ValueTask.FromResult<IReadOnlyList<global::Fisher.Storage.TenantRegistration>>(
            [
                new(global::JasperFx.StorageConstants.DefaultTenantId, defaultConnectionString),
                new(FisherStoreFile.Acme, acmeConnectionString),
            ]);
    }

    /// <summary>A host as an application with the Fisher module builds it, over the files, with every capability on and no cache to hide a change behind.</summary>
    /// <param name="options">The module's options.</param>
    /// <param name="register">The host's own registrations, before the studio's.</param>
    public ServiceProvider Host(Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(
            options ?? (static o => o.Capabilities = FisherCapabilities.All()),
            services =>
            {
                services.AddSingleton(new global::DataStudio.Database.Services.Live.StudioSnapshotCache(TimeProvider.System, TimeSpan.Zero));
                services.AddFisher(o => Configure(o, Folder, Layout));
                register?.Invoke(services);
            });

    /// <summary>Every row of <c>fi_parked_identities</c> in the file named <paramref name="name" />, as (tenant, identity), read on a connection of the test's own.</summary>
    /// <param name="name">The file's name.</param>
    public async Task<List<(string Tenant, string Identity)>> ParkedRowsAsync(string name = "store.db")
    {
        await using SqliteConnection connection = new("Data Source=" + PathOf(name) + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select tenant_id, identity from fi_parked_identities order by tenant_id, identity";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();

        List<(string, string)> rows = [];

        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows;
    }

    public void Dispose()
    {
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
