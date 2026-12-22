using Fisher;
using Fisher.Storage;

using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What a Fisher store was <em>configured</em> to project, read from its options and nothing else (no file, no session, no daemon): the projections and subscriptions, their shards, the tables a
/// rebuild would rewrite, and which rows of the progression table are bookkeeping rather than shards.
/// </summary>
/// <remarks>
/// Memory only. The configured shards come from <c>Options.Projections</c> (<c>All</c> and <c>AllShards()</c>), which Fisher builds from what the host registered; a store whose list cannot be read
/// is drawn with what could be, and never fails the page.
/// </remarks>
internal static class FisherProjectionModel
{
    /// <summary>The progression row that holds the database's high-water mark: bookkeeping, never a shard.</summary>
    internal const string HighWaterMarkRowName = FisherProgressionQueries.HighWaterMarkName;

    /// <summary>The prefix of a per-tenant high-water row, which no Fisher store writes but whose name the daemon's shared types reserve.</summary>
    private const string TenantHighWaterPrefix = HighWaterMarkRowName + ":";

    /// <summary>Every projection the store registers, then every subscription only the daemon's shard list names, by name.</summary>
    /// <param name="store">The store.</param>
    internal static List<ProjectionInfo> RegisteredProjectionsOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        List<ProjectionInfo> projections = [];

        try
        {
            foreach (ISubscriptionSource source in store.Options.Projections.All.OfType<ISubscriptionSource>())
            {
                projections.Add(new ProjectionInfo(
                    source.Name,
                    source.Lifecycle,
                    source.Type.ToString(),
                    source.Version,
                    source.ImplementationType is { } type ? EventFlowBuilder.ClrName(type) : "(unknown)",
                    [.. ShardIdentities(source)])
                {
                    MemberShardNames = CompositeMemberIdentities(source),
                });
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A store whose projection list will not enumerate is drawn with what it has: the shards below still name its subscriptions.
        }

        HashSet<string> listed = new(projections.Select(static x => x.Name), StringComparer.OrdinalIgnoreCase);

        // A composite's members record rows of their own, and a subscription of the same name is not one of them.
        foreach (string member in projections.SelectMany(static x => x.MemberShardNames))
        {
            if (ShardName.TryParse(member, out ShardName? parsed) && parsed is not null)
            {
                listed.Add(parsed.Name);
            }
        }

        projections.AddRange(SubscriptionsOf(store, listed));
        projections.Sort(static (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));

        return projections;
    }

    /// <summary>
    /// A composite projection's members by the shard identity each records its progress under (<c>{Member}:All</c>): rows the composite's own shard list does not name, advanced in the composite's
    /// own batch. Empty for every other projection, and for a composite that will not enumerate its members.
    /// </summary>
    /// <param name="source">The projection.</param>
    internal static IReadOnlyList<string> CompositeMemberIdentities(ISubscriptionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is not JasperFx.Events.Projections.Composite.CompositeProjection<IDocumentSession, IQuerySession> composite)
        {
            return [];
        }

