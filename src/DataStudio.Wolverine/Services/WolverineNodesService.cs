using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Services;

/// <summary>One node of the main message store, as the studio holds it: its own values, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="NodeId">The node's id.</param>
/// <param name="Number">The number Wolverine assigned it, which names it in messages and records.</param>
/// <param name="Description">What the node stored for itself, the machine name.</param>
/// <param name="Started">When it started.</param>
/// <param name="LastHealthCheck">The last time it checked in.</param>
/// <param name="Version">Its application's version.</param>
/// <param name="IsLeader">Whether it holds the leader agent.</param>
/// <param name="Agents">The agents it runs, as their URIs.</param>
internal sealed record WolverineNodeRow(Guid NodeId, int Number, string Description, DateTimeOffset Started, DateTimeOffset LastHealthCheck, string Version, bool IsLeader, IReadOnlyList<string> Agents);

/// <summary>One restriction on an agent.</summary>
/// <param name="Agent">The agent's URI.</param>
/// <param name="Pinned"><see langword="true" /> when the agent is pinned to a node, <see langword="false" /> when it is paused.</param>
/// <param name="NodeNumber">The node a pinned agent is pinned to.</param>
internal sealed record WolverineRestrictionRow(string Agent, bool Pinned, int NodeNumber);

/// <summary>One record of the node records table.</summary>
/// <param name="Time">When it was written.</param>
/// <param name="NodeNumber">The node it is about.</param>
/// <param name="Type">What happened, as Wolverine names it.</param>
/// <param name="Description">What Wolverine wrote.</param>
/// <param name="Agent">The agent it is about, or <see langword="null" /> when the store keeps none (PostgreSQL's reads none of it).</param>
/// <param name="Change">The agent command an <c>AssignmentChanged</c> record describes, when its text is one of the three shapes the studio reads; <see langword="null" /> for any other record.</param>
internal sealed record WolverineNodeRecordRow(DateTimeOffset Time, int NodeNumber, string Type, string Description, string? Agent, WolverineAssignmentChange? Change = null);

/// <summary>What <c>LoadNodeAgentStateAsync</c> gave.</summary>
/// <param name="Nodes">The nodes, with their agents.</param>
/// <param name="Restrictions">The agent restrictions.</param>
internal sealed record WolverineNodeState(IReadOnlyList<WolverineNodeRow> Nodes, IReadOnlyList<WolverineRestrictionRow> Restrictions);

/// <summary>Whether the page could read, or why not.</summary>
internal enum WolverineNodesAvailability
{
    /// <summary>The nodes and the records were asked for.</summary>
    Read,

    /// <summary>The visitor may not read the main store as a whole.</summary>
    NeedsWholeStore,

    /// <summary>Wolverine holds no main message store.</summary>
    NoMainStore,

    /// <summary>The application keeps no node records: its durability mode registers no node, or its main store keeps no node tables.</summary>
    KeepsNoRecords,
}

/// <summary>What a read of the nodes gave.</summary>
/// <param name="Availability">Whether anything was read.</param>
/// <param name="Settings">The durability settings in force: the mode and the stale node timeout.</param>
/// <param name="State">The nodes and restrictions, or <see langword="null" /> when they were not read or could not be.</param>
/// <param name="StateFailure">Why the nodes could not be read.</param>
/// <param name="Records">The recent node records, or <see langword="null" /> when they were not read or could not be.</param>
/// <param name="RecordsFailure">Why the records could not be read.</param>
/// <param name="Now">The page's clock, against which a health check is stale.</param>
internal sealed record WolverineNodesReport(
    WolverineNodesAvailability Availability,
    WolverineDurabilitySettings Settings,
    WolverineNodeState? State,
    WolverineReadFailure? StateFailure,
    IReadOnlyList<WolverineNodeRecordRow>? Records,
    WolverineReadFailure? RecordsFailure,
    DateTimeOffset Now)
{
    /// <summary>The durability mode in words, or the word for one that could not be read.</summary>
    public string ModeWords => Settings.Mode ?? WolverineText.ModeUnknown;

    /// <summary>Whether the node's health check is older than the application's stale node timeout; <see langword="false" /> when the timeout could not be read.</summary>
    /// <param name="node">The node.</param>
    public bool IsStale(WolverineNodeRow node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return Settings.StaleNodeTimeout is { } timeout && Now - node.LastHealthCheck > timeout;
    }

    /// <summary>The nodes whose health check is stale.</summary>
    public IReadOnlyList<WolverineNodeRow> StaleNodes => State is null ? [] : [.. State.Nodes.Where(IsStale)];

    /// <summary>A node as the table names it: its number, or its id's first eight hex digits when the current nodes hold no such node (or could not be read).</summary>
    /// <param name="id">The node's id.</param>
    public string NodeName(Guid id) =>
        State?.Nodes.FirstOrDefault(x => x.NodeId == id) is { } node
            ? WolverineDisplay.Number(node.Number)
            : WolverineAssignmentRecords.ShortId(id);

    /// <summary>The leader's number, or <see langword="null" /> when no node holds the leader agent.</summary>
    public int? LeaderNumber => State?.Nodes.FirstOrDefault(static x => x.IsLeader)?.Number;
}

