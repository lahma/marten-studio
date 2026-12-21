using DataStudio.Marten.Services.Events;
using DataStudio.Services;

namespace DataStudio.Marten.Integration.Tests.Events;

/// <summary>
/// A store whose <c>EnableEventSkippingInProjectionsOrSubscriptions</c> is off (#103). Marten 10 creates <c>mt_events.is_skipped</c> on every store, so the
/// column no longer says the daemon honours it: the studio reads the setting, offers no skip, and the service refuses one - audited, and writing nothing -
/// because the daemon would go on applying the event.
/// </summary>
public class SkippingOffLiveTests(SkippingOffStoreFixture fixture) : IClassFixture<SkippingOffStoreFixture>
{
    private EventsFixture Events => fixture.Events;

    [PostgresFact]
    public async Task The_shape_has_the_column_and_not_the_setting_so_skipping_is_not_offered()
    {
        EventStoreShape shape = await Events.Service.DescribeAsync(Events.Scope, TestContext.Current.CancellationToken);

        shape.Available.Should().BeTrue();
        shape.HasIsSkipped.Should().BeTrue("Marten 10 always creates mt_events.is_skipped");
        shape.SkippingEnabled.Should().BeFalse();
        shape.CanSkip.Should().BeFalse();
        shape.ParksFailures.Should().BeTrue("this store keeps Marten 10's default, which parks a failing identity");
    }

    [PostgresFact]
    public async Task Skipping_an_event_is_refused_audited_and_writes_nothing()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        Func<Task> skip = () => Events.Service.SkipEventAsync(Events.Scope, 1, token);

        (await skip.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(EventDataService.SkippingOffMessage);

        Events.Audit.GetLatest().Should().Contain(x =>
            x.Action == EventDataService.SkipEventAction && x.Outcome == StudioActionOutcome.Refused && x.Message == EventDataService.SkippingOffMessage);

        EventRow? untouched = await Events.Service.GetEventBySequenceAsync(Events.Scope, 1, token);
        untouched.Should().NotBeNull();
        untouched!.IsSkipped.Should().BeFalse("the refusal wrote nothing");
    }

    [PostgresFact]
    public async Task A_group_skip_is_planned_and_refused_the_same_way()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var group = new DeadLetterGroupKey("Projection", "All", "Event", "Exception", "fingerprint");

        DeadLetterGroupSkipPlan plan = await Events.Service.DescribeDeadLetterGroupSkipAsync(Events.Scope, group, token);
        plan.Refusal.Should().Be(EventDataService.SkippingOffMessage);

        Func<Task> skip = () => Events.Service.SkipDeadLetterGroupAsync(Events.Scope, group, "1", token);
        (await skip.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(EventDataService.SkippingOffMessage);
    }
}
