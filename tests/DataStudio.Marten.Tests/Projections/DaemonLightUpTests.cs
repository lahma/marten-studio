using JasperFx.Events.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The daemon helpers: each says what JasperFx says.
/// </summary>
public class DaemonLightUpTests
{
    /// <summary>
    /// <c>IsRebuilding</c> is a default interface method answering false for a daemon that does not track rebuilds - the
    /// fake is one. The answer is "not known to be", never a yes.
    /// </summary>
    [Fact]
    public void A_daemon_that_does_not_track_rebuilds_is_never_said_to_be_rebuilding()
    {
        DaemonLightUp.IsRebuilding(new FakeProjectionDaemon(), new ShardName("DailySales")).Should().BeFalse();
    }

    /// <summary>The 2.89 classifier decides every exception, and the studio asks it.</summary>
    [Fact]
    public void An_exception_is_called_transient_or_permanent_by_JasperFx()
    {
        DaemonLightUp.IsTransient(new InvalidOperationException()).Should().BeFalse();
        DaemonLightUp.IsTransient(new TimeoutException()).Should().BeTrue();
    }
}
