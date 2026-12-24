using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>What the Connection page shows of a database, or why there is nothing to show.</summary>
/// <param name="Refusal">The sentence for a scope the policy refused or a source that is not there, or <see langword="null" />.</param>
/// <param name="Name">The database's name in the studio.</param>
/// <param name="Description">The application's connection string, keyword by keyword, or <see langword="null" /> when it could not be read.</param>
/// <param name="Facts">What the database and the library said of themselves, when they were read.</param>
/// <param name="Failure">Why the database could not be read, in a sentence for the page.</param>
/// <param name="NativeLibrary">The native library's name, when SQLitePCLRaw says it.</param>
/// <param name="Notices">The notices above the sections.</param>
/// <param name="MeasuredAt">When the page was read.</param>
internal sealed record SqliteConnectionRead(
    string? Refusal,
    string Name,
    SqliteConnectionDescription? Description,
    SqliteConnectionFacts? Facts,
    string? Failure,
    string? NativeLibrary,
    IReadOnlyList<SqliteNotice> Notices,
    DateTimeOffset MeasuredAt)
{
    /// <summary>A read of nothing: the scope was refused or the source is not there.</summary>
    public static SqliteConnectionRead Refused(string reason, DateTimeOffset at) => new(reason, string.Empty, null, null, null, null, [], at);
}

/// <summary>Reads how the application connects to the database behind a scope, for the Connection page.</summary>
internal interface ISqliteConnectionReader
{
    /// <summary>
    /// The Connection page of <paramref name="scope" />'s database, behind the scope policy alone: it reads no row of the host's own tables, so no capability is asked and nothing is audited.
    /// Never throws but for cancellation.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<SqliteConnectionRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ISqliteConnectionReader" />: the connection string described by the pure <see cref="SqliteConnectionDescription" />, and the file's own settings and the library's through the
/// module's guarded connection (<see cref="SqliteStatementRunner" />, D52) under <c>QueryTimeout</c>. Scoped, like every data service; a failure is a sentence on the page and a Debug line.
/// </summary>
internal sealed class SqliteConnectionReader : ISqliteConnectionReader
{
    private readonly StudioSourceResolver resolver;
    private readonly IDatabaseSettings settings;
    private readonly ILogger<SqliteConnectionReader> logger;
    private readonly TimeProvider timeProvider;

    public SqliteConnectionReader(
        StudioSourceResolver resolver,
        IDatabaseSettings settings,
        ILogger<SqliteConnectionReader> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        this.resolver = resolver;
        this.settings = settings;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SqliteConnectionRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        (SqliteDatabase? database, string? refusal) = await SqlitePageSource.ResolveAsync(resolver, scope, SqliteOptionWords.ConnectionNotAuthorized(settings.OptionsTypeName, settings.Text.ScopePolicyName), cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return SqliteConnectionRead.Refused(refusal ?? SqliteWords.ReadsOnlyItsOwnDatabases, timeProvider.GetUtcNow());
        }

        SqliteConnectionDescription? description = null;

        try
        {
            description = SqliteConnectionDescription.Describe(database.ParseSettings());
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            // The host's string is not one SQLite's provider reads (a bad key, or a value of the wrong type such as Pooling=maybe); the page says so and the read below fails the same way, with
            // its own sentence. Nothing of the string is said.
        }

        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            SqliteConnectionFacts facts = await runner.RunAsync(database, SqlitePageQueries.ReadConnectionFacts, cancellationToken).ConfigureAwait(false);

            return new SqliteConnectionRead(
                null,
                database.Identity,
                description,
                facts,
                null,
                SqliteLibrary.NativeLibraryName(),
                Notices(facts.SqliteVersion, description),
                timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read the SQLite connection page of database {DatabaseId}", database.Identity);
            }

            return new SqliteConnectionRead(
                null,
                database.Identity,
                description,
                null,
                SqliteWords.OverviewUnreadable(StudioHostFailure.Words(exception, SqliteText.Instance)),
                null,
                Notices(null, description),
                timeProvider.GetUtcNow());
        }
    }

    private IReadOnlyList<SqliteNotice> Notices(string? version, SqliteConnectionDescription? description) =>
        SqliteConnectionNotices.For(version, description?.SharedMemory ?? false, SqliteReadConnection.Seconds(settings.QueryTimeout));
}
