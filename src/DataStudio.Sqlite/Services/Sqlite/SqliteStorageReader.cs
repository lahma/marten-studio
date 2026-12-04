using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>What the Storage page shows of a database without measuring any table: its files and its pages.</summary>
/// <param name="Refusal">The sentence for a scope the policy refused or a source that is not there, or <see langword="null" />.</param>
/// <param name="DataSource">The file as the host named it, or empty for a database with none. Shown only: the sizes are measured at the path SQLite reports.</param>
/// <param name="InMemory">Whether the host named a memory database, which has no file.</param>
/// <param name="FileBytes">The database file's size, or <see langword="null" /> when it has none to measure.</param>
/// <param name="WalBytes">The <c>-wal</c> file's size, or <see langword="null" /> when there is none.</param>
/// <param name="ShmBytes">The <c>-shm</c> file's size, or <see langword="null" /> when there is none.</param>
/// <param name="Facts">What the database said of its pages, when it was read.</param>
/// <param name="Failure">Why it could not be read, in a sentence for the page.</param>
/// <param name="MeasuredAt">When the page was read.</param>
internal sealed record SqliteStorageRead(
    string? Refusal,
    string DataSource,
    bool InMemory,
    long? FileBytes,
    long? WalBytes,
    long? ShmBytes,
    SqliteStorageFacts? Facts,
    string? Failure,
    DateTimeOffset MeasuredAt)
{
    /// <summary>A read of nothing: the scope was refused or the source is not there.</summary>
    public static SqliteStorageRead Refused(string reason, DateTimeOffset at) => new(reason, string.Empty, false, null, null, null, null, null, at);
}

/// <summary>What measuring the tables answered: every table with its size, or why it could not.</summary>
/// <param name="Refusal">The sentence for a scope the policy refused or a source that is not there, or <see langword="null" />.</param>
/// <param name="Tables">The tables, largest first, or <see langword="null" /> when the measurement did not complete.</param>
/// <param name="Failure">Why it did not complete, in a sentence for the page.</param>
/// <param name="MeasuredAt">When it was measured.</param>
internal sealed record SqliteTableSizesRead(string? Refusal, IReadOnlyList<SqliteTableSize>? Tables, string? Failure, DateTimeOffset MeasuredAt);

/// <summary>Reads the Storage page of the database behind a scope.</summary>
internal interface ISqliteStorageReader
{
    /// <summary>
    /// The files and pages of <paramref name="scope" />'s database, behind the scope policy alone (no capability, nothing audited). Reads no table: it is what a refresh repeats. Never throws but for
    /// cancellation.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<SqliteStorageRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// The size of every table of <paramref name="scope" />'s database, measured with the <c>dbstat</c> table, which reads every page of the file: it runs only when a visitor asks, inside
    /// <c>QueryTimeout</c>, and a library built without <c>dbstat</c> answers with that sentence instead. Never throws but for cancellation.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the measurement.</param>
    Task<SqliteTableSizesRead> MeasureTablesAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ISqliteStorageReader" />: the file's sizes from the file system (<see cref="FileInfo" />, never a byte of the file) and the pages through the module's guarded connection
/// (<see cref="SqliteStatementRunner" />, D52) under <c>QueryTimeout</c>. Scoped, like every data service; a failure is a sentence on the page and a Debug line.
/// </summary>
internal sealed class SqliteStorageReader : ISqliteStorageReader
{
    private readonly StudioSourceResolver resolver;
    private readonly IOptions<SqliteOptions> options;
    private readonly ILogger<SqliteStorageReader> logger;
    private readonly TimeProvider timeProvider;