        try
        {
            return
            [
                .. composite.AllProjections()
                    .Select(static member => ShardName.Compose(member.Name, version: member.Version).Identity)
                    .Distinct(StringComparer.OrdinalIgnoreCase),
            ];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>The projection or subscription named <paramref name="projectionName" />, or <see langword="null" /> when the store registers none of that name.</summary>
    /// <param name="store">The store.</param>
    /// <param name="projectionName">The name.</param>
    internal static ISubscriptionSource? FindSource(IDocumentStore store, string projectionName)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return store.Options.Projections.All.OfType<ISubscriptionSource>()
                .FirstOrDefault(x => string.Equals(x.Name, projectionName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The shards the daemon runs, with whether each gates its side effects behind a prior version.</summary>
    /// <param name="store">The store.</param>
    internal static IReadOnlyList<(ShardName Name, bool GatesSideEffects)> AsyncShardsOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return [.. store.Options.Projections.AllShards().Select(static x => (x.Name, x.Options.GateSideEffectsBehindPriorVersion))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>Every shard identity of <paramref name="source" />; a source that will not list them is one row named after it.</summary>
    /// <param name="source">The projection or subscription.</param>
    internal static IEnumerable<string> ShardIdentities(ISubscriptionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        ShardName[] shards;

        try
        {
            shards = source.ShardNames();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [source.Name + ":All"];
        }

        return shards.Length == 0 ? [source.Name + ":All"] : shards.Select(static x => x.Identity);
    }

    /// <summary>
    /// The tables a rebuild would rewrite: the document tables of the types the projection publishes, by the real name the store declares. A subscription, or a projection that will not describe
    /// itself, lists none (it still rebuilds; the dialog just cannot name tables).
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="source">The projection.</param>
    /// <param name="isVisible">The host's filter of document types, which hides a type's table too.</param>
    internal static IReadOnlyList<string> TablesFor(IDocumentStore store, ISubscriptionSource source, Func<Type, bool>? isVisible)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(source);

        HashSet<Type> published = [.. PublishedTypesOf(source)];

        if (published.Count == 0)
        {
            return [];
        }

        FisherSchema schema = FisherSchema.From(FisherSchema.Declare(store), store.Options.DatabaseSchemaName, conjoinedEvents: false, new Dictionary<string, IReadOnlyList<string>>());

        List<string> tables = [];

        foreach (DocumentMapping mapping in store.Options.Schema.AllMappings())
        {
            if (published.Contains(mapping.DocumentType) && isVisible?.Invoke(mapping.DocumentType) != false)
            {
                tables.Add(schema.Document(mapping.Alias).Name);
            }
        }

        tables.Sort(StringComparer.OrdinalIgnoreCase);
        return tables;
    }

    /// <summary>The document types a projection writes: none for a subscription, and none for a projection that will not describe itself.</summary>
    /// <param name="source">The projection.</param>
    internal static IReadOnlyList<Type> PublishedTypesOf(ISubscriptionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is not IProjectionSource<IDocumentSession, IQuerySession> projection)
        {
            return [];
        }

        try
        {
            return [.. projection.PublishedTypes().Distinct()];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>
    /// What the store's configuration says each row of the progression table is: the kit's classifier over the projections and the daemon's shards. Fisher numbers its events store-wide and keeps no
    /// row per tenant, so a name that carries a tenant is never a shard of one: it is an orphan of the tenant kind.
    /// </summary>
    /// <param name="projections">What the store registers.</param>
    /// <param name="asyncShards">The shards the daemon runs, with whether each gates its side effects behind a prior version.</param>
    internal static ProgressionRowClassifier ClassifierFor(IReadOnlyList<ProjectionInfo> projections, IReadOnlyList<(ShardName Name, bool GatesSideEffects)> asyncShards) =>
        ProgressionRowClassifier.From(projections, asyncShards, false, IsBookkeepingRow);

    /// <summary>
    /// Whether removing this orphan would reach a projection this store registers. Fisher's removal of a row also deletes the parked identities and the slice-index rows of the projection name and
    /// version the row's name parses to - across every tenant, and the whole slice index - so a row that names a registered projection at its registered version (a tenant's row of a registered
    /// shard, a shard the projection does not run, a projection that is not async) would empty what that projection's running shards read. A row of another version of it is the old version's alone.
    /// </summary>
    /// <param name="row">What the classifier answered.</param>
    internal static bool RemovalReachesALiveProjection(ProgressionRowClass row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.Kind == ProgressionRowKind.Orphan && row.Projection is not null && row.Reason != OrphanReason.OtherVersion;
    }

    /// <summary>
    /// Whether a row of the progression table is the store's own bookkeeping rather than a shard: every real shard identity has a colon (<c>Name:ShardKey</c>), so a name without one is not a
    /// shard, whatever the daemon decides to keep there next.
    /// </summary>
    /// <param name="progressionName">The row's <c>name</c>.</param>
    internal static bool IsBookkeepingRow(string progressionName) =>
        string.IsNullOrWhiteSpace(progressionName)
        || !progressionName.Contains(':', StringComparison.Ordinal)
        || progressionName.StartsWith(TenantHighWaterPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The projection a shard identity belongs to, by its name: the part before the first colon.</summary>
    /// <param name="shardName">The identity.</param>
    internal static string ProjectionNameOf(string shardName)
    {
        ArgumentNullException.ThrowIfNull(shardName);

        int separator = shardName.IndexOf(':', StringComparison.Ordinal);
        return separator > 0 ? shardName[..separator] : shardName;
    }

    private static IReadOnlyList<ProjectionInfo> SubscriptionsOf(IDocumentStore store, HashSet<string> known)
    {
        try
        {
            return
            [
                .. store.Options.Projections.AllShards()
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
