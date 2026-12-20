using System.Globalization;
using System.Text.RegularExpressions;

namespace DataStudio.Wolverine.Services;

/// <summary>What an assignment record of Wolverine's says happened to an agent.</summary>
internal enum WolverineAssignmentKind
{
    /// <summary>The agent is assigned to a node.</summary>
    Assigned,

    /// <summary>The agent is stopped on a node.</summary>
    Stopped,

    /// <summary>The agent moves from one node to another.</summary>
    Moved,
}

/// <summary>One agent command Wolverine recorded when it changed the assignments, read back from the record's text.</summary>
/// <param name="Kind">What happened to the agent.</param>
/// <param name="Agent">The agent's URI, masked as every address is.</param>
/// <param name="Node">The node the agent is assigned to or stopped on, or the node it moves to.</param>
/// <param name="FromNode">The node the agent moves from, for <see cref="WolverineAssignmentKind.Moved" /> only.</param>
internal sealed record WolverineAssignmentChange(WolverineAssignmentKind Kind, string Agent, Guid Node, Guid? FromNode);

/// <summary>
/// Reads the three single-agent commands Wolverine writes as the description of an <c>AssignmentChanged</c> node record (<c>IWolverineObserver.AssignmentsChanged</c> logs <c>command.ToString()</c> of an internal <c>IAgentCommand</c> record):
/// <c>AssignAgent</c>, <c>StopRemoteAgent</c> and <c>ReassignAgent</c>, as C# prints a record. The text is matched whole and anchored, ordinally, with a match timeout; anything else (the batched <c>AssignAgents</c>, <c>ReassignAgents</c> and
/// <c>StopRemoteAgents</c>, whose agent lists print as <c>System.Uri[]</c>, and any shape a later Wolverine writes) is no match and the caller keeps the text.
/// </summary>
internal static class WolverineAssignmentRecords
{
    private const string Guid36 = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex Assign = new(
        @"^AssignAgent \{ AgentUri = (?<agent>\S+), Destination = NodeDestination \{ NodeId = (?<node>" + Guid36 + @"), ControlUri = \S+ \}, DestinationNodeId = (?<dest>" + Guid36 + @") \}\z",
        Options,
        Timeout);

    private static readonly Regex Stop = new(
        @"^StopRemoteAgent \{ AgentUri = (?<agent>\S+), Destination = NodeDestination \{ NodeId = (?<node>" + Guid36 + @"), ControlUri = \S+ \}, DestinationNodeId = (?<dest>" + Guid36 + @") \}\z",
        Options,
        Timeout);

    private static readonly Regex Reassign = new(
        @"^ReassignAgent \{ AgentUri = (?<agent>\S+), OriginalNode = NodeDestination \{ NodeId = (?<from>" + Guid36 + @"), ControlUri = \S+ \}, ActiveNode = NodeDestination \{ NodeId = (?<node>" + Guid36 + @"), ControlUri = \S+ \}, DestinationNodeId = (?<dest>" + Guid36 + @") \}\z",
        Options,
        Timeout);

    /// <summary>Reads a record's raw description.</summary>
    /// <param name="description">What Wolverine wrote, before any masking.</param>
    /// <returns>The change it describes, or <see langword="null" /> when it is none of the three shapes.</returns>
    public static WolverineAssignmentChange? Read(string description)
    {
        ArgumentNullException.ThrowIfNull(description);

        // Cheap ordinal test first: every other record (and the long batched ones) leaves here.
        if (description.Length > 2000)
        {
            return null;
        }

        try
        {
            if (description.StartsWith("AssignAgent {", StringComparison.Ordinal) && Assign.Match(description) is { Success: true } assign)
            {
                return Make(WolverineAssignmentKind.Assigned, assign, null);
            }

            if (description.StartsWith("StopRemoteAgent {", StringComparison.Ordinal) && Stop.Match(description) is { Success: true } stop)
            {
                return Make(WolverineAssignmentKind.Stopped, stop, null);
            }

            if (description.StartsWith("ReassignAgent {", StringComparison.Ordinal) && Reassign.Match(description) is { Success: true } reassign)
            {
                return Make(WolverineAssignmentKind.Moved, reassign, reassign.Groups["from"].Value);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        return null;
    }

    private static WolverineAssignmentChange? Make(WolverineAssignmentKind kind, Match match, string? from)
    {
        if (!Guid.TryParseExact(match.Groups["node"].Value, "D", out Guid node))
        {
            return null;
        }

        Guid? fromNode = null;

        if (from is not null)
        {
            if (!Guid.TryParseExact(from, "D", out Guid parsed))
            {
                return null;
            }

            fromNode = parsed;
        }

        return new WolverineAssignmentChange(kind, WolverineDisplay.Address(match.Groups["agent"].Value), node, fromNode);
    }

    /// <summary>A node's first eight hex digits, which names a node the table no longer holds.</summary>
    /// <param name="id">The node's id.</param>
    public static string ShortId(Guid id) => id.ToString("N", CultureInfo.InvariantCulture)[..8];
}
