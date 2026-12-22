using JasperFx.Events;

namespace DataStudio.Marten.Tests.Events;

/// <summary><see cref="EventScopeRules" /> as pure functions: which stream ids Marten reads as "no stream filter".</summary>
public class EventScopeRulesTests
{
    private const string StreamId = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public void An_empty_key_on_a_string_store_is_the_whole_log_and_a_key_that_merely_looks_like_the_empty_guid_is_not()
    {
        EventScopeRules.IsWholeLogId(StreamIdentity.AsString, string.Empty).Should().BeTrue();
        EventScopeRules.IsWholeLogId(StreamIdentity.AsString, Guid.Empty.ToString()).Should().BeFalse(
            "on a string store that is an ordinary key, and Marten emits the predicate for it");
        EventScopeRules.IsWholeLogId(StreamIdentity.AsGuid, Guid.Empty.ToString()).Should().BeTrue();
        EventScopeRules.IsWholeLogId(StreamIdentity.AsGuid, StreamId).Should().BeFalse();

        EventScopeRules.IsWholeLogId(Guid.Empty).Should().BeTrue();
        EventScopeRules.IsWholeLogId(string.Empty).Should().BeTrue();
        EventScopeRules.IsWholeLogId(Guid.Parse(StreamId)).Should().BeFalse();
        EventScopeRules.IsWholeLogId("order-1").Should().BeFalse();
        EventScopeRules.IsWholeLogId(null).Should().BeTrue("an id of no known shape is not one to hand Marten");
    }
}
