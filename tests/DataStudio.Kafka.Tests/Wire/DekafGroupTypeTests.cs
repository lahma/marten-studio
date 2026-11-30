using Dekaf.Admin;

using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The group's protocol, as the Dekaf driver reads it (310-E, measured on Kafka 4.4.0): Dekaf has no <c>GroupType</c> on a group description (1.25.0 and 1.30.0 alike: only <c>GroupListing</c> has one), and the two requests it describes a group with leave one
/// difference, the epoch that only <c>ConsumerGroupDescribe</c> fills. <c>WireContractLiveTestsDekaf4</c> proves the answers on a broker.
/// </summary>
public class DekafGroupTypeTests
{
    private static GroupDescription Described(string state, int? groupEpoch) => new() { GroupId = "billing", State = state, GroupEpoch = groupEpoch, Members = [] };

    [Fact]
    public void A_group_the_consumer_group_describe_answered_is_a_consumer_group()
    {
        DekafWire.GroupTypeOf(Described("Stable", groupEpoch: 3)).Should().Be(WireGroupType.Consumer);
        DekafWire.GroupTypeOf(Described("Empty", groupEpoch: 0)).Should().Be(WireGroupType.Consumer, "an epoch of zero is still an answer");
    }

    [Fact]
    public void A_group_only_the_classic_describe_answered_is_a_classic_group()
    {
        DekafWire.GroupTypeOf(Described("Stable", groupEpoch: null)).Should().Be(WireGroupType.Classic);
        DekafWire.GroupTypeOf(Described("Empty", groupEpoch: null)).Should().Be(WireGroupType.Classic);
    }

    [Theory]
    [InlineData("Dead")]
    [InlineData("dead")]
    public void A_dead_group_has_no_type(string state)
    {
        DekafWire.GroupTypeOf(Described(state, groupEpoch: null)).Should().Be(WireGroupType.Unknown);
        DekafWire.GroupTypeOf(Described(state, groupEpoch: 2)).Should().Be(WireGroupType.Unknown);
    }
}
