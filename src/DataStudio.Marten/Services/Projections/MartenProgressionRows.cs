using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using Marten;

namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// Binds the kit's <see cref="ProgressionRowClassifier" /> to a Marten store: the daemon's own shard list (<c>ProjectionOptions.AllShards()</c>), whether the store partitions events by tenant, and
/// the subscriptions that list holds and <c>Projections()</c> does not. The classification itself - which projection, subscription or member a row belongs to, and why nothing advances one that
/// is not - is the kit's.
/// </summary>
internal static class MartenProgressionRows
{
    /// <summary>
    /// The classifier for <paramref name="store" />'s configuration: <c>AllShards()</c>, the registered projections and
    /// their composites' members.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="projections">The projections the screen lists, with each composite's members.</param>
    public static ProgressionRowClassifier For(IDocumentStore store, IReadOnlyList<ProjectionInfo> projections)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(projections);

        bool partitioned;
        try
        {
            partitioned = store.Options.Events.UseTenantPartitionedEvents;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            partitioned = false;
        }

        return ProgressionRowClassifier.From(projections, AsyncShardsOf(store), partitioned, ProjectionDataService.IsBookkeepingRow);
    }

    /// <summary>
    /// Every async shard <c>ProjectionOptions.AllShards()</c> lists, with whether it gates its side effects behind a prior
    /// version - none for an options object of another shape, whose projections the screen's own list already carries.
    /// </summary>
    internal static IReadOnlyList<(ShardName Name, bool GatesSideEffects)> AsyncShardsOf(IDocumentStore store)
    {
        try
        {
            if (store.Options is StoreOptions concrete)
            {
                return [.. concrete.Projections.AllShards().Select(static x => (x.Name, x.Options.GateSideEffectsBehindPriorVersion))];
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A store whose shard list cannot be read is classified by its projection list alone.
        }

        return [];
    }

    /// <summary>
    /// The subscriptions <c>ProjectionOptions.AllShards()</c> runs that <c>Projections()</c> does not list - each one
    /// registered with <c>Events.Subscribe(...)</c> - as rows of the projections screen: async, one row per subscription,
    /// with its shards.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="listed">The names <c>Projections()</c> already lists, and every composite member's.</param>
    internal static IReadOnlyList<ProjectionInfo> SubscriptionsOf(IDocumentStore store, IReadOnlyCollection<string> listed)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(listed);

        HashSet<string> known = new(listed, StringComparer.OrdinalIgnoreCase);

        try
        {
            if (store.Options is not StoreOptions concrete)
            {
                return [];
            }

            return
            [
                .. concrete.Projections.AllShards()
                    .Where(x => !known.Contains(x.Name.Name))
                    .GroupBy(static x => x.Name.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(static group =>
                    {
                        var first = group.First();
                        ISubscriptionSource? source = first.Factory as ISubscriptionSource;

                        return new ProjectionInfo(
                            group.Key,
                            ProjectionLifecycle.Async,
                            source?.Type.ToString() ?? "Subscription",
                            first.Name.Version,
                            EventFlowBuilder.ClrName(source?.ImplementationType ?? first.Factory.GetType()),
                            [.. group.Select(static x => x.Name.Identity).Distinct(StringComparer.OrdinalIgnoreCase)])
                        {
                            IsSubscription = true,
                        };
                    }),
            ];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }
}
