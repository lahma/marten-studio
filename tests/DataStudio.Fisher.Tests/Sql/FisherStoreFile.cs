using System.Text.Json;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Sqlite.Internal.Sql;

using Fisher;

using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

public sealed class Customer
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;
}

public sealed class Part
{
    public string Id { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

public abstract class Animal
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class Dog : Animal;

public sealed class Cat : Animal;

public sealed class Invoice
{
    public string Id { get; set; } = string.Empty;

    public decimal Total { get; set; }
}

public sealed class Counter
{
    public int Id { get; set; }

    public int Value { get; set; }
}

public sealed class Ghost
{
    public Guid Id { get; set; }
}

public sealed class Order
{
    public Guid Id { get; set; }
}

public record OrderPlaced(string Customer);

public record ItemAdded(string Sku);

public record Blob(string Text);

public record BasketId(string Value);

public record Booking_Made(int Number, decimal Amount);

public class Booking
{
    public string Id { get; set; } = string.Empty;

    [NaturalKey]
    public int Number { get; set; }

    public decimal Balance { get; set; }

    [NaturalKeySource]
    public static Booking Create(Booking_Made made) => new() { Number = made.Number, Balance = made.Amount };
}

/// <summary>Stores a <see cref="Blob" /> as its UTF-8 JSON bytes: a binary body for a binary event.</summary>
internal sealed class BlobSerializer : IEventBinarySerializer
{
    public byte[] Serialize(Type type, object data) => JsonSerializer.SerializeToUtf8Bytes(data, type);

    public object Deserialize(Type type, byte[] data) => JsonSerializer.Deserialize(data, type)!;
}

/// <summary>
/// A Fisher store over a real SQLite file in a folder of its own, made by Fisher inside the test (no Docker): the file, its data, and the reads the module's builders make over it on the SQLite module's
/// guarded runner. <c>PlainAsync</c> is a single-tenant store with the document options of the module's pages; <c>TenantedAsync</c> is conjoined, with a schema name and string stream identity.
/// </summary>
internal sealed class FisherStoreFile : IAsyncDisposable
{
    public const string Acme = "acme";
    public const string Globex = "globex";

    /// <summary>A cap no test document reaches: the whole value is brought back.</summary>
    public const int Big = 1_000_000;

    private FisherStoreFile(string folder, DocumentStore store)
    {
        Folder = folder;
        Store = store;
    }

    public string Folder { get; }

    public DocumentStore Store { get; }

    public string FilePath => Path.Combine(Folder, "store.db");

    public string ConnectionString => UnpooledSqlite.For(FilePath);

    public Guid CustomerId { get; private set; }

    public Guid DeletedCustomerId { get; private set; }

    public Guid StreamId { get; private set; }

    public Guid ArchivedStreamId { get; private set; }

    public long BinarySeqId { get; private set; }

    private static string NewFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        return folder;
    }

    /// <summary>Applies the options that every variant shares onto a store's configuration.</summary>
    public static void Configure(StoreOptions options, string file, bool tenanted, bool withExtraDuplicate = false, bool withGhost = false, bool singleTenantedEvents = false)
    {
        options.Connection(UnpooledSqlite.For(file));

        if (singleTenantedEvents)
        {
            // Conjoined documents beside events that are not: Fisher still writes each session's tenant into the streams' rows.
            options.Events.StreamIdentity = StreamIdentity.AsString;
            options.Schema.For<Booking>().MultiTenanted();
            options.Projections.Snapshot<Booking>(SnapshotLifecycle.Inline);

            return;
        }

        if (tenanted)
        {
            options.DatabaseSchemaName = "app";
            options.Events.StreamIdentity = StreamIdentity.AsString;
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Events.RegisterTagType<BasketId>("basket");
            options.Schema.For<Invoice>().MultiTenanted().UseNumericRevisions();
            options.Schema.For<Part>().UseOptimisticConcurrency();
            options.Schema.For<Booking>().MultiTenanted();
            options.Projections.Snapshot<Booking>(SnapshotLifecycle.Inline);
        }
        else
        {
            options.Events.UseBinarySerializer<Blob>(new BlobSerializer());
            options.Schema.For<Customer>().SoftDeleted().Duplicate(x => x.Name).Metadata(m =>
            {
                m.CreatedAt.Enabled = true;
                m.LastModifiedBy.Enabled = true;
            });
            options.Schema.For<Part>().UseOptimisticConcurrency();
            options.Schema.For<Animal>().AddSubClass<Dog>().AddSubClass<Cat>();
            options.Schema.For<Counter>();

            if (withExtraDuplicate)
            {
                options.Schema.For<Customer>().Duplicate(x => x.City);
            }

            if (withGhost)
            {
                options.Schema.For<Ghost>();
            }
        }
    }

    /// <summary>A single-tenant store: soft delete, a duplicated field, metadata, a hierarchy, optimistic concurrency, an integer id, a binary event, an archived stream.</summary>
    public static async Task<FisherStoreFile> PlainAsync()
    {
        string folder = NewFolder();
        DocumentStore store = DocumentStore.For(o => Configure(o, Path.Combine(folder, "store.db"), tenanted: false));
        FisherStoreFile file = new(folder, store);
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        await using (IDocumentSession session = store.LightweightSession())
        {
            Customer kept = new() { Id = Guid.NewGuid(), Name = "Ada", City = "Turku" };
            Customer gone = new() { Id = Guid.NewGuid(), Name = "Bob", City = "Oulu" };
            session.Store(kept, gone, new Customer { Id = Guid.NewGuid(), Name = "Cy", City = "Espoo" });
            session.Store(new Part { Id = "p-1", Label = "bolt" }, new Part { Id = "P-2", Label = "nut" });
            session.Store<Animal>(new Dog { Id = Guid.NewGuid(), Name = "Rex" }, new Cat { Id = Guid.NewGuid(), Name = "Tom" });
            session.Store(new Counter { Id = 7, Value = 1 }, new Counter { Id = 21, Value = 2 });
            await session.SaveChangesAsync();

            session.Delete(gone);
            await session.SaveChangesAsync();

            file.CustomerId = kept.Id;
            file.DeletedCustomerId = gone.Id;
        }

        await using (IDocumentSession session = store.LightweightSession())
        {
            file.StreamId = Guid.NewGuid();
            session.Events.StartStream<Order>(file.StreamId, new OrderPlaced("Ada"), new ItemAdded("sku-1"), new ItemAdded("sku-2"));
            session.Events.StartStream<Order>(Guid.NewGuid(), new OrderPlaced("Cy"));
            file.ArchivedStreamId = Guid.NewGuid();
            session.Events.StartStream<Order>(file.ArchivedStreamId, new OrderPlaced("Old"), new ItemAdded("sku-9"));
            session.Events.Append(file.StreamId, new Blob("binary body"));
            await session.SaveChangesAsync();

            session.Events.ArchiveStream(file.ArchivedStreamId);
            await session.SaveChangesAsync();
        }

        FisherSchema schema = await file.SchemaAsync();
        List<FisherEventRow> blobs = await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, "blob", null, null, true, true, false, Big, 1), FisherEventQueries.Read);
        file.BinarySeqId = blobs.Single().SeqId;