/// <summary>
/// The Nodes and agents page's reads (D57): on the <b>main store only</b> (the catalog's entry of kind main, never a composite), the two reads of its <c>INodeAgentPersistence</c> that are selects and nothing else
/// (<c>LoadNodeAgentStateAsync</c>, read in 7.0.0's PostgreSQL node persistence as three selects over the node, assignment and restriction tables, and <c>FetchRecentRecordsAsync(100)</c>, one select of the record table), each through the
/// runner and the shared snapshots (one read per refresh interval, whatever the number of circuits). It is a whole-store read of the main store, asked <c>(Store, null, null)</c>. It never calls anything that persists, deletes,
/// assigns, claims, locks, marks a health check, logs a record or takes the leadership lock, and no member of <c>IAgentRuntime</c>.
/// </summary>
/// <remarks>
/// An application whose durability mode registers no node (<c>MediatorOnly</c>, <c>Serverless</c>, <c>ServerlessWithOutbox</c>), or whose main store answers with Wolverine's null node persistence (a type test on the type's name: the type is
/// Wolverine's own and internal), keeps no node records, and the page says so with the mode and reads nothing. Solo is read like any other: whether it registers its node is the store's.
/// </remarks>
/// <param name="catalog">The stores Wolverine holds.</param>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="cache">The shared snapshots.</param>
/// <param name="durability">The durability settings in force.</param>
/// <param name="clock">The clock; the host's <c>TimeProvider</c> when it registered one, else the system's.</param>
internal sealed class WolverineNodesService(
    WolverineStoreCatalog catalog,
    WolverineAuthorization authorization,
    WolverineReads reads,
    WolverineSnapshotCache cache,
    IWolverineDurabilityParts durability,
    TimeProvider? clock = null)
{
    /// <summary>The kind of read the nodes are, which keys them in the shared snapshots.</summary>
    internal const string NodesRead = "nodes";

    /// <summary>The kind of read the node records are.</summary>
    internal const string RecordsRead = "node-records";

    /// <summary>How many records the page asks for.</summary>
    public const int RecordCount = 100;

    private const string NullPersistenceName = "NullNodeAgentPersistence";

    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>Reads the nodes, the restrictions and the recent records of the main store.</summary>
    /// <param name="cancellationToken">Abandons the call; a read other circuits wait on goes on.</param>
    public async Task<WolverineNodesReport> ReadAsync(CancellationToken cancellationToken)
    {
        WolverineDurabilitySettings settings = durability.Settings;
        DateTimeOffset now = time.GetUtcNow();
        WolverineStoreEntry? main = catalog.Stores().Stores.FirstOrDefault(static x => x.Kind == WolverineStoreKind.Main);

        if (main is null)
        {
            return new WolverineNodesReport(WolverineNodesAvailability.NoMainStore, settings, null, null, null, null, now);
        }

        // A whole-store read of the main store: Wolverine keeps no tenant filter inside one database, and a tenant's own access is no access to the cluster.
        if (!await authorization.IsAuthorizedAsync(main.Store, null, null, cancellationToken))
        {
            return new WolverineNodesReport(WolverineNodesAvailability.NeedsWholeStore, settings, null, null, null, null, now);
        }

        if (settings.Mode is "MediatorOnly" or "Serverless" or "ServerlessWithOutbox" || IsNullPersistence(main))
        {
            return new WolverineNodesReport(WolverineNodesAvailability.KeepsNoRecords, settings, null, null, null, null, now);
        }

        Task<WolverineReadResult<WolverineNodeState>> state = cache.GetAsync(
            NodesRead,
            main.Store,
            () => reads.RunAsync(main.Store, token => FetchStateAsync(main, token), CancellationToken.None),
            cancellationToken);

        Task<WolverineReadResult<IReadOnlyList<WolverineNodeRecordRow>>> records = cache.GetAsync(
            RecordsRead,
            main.Store,
            () => reads.RunAsync(main.Store, token => FetchRecordsAsync(main, token), CancellationToken.None),
            cancellationToken);

        WolverineReadResult<WolverineNodeState> nodes = await state;
        WolverineReadResult<IReadOnlyList<WolverineNodeRecordRow>> recent = await records;

        return new WolverineNodesReport(WolverineNodesAvailability.Read, settings, nodes.Value, nodes.Failure, recent.Value, recent.Failure, now);
    }

    /// <summary>Whether the main store keeps no node tables: its <c>Nodes</c> is Wolverine's null node persistence, told by its type's name because the type is internal. Reads only the store's own property and the object's type.</summary>
    private static bool IsNullPersistence(WolverineStoreEntry main) => string.Equals(main.MessageStore.Nodes.GetType().Name, NullPersistenceName, StringComparison.Ordinal);

    private static async Task<WolverineNodeState> FetchStateAsync(WolverineStoreEntry main, CancellationToken cancellationToken)
    {
        // Awaited as a plain Task and read after it completed, as every read of the module is.
        Task<NodeAgentState> fetch = main.MessageStore.Nodes.LoadNodeAgentStateAsync(cancellationToken);
        await WolverineDeadLettersService.Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
        NodeAgentState loaded = fetch.Result;

        List<WolverineNodeRow> nodes = [];

        foreach (WolverineNode node in loaded.Nodes)
        {
            List<string> agents = [];

            foreach (Uri agent in node.ActiveAgents)
            {
                agents.Add(WolverineDisplay.Address(agent.ToString()));
            }

            agents.Sort(StringComparer.Ordinal);
            nodes.Add(new WolverineNodeRow(node.NodeId, node.AssignedNodeNumber, WolverineDisplay.AddressesIn(node.Description), node.Started, node.LastHealthCheck, node.Version.ToString(), node.IsLeader(), agents));
        }

        nodes.Sort(static (left, right) => left.Number.CompareTo(right.Number));

        List<WolverineRestrictionRow> restrictions = [];

        foreach (AgentRestriction restriction in loaded.Restrictions.Current)
        {
            restrictions.Add(new WolverineRestrictionRow(WolverineDisplay.Address(restriction.AgentUri.ToString()), restriction.Type == AgentRestrictionType.Pinned, restriction.NodeNumber));
        }

        restrictions.Sort(static (left, right) => string.CompareOrdinal(left.Agent, right.Agent));

        return new WolverineNodeState(nodes, restrictions);
    }

    private static async Task<IReadOnlyList<WolverineNodeRecordRow>> FetchRecordsAsync(WolverineStoreEntry main, CancellationToken cancellationToken)
    {
        // Wolverine's member takes no token: the runner's wait is the timeout's.
        Task<IReadOnlyList<NodeRecord>> fetch = main.MessageStore.Nodes.FetchRecentRecordsAsync(RecordCount);
        await WolverineDeadLettersService.Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);

        List<WolverineNodeRecordRow> rows = [];

        foreach (NodeRecord record in fetch.Result)
        {
            // A record that names no agent carries the URI none://, which is the default and not an agent.
            string agent = WolverineDisplay.Address(record.AgentUri.ToString());
            string? named = agent.StartsWith("none:", StringComparison.Ordinal) ? null : agent;

            // Read on the raw text, before it is masked: the agent inside goes through the address rule itself.
            WolverineAssignmentChange? change = record.RecordType == NodeRecordType.AssignmentChanged ? WolverineAssignmentRecords.Read(record.Description) : null;

            rows.Add(new WolverineNodeRecordRow(record.Timestamp, record.NodeNumber, record.RecordType.ToString(), WolverineDisplay.AddressesIn(record.Description), named, change));
        }

        return rows;
    }
}
