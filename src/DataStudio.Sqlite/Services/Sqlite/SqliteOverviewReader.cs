using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>What the overview shows of a SQLite database: its file, its storage and its objects, or why there is nothing to show.</summary>
/// <param name="DataSource">The file as the host named it, or empty for a database with none.</param>
/// <param name="InMemory">Whether the host named a memory database, which has no file.</param>
/// <param name="FileBytes">The file's size, or <see langword="null" /> when it has none to measure.</param>
/// <param name="WalBytes">The write-ahead log's size (<c>-wal</c> beside the file), or <see langword="null" /> when there is none.</param>
/// <param name="Facts">What the database said of itself, when it was read.</param>
/// <param name="Failure">Why it could not be read, in a sentence for the page.</param>
internal sealed record SqliteOverviewRead(string DataSource, bool InMemory, long? FileBytes, long? WalBytes, SqliteOverviewFacts? Facts, string? Failure);

/// <summary>Reads the database behind a scope for the SQLite module's overview.</summary>
internal interface ISqliteOverviewReader
{
    /// <summary>
    /// The overview of <paramref name="scope" />'s database, behind the scope policy alone: it reads no row of the host's own tables, so no capability is asked
    /// (AGENTS.md hard rule 5: it is not a read authorized like a write). Never throws but for cancellation and a refused scope.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="StudioNotAuthorizedException">The visitor may not have the scope.</exception>
    /// <exception cref="KeyNotFoundException">There is no such source or database.</exception>
    /// <exception cref="StudioStoreUnavailableException">The source will not build.</exception>
    Task<SqliteOverviewRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ISqliteOverviewReader" />: the file's size and its write-ahead log's from the file system (<see cref="FileInfo" />, never a byte of the file) at the path SQLite reports for <c>main</c>, and the rest through
/// the module's guarded connection (<see cref="SqliteStatementRunner" />, D52) under <c>QueryTimeout</c>.
/// </summary>
/// <remarks>
/// Scoped, like every data service: nothing is remembered but the circuit's resolver. A failure is a sentence on the page and a Debug line, never a Warning: the overview is read
/// by whoever opens the page, and a SQLite file that cannot be opened is the application's own configuration answering.
/// </remarks>
internal sealed class SqliteOverviewReader : ISqliteOverviewReader
{
    private readonly StudioSourceResolver resolver;
    private readonly IOptions<SqliteOptions> options;
    private readonly ILogger<SqliteOverviewReader> logger;
    private readonly TimeProvider timeProvider;

    public SqliteOverviewReader(
        StudioSourceResolver resolver,
        IOptions<SqliteOptions> options,
        ILogger<SqliteOverviewReader> logger,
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
    public async Task<SqliteOverviewRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedSource resolved = await resolver.ResolveAsync(scope with { TenantId = null }, null, cancellationToken).ConfigureAwait(false);

        if (resolved.Target is not SqliteDatabase database)
        {
            throw new InvalidOperationException(SqliteWords.ReadsOnlyItsOwnDatabases);
        }

        try
        {
            SqliteStatementRunner runner = new(options.Value.QueryTimeout, timeProvider);
            SqliteOverviewFacts facts = await runner.RunAsync(database, SqliteOverviewQueries.Read, cancellationToken).ConfigureAwait(false);

            // The file SQLite opened, as it reports it: never the host's Data Source resolved against this process's directory.
            long? file = Measure(facts.MainFile, database.IsInMemory, suffix: string.Empty);
            long? wal = Measure(facts.MainFile, database.IsInMemory, suffix: "-wal");

            return new SqliteOverviewRead(database.FilePath, database.IsInMemory, file, wal, facts, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The sentence is the module's words; SQLite's own are withheld (they can name a path no gate has masked), and the line says only which source and database.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read the SQLite overview of source {StoreKey}, database {DatabaseId}", resolved.Source.Key, database.Identity);
            }

            return new SqliteOverviewRead(database.FilePath, database.IsInMemory, null, null, null, SqliteWords.OverviewUnreadable(SqliteHostFailure.Words(exception)));
        }
    }

    /// <summary>The size of the file beside the database's, or <see langword="null" /> when it is not there or there is no file (a memory database reports an empty path). The file system's answer; no byte is read.</summary>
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