        return file;
    }

    /// <summary>A conjoined store with the schema name <c>app</c>: tenants, numeric revisions, a tag type, a natural key, string stream ids.</summary>
    public static async Task<FisherStoreFile> TenantedAsync()
    {
        string folder = NewFolder();
        DocumentStore store = DocumentStore.For(o => Configure(o, Path.Combine(folder, "store.db"), tenanted: true));
        FisherStoreFile file = new(folder, store);
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        foreach (string tenant in new[] { Acme, Globex })
        {
            await using IDocumentSession session = store.LightweightSession(tenant);
            session.Store(new Invoice { Id = "inv-1", Total = 10 }, new Invoice { Id = "inv-2", Total = 20 });
            session.Store(new Part { Id = "part-" + tenant, Label = tenant });

            IEvent placed = session.Events.BuildEvent(new OrderPlaced(tenant));
            placed.WithTag(new BasketId("basket-" + tenant));
            session.Events.StartStream("stream-1", placed);
            session.Events.StartStream<Booking>("booking-" + tenant, new Booking_Made(tenant == Acme ? 100 : 200, 5));
            await session.SaveChangesAsync();
        }

        return file;
    }

    /// <summary>
    /// A store whose documents are conjoined and whose events are not (<c>TenancyStyle.Single</c>), with two tenants each starting a booking stream: the natural-key table is the one that
    /// Fisher keys by tenant or not, and the streams' rows carry the session's tenant either way.
    /// </summary>
    public static async Task<FisherStoreFile> SingleTenantedEventsAsync()
    {
        string folder = NewFolder();
        DocumentStore store = DocumentStore.For(o => Configure(o, Path.Combine(folder, "store.db"), tenanted: false, singleTenantedEvents: true));
        FisherStoreFile file = new(folder, store);
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        foreach (string tenant in new[] { Acme, Globex })
        {
            await using IDocumentSession session = store.LightweightSession(tenant);
            session.Events.StartStream<Booking>("booking-" + tenant, new Booking_Made(tenant == Acme ? 100 : 200, 5));
            await session.SaveChangesAsync();
        }

        return file;
    }

    /// <summary>Runs <paramref name="work" /> on the SQLite module's guarded connection to this file.</summary>
    public Task<T> ReadAsync<T>(Func<SqliteConnection, T> work) =>
        new SqliteStatementRunner(TimeSpan.FromSeconds(30)).RunAsync(ConnectionString, work, CancellationToken.None);

    /// <summary>The file's tables, declared by <paramref name="declaring" /> (this store when <see langword="null" />) and settled against the file's own columns.</summary>
    public async Task<FisherSchema> SchemaAsync(IDocumentStore? declaring = null) =>
        FisherSchema.From(declaring ?? Store, await ReadAsync(FisherReads.ActualColumns));

    public async Task<List<T>> RowsAsync<T>(FisherStatement? statement, Func<FisherRecord, T> map) =>
        statement is null ? throw new InvalidOperationException("The statement is null: the table was not created.") : await ReadAsync(c => FisherReads.Rows(c, statement, map));

    private bool stopped;

    /// <summary>Disposes the store, so that nothing holds the file open (its connections are unpooled and close when their use ends): what a host that is not running leaves behind.</summary>
    public async Task StopStoreAsync()
    {
        if (stopped)
        {
            return;
        }

        stopped = true;
        await Store.DisposeAsync();
    }

    /// <summary>
    /// A copy of the store's file that no connection has ever opened: the log checkpointed into the file while the store is open, the store stopped,
    /// then the file alone copied into a folder of its own. That is the closed case by construction, whatever a loaded machine or a parallel suite does
    /// with the store's own connections (they can outlive the store's disposal and keep its <c>-wal</c> and <c>-shm</c>). The copy's header still says WAL,
    /// so a read-only open of it adds the <c>-shm</c> and empty <c>-wal</c> that are the one allowed exception.
    /// </summary>
    /// <returns>The copy's path, in a folder under <see cref="Folder" /> (deleted with it).</returns>
    public async Task<string> ClosedCopyAsync()
    {
        await using (SqliteConnection connection = new(ConnectionString))
        {
            await connection.OpenAsync();
            await using SqliteCommand checkpoint = connection.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            await using SqliteDataReader result = await checkpoint.ExecuteReaderAsync();

            // (busy, log frames, checkpointed frames): a blocked checkpoint leaves frames in the log, which the copy of the file alone would lack - a stale copy that fails
            // later and somewhere else, or worse reads fewer rows and passes. The setup refuses it here.
            (await result.ReadAsync()).Should().BeTrue("a checkpoint answers one row");
            result.GetInt64(0).Should().Be(0, "the checkpoint was not blocked by another connection");
            result.GetInt64(1).Should().Be(result.GetInt64(2), "every frame of the log reached the file before it was copied");
        }

        await StopStoreAsync();

        string folder = Path.Combine(Folder, "closed");
        Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, "store.db");
        File.Copy(FilePath, copy);
        return copy;
    }

    public async ValueTask DisposeAsync()
    {
        await StopStoreAsync();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // The machine cleans the temporary folder.
        }
    }
}
