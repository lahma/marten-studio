using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Services;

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
    /// <c>QueryTimeout</c>, and a library built without <c>dbstat</c> answers with that sentence instead. A read authorized like a write (AGENTS.md hard rule 5): it needs
    /// <c>BrowseDatabase</c> and the write policy with it, and is audited whether it completes, fails or is refused. Never throws but for cancellation.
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
    private readonly ILogger<SqliteStorageReader> logger;
    private readonly StudioCapabilityGuard capabilities;
    private readonly DatabaseAccess access;
    private readonly StudioActionLog audit;
    private readonly IDatabaseSettings settings;
    private readonly TimeProvider timeProvider;

    public SqliteStorageReader(
        StudioSourceResolver resolver,
        ILogger<SqliteStorageReader> logger,
        StudioCapabilityGuard capabilities,
        DatabaseAccess access,
        StudioActionLog audit,
        IDatabaseSettings settings,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(settings);

        this.resolver = resolver;
        this.logger = logger;
        this.capabilities = capabilities;
        this.access = access;
        this.audit = audit;
        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SqliteStorageRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        (SqliteDatabase? database, string? refusal) = await SqlitePageSource.ResolveAsync(resolver, scope, SqliteOptionWords.StorageNotAuthorized(settings.OptionsTypeName, settings.Text.ScopePolicyName), cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return SqliteStorageRead.Refused(refusal ?? SqliteWords.ReadsOnlyItsOwnDatabases, timeProvider.GetUtcNow());
        }

        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            SqliteStorageFacts facts = await runner.RunAsync(database, SqlitePageQueries.ReadStorageFacts, cancellationToken).ConfigureAwait(false);

            // The files are measured at the path SQLite itself reports for main (an absolute one, with a URI's escapes decoded), never at the host's Data Source resolved against this
            // process's directory; a memory database reports none. The file system answers, and no byte is read.
            long? file = SqlitePageSource.FileSize(facts.FilePath, database.IsInMemory, string.Empty);
            long? wal = SqlitePageSource.FileSize(facts.FilePath, database.IsInMemory, "-wal");
            long? shm = SqlitePageSource.FileSize(facts.FilePath, database.IsInMemory, "-shm");

            return new SqliteStorageRead(null, database.FilePath, database.IsInMemory, file, wal, shm, facts, null, timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Debug(exception, "storage page", database);

            return new SqliteStorageRead(
                null, database.FilePath, database.IsInMemory, null, null, null, null, SqliteWords.OverviewUnreadable(StudioHostFailure.Words(exception, SqliteText.Instance)), timeProvider.GetUtcNow());
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The order is <c>QueryService</c>'s for <c>RunSql</c> (hard rule 5): the capability first, before anybody is asked who is asking; then the source policy and the write policy, asked one at
    /// a time so the audit entry names the one that said no; then the scope resolved with the capability named; and only then the database. Every outcome is audited under
    /// <c>BrowseDatabase</c>: the entry names the database that was read, so the Activity screen shows it only to a visitor who may read the same.
    /// </remarks>
    public async Task<SqliteTableSizesRead> MeasureTablesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // 1 to 3. The capability, the source policy, the write policy and the scope resolved with the capability named: the kit's own gate for a read authorized like BrowseDatabase, so
        // the two cannot drift. It audits every refusal itself (the capability's, each policy's, a source that is not there); this reader only says them in the module's words.
        DatabaseBrowseGrant grant = await access.RequireBrowseAsync(scope, SqliteWords.MeasureAction, Target, cancellationToken).ConfigureAwait(false);

        if (grant.Resolved is not { } resolved)
        {
            return Refused(RefusalSentence(grant));
        }

        string target = Target(resolved.Scope);

        if (resolved.Target is not SqliteDatabase database)
        {
            audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Refused, SqliteWords.ReadsOnlyItsOwnDatabases, StudioCapability.BrowseDatabase, resolved.Scope);
            return Refused(SqliteWords.ReadsOnlyItsOwnDatabases);
        }

        // 4. The measurement, audited on failure as on success.
        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);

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

            if (tables is null)
            {
                audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Failed, SqliteWords.NoDbstat, StudioCapability.BrowseDatabase, resolved.Scope);
                return new SqliteTableSizesRead(null, null, SqliteWords.NoDbstat, timeProvider.GetUtcNow());
            }

            audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Succeeded, SqliteWords.MeasuredTables(tables.Count), StudioCapability.BrowseDatabase, resolved.Scope);
            return new SqliteTableSizesRead(null, tables, null, timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The visitor left mid-measurement and part of the file has been read: audited like any other outcome (hard rule 5), then rethrown for the page to ignore. The text is the
            // consoles' own literal.
            audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Failed, "cancelled", StudioCapability.BrowseDatabase, resolved.Scope);
            throw;
        }
        catch (StudioSourceTimeoutException exception)
        {
            Debug(exception, "table sizes", database);

            string sentence = SqliteWords.MeasurementStopped(SqliteReadConnection.Seconds(settings.QueryTimeout), settings.OptionsTypeName);
            audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Failed, sentence, StudioCapability.BrowseDatabase, resolved.Scope);

            return new SqliteTableSizesRead(null, null, sentence, timeProvider.GetUtcNow());
        }
        catch (Exception exception)
        {
            Debug(exception, "table sizes", database);

            string sentence = SqliteWords.OverviewUnreadable(StudioHostFailure.Words(exception, SqliteText.Instance));
            audit.Record(SqliteWords.MeasureAction, target, StudioActionOutcome.Failed, sentence, StudioCapability.BrowseDatabase, resolved.Scope);

            return new SqliteTableSizesRead(null, null, sentence, timeProvider.GetUtcNow());
        }
    }

    /// <summary>What a measurement's entry names as its target: the database of its scope.</summary>
    private static string Target(StudioScope scope) => StudioLogValue.Cap(scope.DatabaseId) ?? string.Empty;

    private SqliteTableSizesRead Refused(string sentence) => new(sentence, null, null, timeProvider.GetUtcNow());

    /// <summary>What the page says of a grant the kit's gate refused, in the module's words.</summary>
    private string RefusalSentence(DatabaseBrowseGrant grant) => grant.Refusal switch
    {
        DatabaseRefusal.ReadOnly => SqliteWords.MeasureReadOnly(settings.ReadOnlyOption(), capabilities.EveryCapabilityOff),
        DatabaseRefusal.CapabilityOff => SqliteWords.MeasureCapabilityOff(settings.CapabilityOption(StudioCapability.BrowseDatabase)),
        DatabaseRefusal.StorePolicy => SqliteOptionWords.StorageNotAuthorized(settings.OptionsTypeName, settings.Text.ScopePolicyName),
        DatabaseRefusal.WritePolicy => SqliteOptionWords.MeasureNotAuthorized(settings.OptionsTypeName),
        _ => grant.Reason ?? SqliteWords.ReadsOnlyItsOwnDatabases,
    };

    private void Debug(Exception exception, string what, SqliteDatabase database)
    {
        // The sentence is the module's words; SQLite's own are withheld (they can name a path no gate has masked), and the line says only which database (its registered name).
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not read the SQLite {What} of database {DatabaseId}", what, database.Identity);
        }
    }
}
