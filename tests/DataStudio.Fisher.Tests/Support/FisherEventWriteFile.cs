using System.Globalization;

using Fisher;

using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Support;

public sealed record TallyOpened(string Owner);

public sealed record TallyAdded(int Amount);

public sealed record AccountOpened(string Owner);

public sealed record AccountAdded(int Amount);

public sealed record WriteTag(string Value);

/// <summary>A GUID-keyed aggregate the Guid file compacts into.</summary>
public sealed class WriteTally
{
    public Guid Id { get; set; }

    public string Owner { get; set; } = string.Empty;

    public int Total { get; set; }

    public static WriteTally Create(TallyOpened opened) => new() { Owner = opened.Owner };

    public void Apply(TallyAdded added) => Total += added.Amount;
}

/// <summary>A string-keyed aggregate the string and tenanted files compact into.</summary>
public sealed class WriteAccount
{
    public string Id { get; set; } = string.Empty;

    public string Owner { get; set; } = string.Empty;

    public int Total { get; set; }

    public static WriteAccount Create(AccountOpened opened) => new() { Owner = opened.Owner };

    public void Apply(AccountAdded added) => Total += added.Amount;
}

/// <summary>A second view of the same events, run by its own async shard: a shard that has not run is behind, and Fisher refuses to compact beneath it.</summary>
public sealed class WriteMirror
{
    public string Id { get; set; } = string.Empty;

    public int Total { get; set; }

    public static WriteMirror Create(AccountOpened opened) => new();

    public void Apply(AccountAdded added) => Total += added.Amount;
}

/// <summary>
/// A Fisher store over a real file for the archive and the compaction (P402-8): streams made by Fisher itself, with the file's store gone when it is handed to a host, and plain reads of what a
/// write left behind, on connections of the test's own.
/// </summary>
internal sealed class FisherEventWriteFile : IAsyncDisposable
{
    public const string Acme = "acme";
    public const string Globex = "globex";

    /// <summary>How the store is configured over the file.</summary>
    internal enum Mode
    {
        /// <summary>GUID stream ids, one aggregate.</summary>
        Guid,

        /// <summary>String stream ids, one aggregate and a tag type.</summary>
        String,

        /// <summary>String stream ids, conjoined tenancy, one aggregate and a tag type.</summary>
        Tenanted,

        /// <summary>As <see cref="String" />, with a second async view that has never run: compacting is refused beneath it.</summary>
        Behind,
    }

    private FisherEventWriteFile(string folder, Mode mode)
    {
        Folder = folder;
        Kind = mode;
    }

    public string Folder { get; }

    public Mode Kind { get; }

    public string FilePath => Path.Combine(Folder, "store.db");

    /// <summary>The GUID file's four-event stream.</summary>
    public Guid TallyId { get; private set; }

    /// <summary>The GUID file's single-event stream.</summary>
    public Guid SingleTallyId { get; private set; }

    /// <summary>The GUID file's archived stream.</summary>
    public Guid ArchivedTallyId { get; private set; }

    public static void Configure(StoreOptions options, string file, Mode mode)
    {
        options.Connection("Data Source=" + file);

        if (mode == Mode.Guid)
        {
            options.Projections.Snapshot<WriteTally>(SnapshotLifecycle.Async);

            return;
        }

        options.Events.StreamIdentity = StreamIdentity.AsString;
        options.Events.RegisterTagType<WriteTag>("write");
        options.Projections.Snapshot<WriteAccount>(SnapshotLifecycle.Async);

        if (mode == Mode.Tenanted)
        {
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Schema.For<WriteAccount>().MultiTenanted();
        }

        if (mode == Mode.Behind)
        {
            options.Projections.Snapshot<WriteMirror>(SnapshotLifecycle.Async);
        }
    }

