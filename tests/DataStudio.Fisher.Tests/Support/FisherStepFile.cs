using Fisher;

using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

namespace DataStudio.Fisher.Tests.Support;

public sealed record StepLedgerOpened(string Owner);

public sealed record StepDeposited(decimal Amount);

public sealed record StepCredited(decimal Amount);

public sealed record StepClosed;

public sealed record StepStamped(string Note);

public sealed record StepTag(string Value);

/// <summary>A self-aggregating ledger: a deposit adds to the balance, a negative one throws, and closing deletes it.</summary>
public sealed class StepLedger
{
    public string Id { get; set; } = string.Empty;

    public string Owner { get; set; } = string.Empty;

    public decimal Balance { get; set; }

    public string? Note { get; set; }

    public static StepLedger Create(StepLedgerOpened opened) => new() { Owner = opened.Owner };

    public void Apply(StepDeposited deposited)
    {
        if (deposited.Amount < 0)
        {
            throw new InvalidOperationException("negative deposit");
        }

        Balance += deposited.Amount;
    }

    public void Apply(StepStamped stamped) => Note = stamped.Note;

    public static bool ShouldDelete(StepClosed closed) => true;
}

/// <summary>An aggregate whose <c>Apply</c> asks for the session it is folded in: the studio opens none, so it gets none.</summary>
public sealed class StepSessionLedger
{
    public string Id { get; set; } = string.Empty;

    public decimal Balance { get; set; }

    public static StepSessionLedger Create(StepLedgerOpened opened) => new();

    public void Apply(StepDeposited deposited, IQuerySession session) => Balance += session.TenantId.Length * 0 + deposited.Amount;
}

/// <summary>An aggregate that handles one event only, so a store that registers it alone does not map the ledger's other events.</summary>
public sealed class StepTally
{
    public string Id { get; set; } = string.Empty;

    public static StepTally Create(StepLedgerOpened opened) => new();
}

/// <summary>The tally, for a store that identifies its streams by a GUID.</summary>
public sealed class StepGuidTally
{
    public Guid Id { get; set; }

    public static StepGuidTally Create(StepLedgerOpened opened) => new();
}

/// <summary>An aggregate that handles the deposit, so a store that registers it alone is asked about an event type it has not otherwise mapped.</summary>
public sealed class StepDepositTally
{
    public string Id { get; set; } = string.Empty;

    public decimal Total { get; set; }

    public static StepDepositTally Create(StepLedgerOpened opened) => new();

    public void Apply(StepDeposited deposited) => Total += deposited.Amount;
}

/// <summary>
/// A Fisher store over a real file with streams for time travel and the stepper: one ledger of several shapes, written by Fisher itself, and the same file configured again
/// (a second store over it) the way a host that upcasts, maps less or has no binary serializer would read it.
/// </summary>
internal sealed class FisherStepFile : IAsyncDisposable
{
    public const string Acme = "acme";
    public const string Globex = "globex";

    /// <summary>The ways a store is configured over the file.</summary>
    internal enum Mode
    {
        /// <summary>The ledger as a snapshot, with a binary serializer for the stamp.</summary>
        Plain,

        /// <summary>As plain, with conjoined tenancy.</summary>
        Tenanted,

        /// <summary>As plain, with an upcast from a deposit to a credit.</summary>
        Upcasting,

        /// <summary>Only the tally registered: the ledger's events are not mapped here.</summary>
        Unmapped,

        /// <summary>As plain, with no binary serializer for the stamp.</summary>
        NoBinarySerializer,

        /// <summary>Only the deposit tally mapped, as a document and no projection: it handles the deposit, which nothing else here maps until its aggregator is built.</summary>
        UnmappedButHandled,

        /// <summary>Streams identified by a GUID, which the file's own streams are not: for what is refused before a stream is read.</summary>
        GuidStreams,
    }

    private FisherStepFile(string folder, DocumentStore store)
    {
        Folder = folder;
        Store = store;
    }

    public string Folder { get; }

    public DocumentStore Store { get; }

    public string FilePath => Path.Combine(Folder, "store.db");

