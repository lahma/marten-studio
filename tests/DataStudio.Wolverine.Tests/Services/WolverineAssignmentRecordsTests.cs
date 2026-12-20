using DataStudio.Wolverine.Services;

using Wolverine.Runtime;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The three single-agent commands Wolverine writes as an <c>AssignmentChanged</c> record's description (#256): read from the text the issue shows, and from the text of the records built by Wolverine itself, so that the suite proves the
/// shapes at the floor (7.0.0) and at the latest tested (7.2.0). Any other text is no match.
/// </summary>
public class WolverineAssignmentRecordsTests
{
    private const string Node = "8b3fe0ff-818c-4fd4-b164-5311990d200d";
    private const string Other = "0d1c3f4e-2a5b-4c6d-8e7f-9a0b1c2d3e4f";

    [Fact]
    public void The_issues_text_is_an_agent_assigned_to_a_node()
    {
        string text = $"AssignAgent {{ AgentUri = wolverinedb://postgresql/localhost/app/public, Destination = NodeDestination {{ NodeId = {Node}, ControlUri = dbcontrol://{Node}/ }}, DestinationNodeId = {Node} }}";

        WolverineAssignmentChange? change = WolverineAssignmentRecords.Read(text);

        change.Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Assigned, "wolverinedb://postgresql/localhost/app/public", Guid.Parse(Node), null));
    }

    [Fact]
    public void A_stop_and_a_reassignment_are_read_the_same_way()
    {
        string stop = $"StopRemoteAgent {{ AgentUri = wolverine://leader/, Destination = NodeDestination {{ NodeId = {Node}, ControlUri = tcp://localhost:5000/ }}, DestinationNodeId = {Node} }}";
        string move = $"ReassignAgent {{ AgentUri = wolverine://leader/, OriginalNode = NodeDestination {{ NodeId = {Node}, ControlUri = tcp://localhost:5000/ }}, ActiveNode = NodeDestination {{ NodeId = {Other}, ControlUri = tcp://localhost:5001/ }}, DestinationNodeId = {Node} }}";

        WolverineAssignmentRecords.Read(stop).Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Stopped, "wolverine://leader/", Guid.Parse(Node), null));
        WolverineAssignmentRecords.Read(move).Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Moved, "wolverine://leader/", Guid.Parse(Other), Guid.Parse(Node)));
    }

    [Fact]
    public void An_agent_address_is_masked_as_every_address_is()
    {
        string text = $"AssignAgent {{ AgentUri = https://user:secret@example.com/hook?code=abc, Destination = NodeDestination {{ NodeId = {Node}, ControlUri = tcp://localhost:5000/ }}, DestinationNodeId = {Node} }}";

        WolverineAssignmentRecords.Read(text)!.Agent.Should().Be("https://example.com/hook?code=•••");
    }

    [Theory]
    [InlineData("")]
    [InlineData("assumed")]
    [InlineData("AssignAgents { Destination = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://localhost:5000/ }, AgentUris = System.Uri[] }")]
    [InlineData("ReassignAgents { OriginalNode = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://x/ }, ActiveNode = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://x/ }, AgentUris = System.Uri[] }")]
    [InlineData("StopRemoteAgents { Destination = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://x/ }, AgentUris = System.Uri[] }")]
    [InlineData("AssignAgent { AgentUri = wolverine://leader/, Destination = NodeDestination { NodeId = not-a-guid, ControlUri = tcp://x/ }, DestinationNodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d }")]
    [InlineData("AssignAgent { AgentUri = wolverine://leader/, Destination = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://x/ }, DestinationNodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, Later = 1 }")]
    [InlineData("a note: AssignAgent { AgentUri = wolverine://leader/, Destination = NodeDestination { NodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d, ControlUri = tcp://x/ }, DestinationNodeId = 8b3fe0ff-818c-4fd4-b164-5311990d200d }")]
    public void Any_other_text_is_no_match(string text) => WolverineAssignmentRecords.Read(text).Should().BeNull();

    [Fact]
    public void A_text_with_a_trailing_newline_is_no_match()
    {
        string text = $"AssignAgent {{ AgentUri = wolverine://leader/, Destination = NodeDestination {{ NodeId = {Node}, ControlUri = tcp://x/ }}, DestinationNodeId = {Node} }}";

        WolverineAssignmentRecords.Read(text).Should().NotBeNull();
        WolverineAssignmentRecords.Read(text + "\n").Should().BeNull();
    }

    [Fact]
    public void A_text_that_is_far_too_long_is_no_match_and_costs_nothing()
    {
        string text = "AssignAgent { AgentUri = " + new string('a', 100_000);

        WolverineAssignmentRecords.Read(text).Should().BeNull();
    }

    [Fact]
    public void The_records_Wolverine_builds_itself_print_in_the_shapes_the_studio_reads()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        Uri agent = new("wolverinedb://postgresql/localhost/app/public");
        NodeDestination from = new(first, new Uri($"dbcontrol://{first}/"));
        NodeDestination to = new(second, new Uri($"dbcontrol://{second}/"));

        string assign = Build("AssignAgent", agent, from).ToString()!;
        string stop = Build("StopRemoteAgent", agent, from).ToString()!;
        string move = Build("ReassignAgent", agent, from, to).ToString()!;

        WolverineAssignmentRecords.Read(assign).Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Assigned, agent.ToString(), first, null), assign);
        WolverineAssignmentRecords.Read(stop).Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Stopped, agent.ToString(), first, null), stop);
        WolverineAssignmentRecords.Read(move).Should().Be(new WolverineAssignmentChange(WolverineAssignmentKind.Moved, agent.ToString(), second, first), move);
    }

    /// <summary>One of Wolverine's internal command records, made by reflection over the Wolverine this run references.</summary>
    private static object Build(string name, params object[] arguments)
    {
        Type type = typeof(NodeDestination).Assembly.GetType("Wolverine.Runtime.Agents." + name, throwOnError: true)!;

        return Activator.CreateInstance(type, arguments)!;
    }
}
