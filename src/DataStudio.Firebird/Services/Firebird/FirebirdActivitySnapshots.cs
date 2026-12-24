using DataStudio.Database.Services.Live;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>Reads the monitoring tables for the monitoring page: what a visitor may see of them is the service's to decide.</summary>
internal interface IFirebirdActivitySnapshots
{
    /// <summary>The latest snapshot of a database, read now when the one in hand is too old.</summary>
    /// <param name="sourceKey">The source's key.</param>
    /// <param name="database">The database.</param>
    /// <param name="cancellationToken">Cancels this caller's wait.</param>
    Task<FirebirdActivitySnapshot> GetAsync(string sourceKey, FirebirdDatabase database, CancellationToken cancellationToken);

    /// <summary>The plan the engine keeps of one running statement (<see cref="FirebirdActivityQueries.PlanAsync" />).</summary>
    /// <param name="database">The database.</param>
    /// <param name="statementId">The statement.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdRunningPlan?> PlanAsync(FirebirdDatabase database, long statementId, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IFirebirdActivitySnapshots" /> through the module's reader (D58): one snapshot of a database serves every circuit for a little under five seconds, so however many pages
/// are open and however often they are refreshed, the server's monitoring tables are read at most once in that time.
/// </summary>
/// <remarks>
/// It is read with the source's own login and under no visitor's identity, and is only handed out past the service's gates.
/// </remarks>
internal sealed class FirebirdActivitySnapshots : IFirebirdActivitySnapshots
{
    /// <summary>
    /// How long a snapshot is served before another is read: a little less than <see cref="RefreshFloor" />, so that a tick of the page's is never answered with
    /// what is on the screen already.
    /// </summary>
    internal static readonly TimeSpan LifeTime = TimeSpan.FromSeconds(4);

    /// <summary>The least time between two of the page's own refreshes.</summary>
    internal static readonly TimeSpan RefreshFloor = TimeSpan.FromSeconds(5);

    private readonly FirebirdReader reader;
    private readonly TimeProvider timeProvider;
    private readonly StudioSnapshotCache cache;

    public FirebirdActivitySnapshots(FirebirdReader reader, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        this.reader = reader;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        cache = new StudioSnapshotCache(this.timeProvider, LifeTime);
    }

    /// <inheritdoc />
    public Task<FirebirdActivitySnapshot> GetAsync(string sourceKey, FirebirdDatabase database, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceKey);
        ArgumentNullException.ThrowIfNull(database);

        return cache.GetAsync(
            sourceKey + "\u001f" + database.Identity,
            token => reader.ReadAsync(database, (session, read) => FirebirdActivityQueries.ReadAsync(session, timeProvider.GetUtcNow(), read), token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<FirebirdRunningPlan?> PlanAsync(FirebirdDatabase database, long statementId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        return reader.ReadAsync(database, (session, read) => FirebirdActivityQueries.PlanAsync(session, statementId, read), cancellationToken);
    }
}
