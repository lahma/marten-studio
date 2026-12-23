using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Health;

/// <summary>
/// What a SQLite check reads through: the database being swept and the statement runner on its guarded connection (D52), each read bounded by the sweep's statement
/// timeout and leaving nothing open. A database file that does not exist yet is not opened, so looking creates nothing (D54).
/// </summary>
internal sealed class SqliteHealthContext : HealthCheckContextBase
{
    private const string VersionKey = "sqlite.version";
    private const string ForeignKeysKey = "sqlite.foreign-keys";
    private const string TableOwnersKey = "sqlite.table-owners";

    private readonly SqliteStatementRunner runner;

    /// <summary>The context of one check of one sweep.</summary>
    public SqliteHealthContext(
        ResolvedSource source,
        IHealthSettings settings,
        IStudioRuntime studioRuntime,
        IServiceProvider services,
        DateTimeOffset now,
        HealthSweepMemo memo,
        SqliteStatementRunner runner,
        CancellationToken sweepToken)
        : base(source, settings, studioRuntime, services, NoHealthStatements.Instance, now, memo, sweepToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        this.runner = runner;
    }

    /// <summary>The database.</summary>
    /// <exception cref="HealthCheckUnavailableException">The source's database is not one of SQLite's.</exception>
    public SqliteDatabase Database =>
        Target as SqliteDatabase ?? throw new HealthCheckUnavailableException(SqliteWords.ReadsOnlyItsOwnDatabases);

    /// <summary>Runs <paramref name="work" /> on a new guarded connection, which is closed when it returns.</summary>
    /// <param name="work">The statements.</param>
    /// <param name="cancellationToken">Interrupts the running statement.</param>
    /// <exception cref="HealthCheckUnavailableException">The database file does not exist.</exception>
    public Task<T> ReadAsync<T>(Func<SqliteConnection, T> work, CancellationToken cancellationToken)
    {
        SqliteDatabase database = Database;

        if (!database.IsInMemory && !database.IsUri && !database.FileExists)
        {
            throw new HealthCheckUnavailableException("The database file does not exist yet, and looking creates nothing.");
        }

        return runner.RunAsync(database, work, cancellationToken);
    }

    /// <summary>Answers a version in place of the library's, given the library's own: a test's.</summary>
    internal Func<string, string>? LibraryVersionAs { get; init; }

    /// <summary>The library's version, read once a sweep.</summary>
    public Task<string> LibraryVersionAsync() => Shared(
        VersionKey,
        async token =>
        {
            string version = await ReadAsync(SqliteCatalogQueries.ReadVersion, token).ConfigureAwait(false);
            return LibraryVersionAs?.Invoke(version) ?? version;
        });

    /// <summary>Refuses a check that reads the catalog on a library older than the browser's floor.</summary>
    /// <exception cref="HealthCheckUnavailableException">The library is older than <see cref="SqliteCatalogQueries.Floor" />.</exception>
    public async Task RequireCatalogAsync()
    {
        string version = await LibraryVersionAsync().ConfigureAwait(false);

        if (Version.TryParse(version, out Version? library) && library < SqliteCatalogQueries.Floor)
        {
            throw new HealthCheckUnavailableException(SqliteWords.CatalogLibraryTooOld(version, SqliteCatalogQueries.Floor.ToString(3)));
        }
    }

    /// <summary>
    /// Whose each table is, as the module's declarations and classifier say (D27), read afresh once a sweep: from configuration alone, so no connection is opened
    /// and nothing is provisioned.
    /// </summary>
    public Task<SqliteTableOwners> TableOwnersAsync() => Shared(
        TableOwnersKey,
        _ => Task.FromResult(new SqliteTableOwners(Services.GetRequiredService<IDatabaseDeclarationsSource>().ReadUncached(Source))));

    /// <summary>Every declared foreign key with whether an index serves it, read once a sweep by the browser's own judgement.</summary>
    public async Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync()
    {
        await RequireCatalogAsync().ConfigureAwait(false);

        return await Shared<IReadOnlyList<CatalogForeignKey>>(
            ForeignKeysKey,
            async token => await ReadAsync(static connection => SqliteCatalogSource.ForeignKeys(connection), token).ConfigureAwait(false)).ConfigureAwait(false);
    }
}

/// <summary>What a SQLite evaluator is handed besides its facts.</summary>
/// <param name="Now">When the facts were read.</param>
/// <param name="StudioRuntime">The libraries the module's sources run on.</param>
/// <param name="History">The database's samples.</param>
internal sealed record SqliteHealthEvaluation(DateTimeOffset Now, IStudioRuntime StudioRuntime, HealthHistoryView History)
    : HealthEvaluationBase(Now, StudioRuntime, History);

/// <summary>The base of the SQLite module's checks: the framework's, over the module's context and evaluation.</summary>
/// <typeparam name="TFacts">What the gatherer reads and the evaluator judges.</typeparam>
internal abstract class SqliteHealthCheck<TFacts> : HealthCheck<TFacts, SqliteHealthContext, SqliteHealthEvaluation>
    where TFacts : notnull;
