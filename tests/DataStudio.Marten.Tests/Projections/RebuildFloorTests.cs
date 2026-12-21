namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The start floor the dead letters' rewind dialog takes off the events a replay reaches (<see cref="RebuildFloor" />): the
/// store-global row only, none under per-tenant numbering or with no floors table, and never a count below zero.
/// </summary>
public class RebuildFloorTests
{
    [Fact]
    public void The_store_global_row_is_the_floor_and_is_taken_off_the_events_to_replay()
    {
        RebuildFloor floor = RebuildFloor.From([new ProjectionFloorRow("acme", 40), new ProjectionFloorRow(string.Empty, 10)]);

        floor.Stored.Should().Be(10, "a tenant's own row is not the store-global floor");
        floor.EventsToReplay(100).Should().Be(90);
    }

    [Fact]
    public void A_store_that_numbers_its_events_per_tenant_has_no_one_floor()
    {
        RebuildFloor floor = RebuildFloor.From([new ProjectionFloorRow(string.Empty, 10)], tenantPartitionedEvents: true);

        floor.Stored.Should().BeNull();
        floor.EventsToReplay(100).Should().Be(100);
    }

    [Fact]
    public void No_floors_table_is_no_floor_and_a_floor_past_the_mark_replays_nothing()
    {
        RebuildFloor.From(null).Stored.Should().BeNull();
        RebuildFloor.From([]).EventsToReplay(100).Should().Be(100);

        RebuildFloor.From([new ProjectionFloorRow(string.Empty, 150)]).EventsToReplay(100).Should().Be(0, "a count is never negative");
    }
}
