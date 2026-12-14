using DataStudio.Database.Services;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>The Connection page's read, as a test names it: what the page draws is what the test hands it.</summary>
internal sealed class FakeConnectionReader(SqliteConnectionRead read) : ISqliteConnectionReader
{
    public int Reads { get; private set; }

    /// <summary>When set, a read waits for it: the page stays in its loading state until a test completes it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<SqliteConnectionRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Reads++;

        if (Gate is not null)
        {
            await Gate.Task;
        }

        return read;
    }
}

/// <summary>The Storage page's reads, as a test names them. A measurement waits for <see cref="Release" /> when <c>holdMeasurement</c> is set, so a test can click while one runs.</summary>
internal sealed class FakeStorageReader(SqliteStorageRead read, SqliteTableSizesRead sizes, bool holdMeasurement = false) : ISqliteStorageReader
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Reads { get; private set; }

    public int Measurements { get; private set; }

    public void Release() => gate.TrySetResult();

    /// <summary>When set, a read waits for it: the page stays in its loading state until a test completes it.</summary>
    public TaskCompletionSource? ReadGate { get; set; }

    public async Task<SqliteStorageRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Reads++;

        if (ReadGate is not null)
        {
            await ReadGate.Task.WaitAsync(cancellationToken);
        }

        return read;
    }

    public async Task<SqliteTableSizesRead> MeasureTablesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Measurements++;

        if (holdMeasurement)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        return sizes;
    }
}

/// <summary>Facts a page draws, with the values a test does not care about filled in.</summary>
internal static class PageFacts
{
    public static SqliteConnectionFacts Connection(string version = "3.50.4", string journal = "wal", IReadOnlyList<string>? options = null) =>
        new(4096, "none", "UTF-8", 7, 11, journal, version, "2025-07-30 abc", options ?? ["ENABLE_FTS5", "THREADSAFE=1"]);

    public static SqliteConnectionRead ConnectionRead(
        SqliteConnectionFacts? facts = null,
        SqliteConnectionDescription? description = null,
        string? native = "e_sqlite3",
        params SqliteNotice[] notices) =>
        new(null, "db", description, facts ?? Connection(), null, native, notices, DateTimeOffset.UnixEpoch);

    public static SqliteConnectionDescription Description(string connectionString) =>
        SqliteConnectionDescription.Describe(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString));

    public static SqliteStorageRead StorageRead(SqliteStorageFacts? facts = null, bool inMemory = false) =>
        new(null, inMemory ? "cache" : "C:/data/app.db", inMemory, inMemory ? null : 409_600, inMemory ? null : 8_192, inMemory ? null : 32_768,
            facts ?? new SqliteStorageFacts(4096, 100, 25, "none", "3.50.4", HasDbstat: true), null, DateTimeOffset.UnixEpoch);
}
