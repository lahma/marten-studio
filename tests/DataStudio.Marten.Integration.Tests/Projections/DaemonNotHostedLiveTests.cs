namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>
/// The same store, registered without <c>AddAsyncDaemon</c>: the daemon runs somewhere else, or nowhere.
/// </summary>
/// <remarks>
/// This is a supported deployment and not a fault, so the page still renders every progress row out of
/// the database. It is also the state that proves the studio never builds a daemon of its own - if it did,
/// this class would find one (AGENTS.md hard rule 11).
/// </remarks>
public class DaemonNotHostedLiveTests(PostgresFixture postgres) : ProjectionsTestBase(postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    protected override bool WithDaemon => false;

    [PostgresFact]
    public async Task The_card_says_not_hosted_in_this_process_and_explains_what_to_do()
    {
        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.Daemon.Hosting.Should().Be(DaemonHostingState.NotHostedInThisProcess);
        view.Daemon.IsHostedHere.Should().BeFalse();
        view.Daemon.Explanation.Should().Contain("AddAsyncDaemon");
        view.Daemon.Agents.Should().BeEmpty();
    }

    /// <summary>
    /// The page is still a page: the static model and the progression table are read from the database,
    /// which is where they live whether or not anything here is running.
    /// </summary>
    [PostgresFact]
    public async Task Progress_still_comes_out_of_the_database()
    {
        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.Projections.Should().HaveCount(3);
        view.HighWaterMark.Should().BeGreaterThan(0, "the seeder appended events even though no daemon ran");
        view.Progress.Should().NotBeEmpty("every async projection has a row, whether or not it has ever run");

        // Nothing has advanced and no daemon is hosted here, which is exactly the banner's condition.
        view.NoDaemonAnywhere.Should().BeTrue();
        view.Progress.Should().AllSatisfy(shard => shard.HasProgressRow.Should().BeFalse());
    }

    /// <summary>With no daemon there is no tracker to watch, and asking for a lease is still answered.</summary>
    [PostgresFact]
    public async Task Subscribing_to_live_state_is_answered_with_a_lease_that_watches_nothing()
    {
        using IDisposable lease = await Fixture.UseAsync(service => service.SubscribeToLiveStateAsync(Fixture.Scope, Token));

        lease.Should().NotBeNull();
        Fixture.LiveState.WatchCount.Should().Be(0);
    }
}

/// <summary>
/// The same host with the capabilities a fresh mapping has: none.
/// </summary>
/// <remarks>
/// Since 3.2.0 the projections screen only reads, and a read needs no capability: what the screen once operated
/// - and the refusals of it this class asserted - is the application's own code now.
/// </remarks>
public class ProjectionCapabilityGatingLiveTests(PostgresFixture postgres) : ProjectionsTestBase(postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private protected override MartenCapabilities? Capabilities => new();

    [PostgresFact]
    public async Task Reading_needs_no_capability_at_all()
    {
        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.Projections.Should().NotBeEmpty();
    }
}
