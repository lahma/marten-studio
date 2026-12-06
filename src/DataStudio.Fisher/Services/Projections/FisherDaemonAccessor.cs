using Fisher;

using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;

using DataStudio.Database.Services;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What the application's own projection coordinator answers for one file of a store: whether a daemon is hosted in this process and which, and the facts a daemon card draws from it.
/// </summary>
/// <param name="State">Whether a daemon is reachable from this process.</param>
/// <param name="Explanation">Plain words for the card, especially when no daemon is hosted here.</param>
/// <param name="Daemon">The file's daemon, when hosted.</param>
/// <param name="Coordinator">The application's coordinator, when it registered one.</param>
/// <param name="Coordination">Which coordinator runs the daemon: Fisher's own has no leadership loop (<see cref="DaemonCoordination.Explicit" />).</param>
internal sealed record FisherDaemonHosting(
    DaemonHostingState State,
    string Explanation,
    IProjectionDaemon? Daemon,
    IProjectionCoordinator? Coordinator,
    DaemonCoordination Coordination)
{
    /// <summary>Whether a daemon is hosted here, and which.</summary>
    /// <param name="daemon">The daemon, when hosted.</param>
    public bool TryGetDaemon([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IProjectionDaemon? daemon)
    {
        daemon = State == DaemonHostingState.Hosted ? Daemon : null;
        return daemon is not null;
    }
}

/// <summary>
/// The Fisher module's only way to the running daemon: the <c>IProjectionCoordinator</c> the application registered with <c>AddAsyncDaemon()</c>, found in its container and asked for the daemon of
/// one file. Nothing here builds a daemon (D54; hard rule 11's neighbour: a second daemon over one file is two writers contending for one write lock), and the absence of one is a value.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which file.</b> A coordinator answers by database identifier, and Fisher's identifies a file by the identifier of the file's <c>FisherDatabase</c>. The studio asks for it only for a file its
/// tenancy held from the day the store was built (<see cref="FisherFile.FixedDatabase" />): for a dynamic tenancy the coordinator's own answer to a database it has no daemon for is to look for new
/// tenants and start their daemons, which a status page must not cause, so a runtime tenant's file is said to be one the studio does not look for.
/// </para>
/// <para>
/// <b>Every call here is a read of the coordinator or the daemon</b> and each is named in the allow-list of <c>FisherStorageEnsuringCallTests</c> (the daemon types are banned whole); the
/// controls are <see cref="FisherProjectionControl" />'s.
/// </para>
/// </remarks>
internal sealed class FisherDaemonAccessor
{
    private readonly IServiceProvider services;

    /// <param name="services">The container the coordinator is found in.</param>
    public FisherDaemonAccessor(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        this.services = services;
    }

    /// <summary>The daemon of <paramref name="resolved" />'s file, or the reason there is none.</summary>
    /// <param name="resolved">The file the scope resolved to.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public async ValueTask<FisherDaemonHosting> ForScopeAsync(FisherResolvedScope resolved, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        cancellationToken.ThrowIfCancellationRequested();

        if (ModeOf(resolved.Store) == DaemonMode.ExternallyManaged)
        {
            return new FisherDaemonHosting(DaemonHostingState.ExternallyManaged, FisherWords.DaemonExternallyManaged(resolved.StoreKey), null, null, DaemonCoordination.None);
        }

        IProjectionCoordinator? coordinator = FisherStoreRegistry.FindCoordinator(resolved.Registration, services);

        if (coordinator is null)
        {
            return new FisherDaemonHosting(DaemonHostingState.NotHostedInThisProcess, FisherWords.DaemonNoCoordinator(resolved.StoreKey), null, null, DaemonCoordination.None);
        }

        DaemonCoordination coordination = IsFisherCoordinator(coordinator) ? DaemonCoordination.Explicit : DaemonCoordination.Other;

        if (FisherTenancyReader.KindOf(resolved.Store) is not (FisherTenancyKind.Single or FisherTenancyKind.Separate) || resolved.File.FixedDatabase is not { } database)
        {
            return new FisherDaemonHosting(
                DaemonHostingState.NotHostedInThisProcess,
                FisherWords.DaemonNotLookedFor(StudioLogValue.Cap(resolved.File.Identity), resolved.StoreKey),
                null,
                coordinator,
                coordination);
        }

        try
        {
            IProjectionDaemon daemon = await coordinator.DaemonForDatabase(database.Identifier).ConfigureAwait(false);

            return new FisherDaemonHosting(DaemonHostingState.Hosted, FisherWords.DaemonHosted(resolved.StoreKey), daemon, coordinator, coordination);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // The coordinator has no daemon for this file: its host has not started (the daemons exist only once it has), or the file is not one it runs.
            return new FisherDaemonHosting(
                DaemonHostingState.NotHostedInThisProcess,
                FisherWords.DaemonNoneForFile(StudioLogValue.Cap(resolved.File.Identity), resolved.StoreKey),
                null,
                coordinator,
                coordination);
        }
    }

    /// <summary>Whether the coordinator is Fisher's own, which has no leadership loop: it starts an agent when asked and restarts nothing.</summary>
    /// <param name="coordinator">The application's coordinator.</param>
    internal static bool IsFisherCoordinator(IProjectionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        return coordinator.GetType().Name.StartsWith("FisherDaemonHostedService", StringComparison.Ordinal);
    }

    /// <summary>
    /// The mode the application configured for the daemon of <paramref name="store" />, from configuration alone (no coordinator is built, no file is read). Fisher keeps no mode of its own
    /// for <c>AddAsyncDaemon(DaemonMode.Solo)</c>: it registers its coordinator and leaves the settings alone, so the coordinator is the first thing asked; then <c>DaemonSettings.AsyncMode</c>
    /// and <c>Projections.AsyncMode</c>, whichever says more than <see cref="DaemonMode.Disabled" />. Nothing registered and nothing set is <see cref="DaemonMode.Disabled" />.
    /// </summary>
    /// <param name="registration">The store's registration, to find its coordinator.</param>
    /// <param name="store">The store.</param>
    /// <param name="provider">The container.</param>
    internal static DaemonMode ConfiguredModeOf(FisherStoreRegistration registration, IDocumentStore store, IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);

        DaemonMode settings = Read(() => store.Options.DaemonSettings.AsyncMode, DaemonMode.Disabled);

        if (settings == DaemonMode.ExternallyManaged)
        {
            return settings;
        }

        IProjectionCoordinator? coordinator = FisherStoreRegistry.FindCoordinator(registration, provider);

        if (coordinator is not null && IsFisherCoordinator(coordinator))
        {
            return DaemonMode.Solo;
        }

        if (settings != DaemonMode.Disabled)
        {
            return settings;
        }

        return ModeOf(store) ?? DaemonMode.Disabled;
    }

    /// <summary>The configured daemon mode, or <see langword="null" /> where it could not be read.</summary>
    /// <param name="store">The store.</param>
    internal static DaemonMode? ModeOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return store.Options.Projections.AsyncMode;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>One fact off the daemon, treating a throwing default interface member as "unknown".</summary>
    /// <typeparam name="T">The fact's type.</typeparam>
    /// <param name="read">The read.</param>
    /// <param name="fallback">What to say when it throws.</param>
    internal static T Read<T>(Func<T> read, T fallback)
    {
        ArgumentNullException.ThrowIfNull(read);

        try
        {
            return read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return fallback;
        }
    }

    /// <summary>The daemon card of a daemon hosted here: what it reports, never anything it was not asked.</summary>
    /// <param name="daemon">The file's daemon.</param>
    /// <param name="rebuilding">The projections the daemon says it is rebuilding.</param>
    /// <param name="projections">What the store registers, to ask the daemon about each async projection's shards.</param>
    internal static (bool IsRunning, bool HasAnyPaused, DateTimeOffset? LastPolled, List<DaemonAgentInfo> Agents) CardOf(IProjectionDaemon daemon, out List<string> rebuilding, IEnumerable<ProjectionInfo> projections)
    {
        ArgumentNullException.ThrowIfNull(daemon);
        ArgumentNullException.ThrowIfNull(projections);

        bool isRunning = Read(() => daemon.IsRunning, false);
        bool hasAnyPaused = Read(daemon.HasAnyPaused, false);
        DateTimeOffset? lastPolled = Read<DateTimeOffset?>(() => daemon.HighWaterLastPolledAt, null);

        List<DaemonAgentInfo> agents = [];

        foreach (ISubscriptionAgent agent in Read<IReadOnlyList<ISubscriptionAgent>>(daemon.CurrentAgents, []))
        {
            agents.Add(new DaemonAgentInfo(
                Read(() => agent.Name?.Identity, null) ?? "(unnamed)",
                Read(() => agent.Status.ToString(), "Unknown"),
                Read(() => agent.Position, 0L),
                Read(() => agent.HighWaterMark, 0L)));
        }

        agents.Sort(static (left, right) => string.Compare(left.ShardName, right.ShardName, StringComparison.OrdinalIgnoreCase));

        rebuilding = [];

        foreach (ProjectionInfo projection in projections.Where(static x => x.IsAsync))
        {
            if (projection.ShardNames.Any(shard => ShardName.TryParse(shard, out ShardName? parsed) && parsed is not null && DaemonLightUp.IsRebuilding(daemon, parsed)))
            {
                rebuilding.Add(projection.Name);
            }
        }

        return (isRunning, hasAnyPaused, lastPolled, agents);
    }

    /// <summary>
    /// The agents the daemon has now, by shard identity: what a start or a stop checks first, so that a control the daemon would make a no-op of is said so rather than audited as done.
    /// </summary>
    /// <param name="daemon">The daemon.</param>
    internal static IReadOnlyList<ISubscriptionAgent> AgentsOf(IProjectionDaemon daemon)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        return Read<IReadOnlyList<ISubscriptionAgent>>(daemon.CurrentAgents, []);
    }

    /// <summary>The daemon's shard-state tracker as an observable, or <see langword="null" /> where it has none.</summary>
    /// <param name="daemon">The daemon.</param>
    internal static IObservable<ShardState>? TrackerOf(IProjectionDaemon daemon)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        return Read<IObservable<ShardState>?>(() => daemon.Tracker, null);
    }
}