    /// <summary>
    /// Makes the file. The GUID file holds <c>TallyId</c> (four events), <c>SingleTallyId</c> (one) and <c>ArchivedTallyId</c> (two, archived). The string files hold <c>acct-1</c> (four events, each tagged),
    /// <c>acct-2</c> (two), <c>acct-one</c> (one) and <c>acct-old</c> (two, archived); the tenanted one holds each of them for <see cref="Acme" /> and for <see cref="Globex" />, the second tenant's
    /// <c>acct-1</c> with different amounts.
    /// </summary>
    public static async Task<FisherEventWriteFile> CreateAsync(Mode mode)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        FisherEventWriteFile file = new(folder, mode);

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, file.FilePath, mode)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync();

            if (mode == Mode.Guid)
            {
                await using IDocumentSession session = store.LightweightSession();
                file.TallyId = System.Guid.NewGuid();
                file.SingleTallyId = System.Guid.NewGuid();
                file.ArchivedTallyId = System.Guid.NewGuid();
                session.Events.StartStream<WriteTally>(file.TallyId, new TallyOpened("ada"), new TallyAdded(1), new TallyAdded(2), new TallyAdded(3));
                session.Events.StartStream<WriteTally>(file.SingleTallyId, new TallyOpened("single"));
                session.Events.StartStream<WriteTally>(file.ArchivedTallyId, new TallyOpened("old"), new TallyAdded(9));
                await session.SaveChangesAsync();

                session.Events.ArchiveStream(file.ArchivedTallyId);
                await session.SaveChangesAsync();
            }
            else
            {
                foreach (string? tenant in mode == Mode.Tenanted ? new string?[] { Acme, Globex } : new string?[] { null })
                {
                    await using IDocumentSession session = store.LightweightSession(tenant);
                    int scale = tenant == Globex ? 100 : 1;

                    session.Events.StartStream<WriteAccount>("acct-1", Tagged(new AccountOpened(tenant ?? "ada")), Tagged(new AccountAdded(1 * scale)), Tagged(new AccountAdded(2 * scale)), Tagged(new AccountAdded(3 * scale)));
                    session.Events.StartStream<WriteAccount>("acct-2", new AccountOpened("two"), new AccountAdded(5));
                    session.Events.StartStream<WriteAccount>("acct-one", new AccountOpened("single"));
                    session.Events.StartStream<WriteAccount>("acct-old", new AccountOpened("old"), new AccountAdded(9));

                    if (tenant == Acme)
                    {
                        session.Events.StartStream<WriteAccount>("acct-solo", new AccountOpened("solo"), new AccountAdded(4));
                    }

                    await session.SaveChangesAsync();

                    session.Events.ArchiveStream("acct-old");
                    await session.SaveChangesAsync();

                    IEvent Tagged(object data) => session.Events.BuildEvent(data).WithTag(new WriteTag("t-" + (tenant ?? "none")));
                }
            }
        }

        Release(file.FilePath);

        return file;
    }

    /// <summary>
    /// Releases the pooled connections of the files' own connection string, and only those: clearing every pool of the process is not done in a test, because it would close the pooled connections of
    /// other tests in the middle of their proofs.
    /// </summary>
    /// <param name="paths">The files' paths.</param>
    public static void Release(params string[] paths)
    {
        foreach (string path in paths)
        {
            using SqliteConnection connection = new("Data Source=" + path);
            SqliteConnection.ClearPool(connection);
        }
    }

    /// <summary>The application's own store over the file, to append more events or to read what Fisher stored. Dispose it before the file is handed to a host.</summary>
    /// <param name="mode">The configuration; this file's own when <see langword="null" />.</param>
    public DocumentStore App(Mode? mode = null) => DocumentStore.For(o => Configure(o, FilePath, mode ?? Kind));

    /// <summary>Appends <paramref name="amounts" /> to a string stream, through the application's own store.</summary>
    public async Task AppendAsync(string streamKey, string? tenant, params int[] amounts)
    {
        await using DocumentStore store = App();
        await using IDocumentSession session = store.LightweightSession(tenant);
        session.Events.Append(streamKey, [.. amounts.Select(static x => (object) new AccountAdded(x))]);
        await session.SaveChangesAsync();
        await store.DisposeAsync();
        Release(FilePath);
    }

    /// <summary>Appends <paramref name="amounts" /> to a GUID stream, through the application's own store.</summary>
    public async Task AppendAsync(Guid streamId, params int[] amounts)
    {
        await using DocumentStore store = App();
        await using IDocumentSession session = store.LightweightSession();
        session.Events.Append(streamId, [.. amounts.Select(static x => (object) new TallyAdded(x))]);
        await session.SaveChangesAsync();
        await store.DisposeAsync();
        Release(FilePath);
    }

    /// <summary>One value of the file, read on a connection of the test's own.</summary>
    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;

        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        object? result = await command.ExecuteScalarAsync();

        return result is null or DBNull ? default : (T) Convert.ChangeType(result, typeof(T), CultureInfo.InvariantCulture);
    }

    /// <summary>The versions of a string stream's events, in order, with each one's type name.</summary>
    public async Task<List<(long Version, string Type)>> EventsAsync(string streamKey, string tenant = "*DEFAULT*")
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = Mode.Tenanted == Kind
            ? "select version, type from fi_events where stream_id = $id and tenant_id = $tenant order by version"
            : "select version, type from fi_events where stream_id = $id order by version";
        command.Parameters.AddWithValue("$id", streamKey);
        command.Parameters.AddWithValue("$tenant", tenant);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        List<(long, string)> rows = [];

        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return rows;
    }

    /// <summary>The versions of a GUID stream's events, in order, with each one's type name.</summary>
    public async Task<List<(long Version, string Type)>> EventsAsync(Guid streamId)
    {
        await using SqliteConnection connection = new("Data Source=" + FilePath + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select version, type from fi_events where stream_id = $id order by version";
        command.Parameters.AddWithValue("$id", streamId.ToString());
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        List<(long, string)> rows = [];

        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return rows;
    }

    public async ValueTask DisposeAsync()
    {
        Release(FilePath);

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A connection the pool has not yet let go of: the temp folder is left for the machine's own clean-up.
        }
        catch (UnauthorizedAccessException)
        {
        }

        await ValueTask.CompletedTask;
    }
}
