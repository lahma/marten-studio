using DataStudio.Sample.Marten.Domain.Events;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using Marten;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>
/// The projections screen against a real store, a real daemon and real progress.
/// </summary>
/// <remarks>
/// Everything goes through <see cref="IProjectionDataService" /> rather than around it, so the scope
/// resolution, the capability gating and the audit entries are exercised by the same calls that read the
/// numbers.
/// </remarks>
public class ProjectionsLiveTests(PostgresFixture postgres) : ProjectionsTestBase(postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The projection the daemon has real work to do for.</summary>
    private const string DailySalesName = "DailySales";

    /// <summary>The projection that throws on one event on purpose.</summary>
    private const string ShipmentTrackerName = "ShipmentTracker";

    [PostgresFact]
    public async Task The_table_lists_exactly_what_the_store_registered_with_the_lifecycle_it_registered()
    {
        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.Projections.Select(x => x.Name).Should().BeEquivalentTo(["OrderSummary", DailySalesName, ShipmentTrackerName]);

        view.Projections.Single(x => x.Name == "OrderSummary").Lifecycle.Should().Be(ProjectionLifecycle.Inline);
        view.Projections.Single(x => x.Name == DailySalesName).Lifecycle.Should().Be(ProjectionLifecycle.Async);
        view.Projections.Single(x => x.Name == ShipmentTrackerName).Lifecycle.Should().Be(ProjectionLifecycle.Async);

        // Every async projection has at least one shard, and a shard identity is {Projection}:{Key}.
        view.Projections.Where(x => x.IsAsync).Should().AllSatisfy(projection =>
            projection.ShardNames.Should().AllSatisfy(shard => shard.Should().StartWith(projection.Name + ":")));
    }

    [PostgresFact]
    public async Task The_daemon_is_hosted_in_this_process_and_the_card_says_so()
    {
        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.Daemon.Hosting.Should().Be(DaemonHostingState.Hosted);
        view.Daemon.IsRunning.Should().BeTrue();
        view.Daemon.Mode.Should().Be(nameof(DaemonMode.Solo));
        view.NoDaemonAnywhere.Should().BeFalse();
    }

    /// <summary>
    /// Progress is read from the database and measured against <c>FetchHighestEventSequenceNumber</c>, so
    /// it is true whether or not a daemon is hosted here.
    /// </summary>
    [PostgresFact]
    public async Task Progress_catches_up_to_the_high_water_mark_and_the_rows_carry_the_daemons_own_state()
    {
        await WaitUntilCaughtUpAsync(DailySalesName);

        ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));

        view.HighWaterMark.Should().BeGreaterThan(0);

        ShardProgress daily = view.Progress.Single(x => x.ProjectionName == DailySalesName);
        daily.HasProgressRow.Should().BeTrue();
        daily.Sequence.Should().BeGreaterThan(0);
        daily.Lag.Should().Be(0);

        // AgentStatus, PauseReason and Failure are deliberately not asserted here: mt_event_progression
        // stores a name and a sequence and nothing else, so those three are only ever populated by the
        // in-process tracker - which is what the live-update test proves.

        // Worst first: the sort is what makes this an operations screen rather than a listing.
        view.Progress.Select(x => x.Lag).Should().BeInDescendingOrder();
    }

    /// <summary>
    /// Marten's own bookkeeping rows are not projections, whatever they do to their sequence.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three bookkeeping rows, written straight into <c>mt_event_progression</c> because Marten writes
    /// them only under conditions a test cannot force. What each proves differs: Marten 9.35's
    /// <c>ProjectionProgressStatement</c> already excludes <c>HighWaterAllocationFence</c> and
    /// <c>HighWaterStuckGap</c> at the SQL level, so for those two the studio's predicate is a belt to
    /// Marten's braces - but <c>HighWaterMark:{tenant}</c> is excluded by nothing, and it is the one that
    /// would otherwise arrive as an unregistered shard with a lag of its own.
    /// </para>
    /// <para>
    /// A fourth row, <c>RetiredProjection:All</c>, is the control and is what makes the rest
    /// non-vacuous: it is written the same way, at the same sequence, and it <em>does</em> arrive - as an
    /// orphaned progression row (M4), which is never a lag on the screen either. Without it "no bookkeeping
    /// row appeared" would also pass on a read path that had stopped seeing progression rows at all.
    /// </para>
    /// <para>
    /// Everything is written at sequence 1 because the failure this is about is a sort: the table is
    /// ordered by lag descending, so a bookkeeping row that trails by design takes the top of an
    /// operations screen and the Overview's worst-lag tile with it.
    /// </para>
    /// </remarks>
    [PostgresFact]
    public async Task Marten_bookkeeping_rows_are_never_projections_and_never_the_worst_lag()
    {
        const string control = "RetiredProjection:All";

        string[] bookkeeping = ["HighWaterAllocationFence", "HighWaterStuckGap", "HighWaterMark:acme"];
        string[] rows = [.. bookkeeping, control];

        try
        {
            await WriteProgressionRowsAsync(rows, sequence: 1);

            // They really are in the table - otherwise everything below would pass by there being
            // nothing to find.
            (await ProgressionNamesAsync()).Should().Contain(rows);

            // The control arrives. This is the read path working, stated before anything is asserted
            // about what does not arrive.
            await ProjectionsFixture.WaitForAsync(
                async () =>
                {
                    ProjectionsView view = await Fixture.UseAsync(
                        service => service.GetProjectionsAsync(Fixture.Scope, Token));

                    return view.Orphans.Rows.Any(x => x.Name == control);
                },
                $"the control row {control} to arrive as an orphaned progression row",
                cancellationToken: Token);

            // And no bookkeeping row ever does - held across the snapshot cache's whole time-to-live
            // several times over, so these are fresh queries and not the entry that was already in hand.
            await ProjectionsFixture.AssertHoldsForAsync(
                async () =>
                {
                    ProjectionsView view = await Fixture.UseAsync(
                        service => service.GetProjectionsAsync(Fixture.Scope, Token));

                    return bookkeeping.All(row =>
                        view.Progress.All(x => x.ShardName != row)
                        && view.Orphans.Rows.All(x => x.Name != row)
                        && view.Projections.All(x => x.Name != row));
                },
                "Marten's bookkeeping rows staying out of the projections table",
                TimeSpan.FromSeconds(5),
                Token);

            ProjectionSummary summary = await Fixture.UseAsync(service => service.GetSummaryAsync(Fixture.Scope, Token));

            bookkeeping.Should().NotContain(
                x => x == summary.WorstShardName,
                "a bookkeeping row is never what the Overview's worst-lag tile is about");
        }
        finally
        {
            await DeleteProgressionRowsAsync(rows);
        }
    }

    /// <summary>
    /// The live-update proof: with the daemon hosted here, the studio's observer on
    /// <c>IMartenDatabase.Tracker</c> receives a <c>ShardState</c> after an event is appended, without
    /// anything having polled for it.
    /// </summary>
    [PostgresFact]
    public async Task The_tracker_pushes_a_shard_state_after_an_event_is_appended()
    {
        using IDisposable lease = await Fixture.UseAsync(service => service.SubscribeToLiveStateAsync(Fixture.Scope, Token));

        Fixture.LiveState.WatchCount.Should().Be(1, "a daemon hosted here means there is a tracker to observe");

        Guid streamId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using (IDocumentSession session = Fixture.Store.LightweightSession())
        {
            session.Events.StartStream(streamId, new OrderPlaced(streamId, "Live Customer", now));
            await session.SaveChangesAsync(Token);
        }

        await ProjectionsFixture.WaitForAsync(
            () => Task.FromResult(Fixture.LiveState.LastObservedAt(Fixture.Scope.StoreKey, Fixture.Scope.DatabaseId) is not null),
            "the shard state tracker to push a state",
            cancellationToken: Token);

        IReadOnlyDictionary<string, ShardState> latest =
            Fixture.LiveState.Latest(Fixture.Scope.StoreKey, Fixture.Scope.DatabaseId);

        latest.Should().NotBeEmpty();
        latest.Values.Should().AllSatisfy(state => state.ShardName.Should().NotBeNullOrWhiteSpace());

        // And the page reads it: at least one row says its numbers came from the tracker rather than from
        // the progression table.
        await ProjectionsFixture.WaitForAsync(
            async () =>
            {
                ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));
                return view.Progress.Any(x => x.IsLive);
            },
            "a progress row fed by the tracker",
            cancellationToken: Token);

        lease.Dispose();

        Fixture.LiveState.WatchCount.Should().Be(0, "the last page leaving detaches the observer");
    }

    /// <summary>
    /// The Overview's tiles read the same facts through a smaller shape, and "could not report" is a value
    /// rather than an exception.
    /// </summary>
    [PostgresFact]
    public async Task The_summary_carries_what_the_overview_tiles_need()
    {
        await WaitUntilCaughtUpAsync(DailySalesName);

        ProjectionSummary summary = await Fixture.UseAsync(service => service.GetSummaryAsync(Fixture.Scope, Token));

        summary.Error.Should().BeNull();
        summary.ProjectionCount.Should().Be(3);
        summary.AsyncProjectionCount.Should().Be(2);
        summary.Daemon.Hosting.Should().Be(DaemonHostingState.Hosted);
    }

    [PostgresFact]
    public async Task A_rebuild_names_the_tables_it_would_rewrite_and_the_events_it_would_replay()
    {
        RebuildScope scope = await Fixture.UseAsync(service => service.DescribeRebuildAsync(Fixture.Scope, DailySalesName, Token));

        scope.ProjectionName.Should().Be(DailySalesName);
        scope.EventsToReplay.Should().BeGreaterThan(0);
        scope.ShardNames.Should().NotBeEmpty();
        scope.TablesAffected.Should().Contain(x => x.Contains("mt_doc_dailysales", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------------

    private Task WaitUntilCaughtUpAsync(string projectionName) =>
        ProjectionsFixture.WaitForAsync(
            async () =>
            {
                ProjectionsView view = await Fixture.UseAsync(service => service.GetProjectionsAsync(Fixture.Scope, Token));
                ShardProgress? shard = view.Progress.FirstOrDefault(x => x.ProjectionName == projectionName);
                return shard is { HasProgressRow: true, Lag: 0, Sequence: > 0 };
            },
            $"{projectionName} to catch up with the high water mark",
            TimeSpan.FromMinutes(2),
            Token);

    /// <summary>
    /// Writes bookkeeping rows straight into <c>mt_event_progression</c>.
    /// </summary>
    /// <remarks>
    /// Raw SQL, in a test, deliberately: Marten writes <c>HighWaterAllocationFence</c> and
    /// <c>HighWaterStuckGap</c> only under high-water conditions a test cannot force, and
    /// <c>HighWaterMark:{tenant}</c> only under per-tenant high water. The studio's own rule - no SQL
    /// outside <c>Internal/Sql</c> - is about the shipped library; this is the fixture stating a database
    /// state, which is the only way to state this one.
    /// </remarks>
    private async Task WriteProgressionRowsAsync(IEnumerable<string> names, long sequence)
    {
        await using NpgsqlConnection connection = await OpenAsync();

        foreach (string name in names)
        {
            await using NpgsqlCommand command = connection.CreateCommand();

            command.CommandText =
                $"insert into {Fixture.EventSchema}.mt_event_progression (name, last_seq_id) values (@name, @seq) " +
                "on conflict (name) do update set last_seq_id = excluded.last_seq_id";

            command.Parameters.AddWithValue("name", name);
            command.Parameters.AddWithValue("seq", sequence);

            await command.ExecuteNonQueryAsync(Token);
        }
    }

    private async Task DeleteProgressionRowsAsync(IEnumerable<string> names)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand command = connection.CreateCommand();

        command.CommandText = $"delete from {Fixture.EventSchema}.mt_event_progression where name = ANY(@names)";
        command.Parameters.AddWithValue("names", names.ToArray());

        await command.ExecuteNonQueryAsync(Token);
    }

    private async Task<IReadOnlyList<string>> ProgressionNamesAsync()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand command = connection.CreateCommand();

        command.CommandText = $"select name from {Fixture.EventSchema}.mt_event_progression";

        List<string> names = [];

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>
    /// A connection of the test's own, opened from the same database the studio resolved.
    /// </summary>
    private async Task<NpgsqlConnection> OpenAsync()
    {
        NpgsqlConnection connection = (NpgsqlConnection) Fixture.Database.CreateConnection();
        await connection.OpenAsync(Token);
        return connection;
    }
}