    public static void Configure(StoreOptions options, string file, Mode mode = Mode.Plain)
    {
        options.Connection(UnpooledSqlite.For(file));
        options.Events.StreamIdentity = StreamIdentity.AsString;

        if (mode == Mode.Unmapped)
        {
            options.Projections.Snapshot<StepTally>(SnapshotLifecycle.Async);

            return;
        }

        if (mode == Mode.GuidStreams)
        {
            options.Events.StreamIdentity = StreamIdentity.AsGuid;
            options.Projections.Snapshot<StepGuidTally>(SnapshotLifecycle.Async);

            return;
        }

        if (mode == Mode.UnmappedButHandled)
        {
            options.Schema.For<StepDepositTally>();

            return;
        }

        if (mode == Mode.Tenanted)
        {
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Schema.For<StepLedger>().MultiTenanted();
            options.Schema.For<StepSessionLedger>().MultiTenanted();
        }

        options.Events.RegisterTagType<StepTag>("step");
        options.Projections.Snapshot<StepLedger>(SnapshotLifecycle.Async);
        options.Projections.Snapshot<StepSessionLedger>(SnapshotLifecycle.Async);

        if (mode != Mode.NoBinarySerializer)
        {
            options.Events.UseBinarySerializer<StepStamped>(new BlobLikeSerializer());
        }

        if (mode == Mode.Upcasting)
        {
            options.Events.Upcasters.Upcast<StepDeposited, StepCredited>(static old => new StepCredited(old.Amount));
        }
    }

    /// <summary>The streams: <c>ledger-1</c> (4 events), <c>ledger-long</c> (25), <c>ledger-bad</c> (a deposit that throws), <c>ledger-closed</c>, <c>ledger-archived</c>, <c>ledger-binary</c>.</summary>
    public static async Task<FisherStepFile> CreateAsync(Mode mode = Mode.Plain)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        DocumentStore store = DocumentStore.For(o => Configure(o, Path.Combine(folder, "store.db"), mode));
        FisherStepFile file = new(folder, store);
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        foreach (string? tenant in mode == Mode.Tenanted ? new string?[] { Acme, Globex } : new string?[] { null })
        {
            await using IDocumentSession session = store.LightweightSession(tenant);
            decimal scale = tenant == Globex ? 100 : 1;

            session.Events.StartStream<StepLedger>("ledger-1", new StepLedgerOpened(tenant ?? "ada"), new StepDeposited(10 * scale), new StepDeposited(5 * scale), new StepDeposited(7 * scale));
            session.Events.StartStream<StepLedger>("ledger-long", [new StepLedgerOpened("long"), .. Enumerable.Range(0, 24).Select(static _ => (object) new StepDeposited(1))]);
            session.Events.StartStream<StepLedger>("ledger-bad", new StepLedgerOpened("bad"), new StepDeposited(3), new StepDeposited(-1), new StepDeposited(2));
            session.Events.StartStream<StepLedger>("ledger-closed", new StepLedgerOpened("closed"), new StepDeposited(5), new StepClosed());
            session.Events.StartStream<StepLedger>("ledger-archived", new StepLedgerOpened("old"), new StepDeposited(1));
            session.Events.StartStream<StepLedger>("ledger-binary", new StepLedgerOpened("bin"), new StepStamped("stamped"));
            await session.SaveChangesAsync();

            session.Events.ArchiveStream("ledger-archived");
            await session.SaveChangesAsync();
        }

        return file;
    }

    /// <summary>Disposes the store, so that nothing holds the file open (its connections are unpooled).</summary>
    public async Task StopStoreAsync() => await Store.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await StopStoreAsync();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A connection the pool has not yet let go of: the temp folder is left for the machine's own clean-up.
        }
    }

    /// <summary>Stores a body as its UTF-8 JSON bytes: a binary body for a binary event.</summary>
    private sealed class BlobLikeSerializer : IEventBinarySerializer
    {
        public byte[] Serialize(Type type, object data) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data, type);

        public object Deserialize(Type type, byte[] data) => System.Text.Json.JsonSerializer.Deserialize(data, type)!;
    }
}
