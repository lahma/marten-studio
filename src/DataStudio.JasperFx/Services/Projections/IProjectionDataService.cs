using DataStudio.Database.Services;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>
/// What a call that needs the daemon throws when the daemon is not running in this process: the dead letters' rewind.
/// </summary>
/// <remarks>
/// Distinct from a capability refusal and from an authorization refusal, because it is neither: the
/// visitor may well be allowed to do this, and the option may well be on. There is simply nothing here
/// to ask. The page disables the control for the same reason, but the service refuses regardless of
/// what was rendered (AGENTS.md hard rule 5).
/// </remarks>
internal sealed class StudioDaemonNotHostedException : InvalidOperationException
{
    public StudioDaemonNotHostedException(string explanation) : base(explanation)
    {
    }
}

/// <summary>
/// What the projections screen reads, and what the dead letters' rewind dialog reads about a projection.
/// </summary>
/// <remarks>
/// An interface so a component test can render the page against stated facts rather than a Postgres and
/// a running daemon - which between them are most of what this screen is about, and neither of which
/// belongs in a test about a progress bar.
/// </remarks>
internal interface IProjectionDataService
{
    /// <summary>
    /// The static model, the progress and the daemon card for one scope.
    /// </summary>
    /// <remarks>
    /// Goes through the single-flight snapshot cache, so N circuits polling the same scope cost one
    /// query per interval (plan D10).
    /// </remarks>
    Task<ProjectionsView> GetProjectionsAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same facts reduced to what the Overview's tiles show, with "could not read" as a value rather
    /// than an exception.
    /// </summary>
    Task<ProjectionSummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>What replaying <paramref name="projectionName" /> touches - its shards, its tables and the events up to the mark - for the dead letters' rewind dialog.</summary>
    Task<RebuildScope> DescribeRebuildAsync(StudioScope scope, string projectionName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts watching the in-process daemon's shard-state tracker for this scope, if one is hosted here.
    /// </summary>
    /// <returns>
    /// A lease to dispose when the page goes away. Always returns something, so a caller never has to ask
    /// whether the daemon is hosted before it subscribes.
    /// </returns>
    Task<IDisposable> SubscribeToLiveStateAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// D01's Explain: who could be holding the high-water mark behind its gap - Marten's own gap-liveness questions plus
    /// <c>pg_prepared_xacts</c>, asked once, now.
    /// </summary>
    /// <remarks>
    /// On demand only: it reads <c>pg_locks</c> and <c>pg_stat_activity</c>. Counts and ages need the store policy for the
    /// database as a whole; the sessions themselves need <c>ViewDatabaseActivity</c>. A refusal is a value, not a throw.
    /// </remarks>
    Task<HighWaterExplanation> ExplainHighWaterAsync(StudioScope scope, CancellationToken cancellationToken = default);
}
