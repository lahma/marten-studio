using System.Reflection;

using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A store's <c>INodeAgentPersistence</c> over the nodes, restrictions and records a test fills: it answers the two reads the module makes (<c>LoadNodeAgentStateAsync</c> and <c>FetchRecentRecordsAsync</c>), counting each,
/// and throws on any other member, which is every member that persists, deletes, assigns, claims, locks, marks a health check or takes the leadership lock. A <see cref="DispatchProxy" />, which is the BCL's.
/// </summary>
public class FakeNodes : DispatchProxy
{
    private int stateCalls;
    private int recordCalls;

    /// <summary>The nodes the store holds.</summary>
    public List<WolverineNode> Nodes { get; } = [];

    /// <summary>The restrictions the store holds.</summary>
    public List<AgentRestriction> Restrictions { get; } = [];

    /// <summary>The records the store holds, newest first.</summary>
    public List<NodeRecord> Records { get; } = [];

    /// <summary>When set, the state read waits for it first: a test makes it slow or fail.</summary>
    public Func<Task>? BeforeState { get; set; }

    /// <summary>When set, the records read waits for it first.</summary>
    public Func<Task>? BeforeRecords { get; set; }

    /// <summary>How many times the nodes were read.</summary>
    public int StateCalls => Volatile.Read(ref stateCalls);

    /// <summary>How many times the records were read.</summary>
    public int RecordCalls => Volatile.Read(ref recordCalls);

    /// <summary>The count the records were last asked for.</summary>
    public int? LastRecordCount { get; private set; }

    /// <summary>Makes a persistence.</summary>
    public static INodeAgentPersistence Make() => Create<INodeAgentPersistence, FakeNodes>();

    /// <summary>One node, as a database store reads it back.</summary>
    /// <param name="number">The assigned number.</param>
    /// <param name="lastHealthCheck">The last health check.</param>
    /// <param name="leader">Whether it holds the leader agent.</param>
    /// <param name="agents">The agents it runs besides the leader.</param>
    /// <param name="description">The machine name.</param>
    public static WolverineNode Node(int number, DateTimeOffset lastHealthCheck, bool leader = false, string[]? agents = null, string description = "web-1")
    {
        WolverineNode node = new()
        {
            NodeId = Guid.NewGuid(),
            AssignedNodeNumber = number,
            Description = description,
            Started = lastHealthCheck.AddHours(-3),
            LastHealthCheck = lastHealthCheck,
            Version = new Version(1, 2, 3, 4),
        };

        if (leader)
        {
            node.ActiveAgents.Add(NodeAgentController.LeaderUri);
        }

        foreach (string agent in agents ?? [])
        {
            node.ActiveAgents.Add(new Uri(agent));
        }

        return node;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "LoadNodeAgentStateAsync" => LoadStateAsync(),
        "FetchRecentRecordsAsync" => FetchRecordsAsync((int) args![0]!),
        _ => throw new NotSupportedException("The fake node persistence answers LoadNodeAgentStateAsync and FetchRecentRecordsAsync only; the module asked for " + targetMethod?.Name),
    };

    private async Task<NodeAgentState> LoadStateAsync()
    {
        Interlocked.Increment(ref stateCalls);

        if (BeforeState is not null)
        {
            await BeforeState();
        }

        return new NodeAgentState([.. Nodes], new AgentRestrictions([.. Restrictions]));
    }

    private async Task<IReadOnlyList<NodeRecord>> FetchRecordsAsync(int count)
    {
        Interlocked.Increment(ref recordCalls);
        LastRecordCount = count;

        if (BeforeRecords is not null)
        {
            await BeforeRecords();
        }

        return [.. Records.Take(count)];
    }
}