    public SqliteStorageReader(
        StudioSourceResolver resolver,
        IOptions<SqliteOptions> options,
        ILogger<SqliteStorageReader> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        this.resolver = resolver;
        this.options = options;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SqliteStorageRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        (SqliteDatabase? database, string? refusal) = await SqlitePageSource.ResolveAsync(resolver, scope, SqliteWords.StorageNotAuthorized, cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return SqliteStorageRead.Refused(refusal ?? SqliteWords.ReadsOnlyItsOwnDatabases, timeProvider.GetUtcNow());
        }

        try
        {
            SqliteStatementRunner runner = new(options.Value.QueryTimeout, timeProvider);
            SqliteStorageFacts facts = await runner.RunAsync(database, SqlitePageQueries.ReadStorageFacts, cancellationToken).ConfigureAwait(false);

            // The files are measured at the path SQLite itself reports for main (an absolute one, with a URI's escapes decoded), never at the host's Data Source resolved against this
            // process's directory; a memory database reports none. The file system answers, and no byte is read.
            long? file = Measure(facts.FilePath, database.IsInMemory, string.Empty);
            long? wal = Measure(facts.FilePath, database.IsInMemory, "-wal");
            long? shm = Measure(facts.FilePath, database.IsInMemory, "-shm");

            return new SqliteStorageRead(null, database.FilePath, database.IsInMemory, file, wal, shm, facts, null, timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Debug(exception, "storage page", database);

            return new SqliteStorageRead(
                null, database.FilePath, database.IsInMemory, null, null, null, null, SqliteWords.OverviewUnreadable(SqliteHostFailure.Words(exception)), timeProvider.GetUtcNow());
        }
    }

    /// <inheritdoc />
    public async Task<SqliteTableSizesRead> MeasureTablesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        (SqliteDatabase? database, string? refusal) = await SqlitePageSource.ResolveAsync(resolver, scope, SqliteWords.StorageNotAuthorized, cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return new SqliteTableSizesRead(refusal ?? SqliteWords.ReadsOnlyItsOwnDatabases, null, null, timeProvider.GetUtcNow());
        }

        try
        {
            SqliteStatementRunner runner = new(options.Value.QueryTimeout, timeProvider);

            // One call, one connection: the probe and the measurement are the same read, so a library without dbstat is told before any page is read.
            IReadOnlyList<SqliteTableSize>? tables = await runner.RunAsync<IReadOnlyList<SqliteTableSize>?>(
                database,
                static connection =>
                {
                    SqliteStorageFacts facts = SqlitePageQueries.ReadStorageFacts(connection);

                    return facts.HasDbstat
                        ? SqliteTableSizes.Fold(SqlitePageQueries.ReadTableSizes(connection, facts.SqliteVersion))
                        : null;
                },
                cancellationToken).ConfigureAwait(false);

            return tables is null
                ? new SqliteTableSizesRead(null, null, SqliteWords.NoDbstat, timeProvider.GetUtcNow())
                : new SqliteTableSizesRead(null, tables, null, timeProvider.GetUtcNow());
        }
        catch (StudioSourceTimeoutException exception)
        {
            Debug(exception, "table sizes", database);

            return new SqliteTableSizesRead(null, null, SqliteWords.MeasurementStopped(SqliteReadConnection.Seconds(options.Value.QueryTimeout), SqliteText.OptionsName), timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Debug(exception, "table sizes", database);

            return new SqliteTableSizesRead(null, null, SqliteWords.OverviewUnreadable(SqliteHostFailure.Words(exception)), timeProvider.GetUtcNow());
        }
    }

    private void Debug(Exception exception, string what, SqliteDatabase database)
    {
        // The sentence is the module's words; SQLite's own are withheld (they can name a path no gate has masked), and the line says only which database (its registered name).
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not read the SQLite {What} of database {DatabaseId}", what, database.Identity);
        }
    }

    /// <summary>The size of the file beside the database's, or <see langword="null" /> when it is not there or there is no file. The file system's answer; no byte is read.</summary>
    private static long? Measure(string path, bool inMemory, string suffix)
    {
        if (inMemory || path.Length == 0)
        {
            return null;
        }

        try
        {
            FileInfo info = new(path + suffix);
            return info.Exists ? info.Length : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
