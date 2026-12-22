using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Configuration;
using DataStudio.Marten.Services.Health;
using DataStudio.Marten.Services.Health.Checks;
using DataStudio.Marten.Tests.Events;
using DataStudio.Marten.Tests.Sql;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;

using JasperFx.Events.Projections;

using Marten;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using static DataStudio.Marten.Tests.Health.HighWaterPinnedCheckTests;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// What D05 reads, and when: the position of a remembered shard's row, only where a shard is remembered and has a row of its own,
/// and never at the cost of what the daemon in this process says. The store is never connected to: what a sweep would share is put
/// in its memo.
/// </summary>
public class ShardFailedOrPausedGatherTests
{
    private const string Shard = "Tracker:All";

    private static readonly DaemonInProcess PausedHere = DaemonInProcess.NotHosted with
    {
        Hosting = DaemonHostingState.Hosted,
        IsRunning = true,
        Agents = [new DaemonAgentFact(Shard, "Paused", "ApplyEvent", "boom", Now - TimeSpan.FromSeconds(3), 40, 41, "item_added")],
    };

    /// <summary>A store without the extended tracking, which Marten 10 turns on by default: only the daemon here says a shard has stopped.</summary>
    private static DocumentStore Store(Action<StoreOptions>? configure = null) => DocumentStore.For(options =>
    {
        options.Connection(SqlTestStore.Unreachable);
        options.Events.EnableExtendedProgressionTracking = false;
        options.Projections.Add(new FlowTrackerProjection(), ProjectionLifecycle.Async);
        configure?.Invoke(options);
    });

    /// <summary>A sweep's context over <paramref name="store" />, with the daemon in this process holding the shard paused at 40.</summary>
    private static async Task<HealthCheckContext> ContextAsync(DocumentStore store, IServiceProvider services)
    {
        HealthCheckContext context = new(
            new ResolvedScope(
                new StudioScope("default", string.Empty, null),
                new MartenStoreRegistration("default", "Default", typeof(IDocumentStore)),
                store,
                store.Storage.Database),
            MartenSettings.Of(new MartenOptions()),
            MartenHealthRuntime.Current,
            services,
            new HealthSqlRunner(
                new HealthConnection(MartenSourceDatabase.Of(store.Storage.Database)),
                new ReadOnlySqlOptions(),
                null),
            Now,
            new HealthSweepMemo(),
            CancellationToken.None);

        await context.Shared(DaemonInProcess.SharedKey, static _ => Task.FromResult(PausedHere));

        return context;
    }

    private static ServiceProvider Services() => new ServiceCollection().AddSingleton(new HealthHistory()).BuildServiceProvider();

    /// <summary>Records, as an earlier sweep of the same database would have, that the shard failed at 40.</summary>
    private static void Remember(HealthCheckContext context) =>
        context.Services.GetRequiredService<HealthHistory>().Append(
            context.StoreKey,
            HealthHistory.RingOf(context.DatabaseId, HealthSweepKind.Regular),
            new HealthSample(Now - TimeSpan.FromMinutes(1), new Dictionary<string, double> { [DaemonSeries.ShardFailedAt(Shard)] = 40 })
            {
                Gates = new Dictionary<string, HealthGate> { [DaemonSeries.ShardFailedAt(Shard)] = HealthGate.Database },
            }).Should().BeTrue();

    private static Task<EventStoreRelations> ShapeIsAsync(HealthCheckContext context, params string[] progressionColumns)
    {
        EventStoreRelation progression = new("mt_event_progression", "r", progressionColumns, 0);

        return context.Shared(EventHealth.ShapeKey, _ => Task.FromResult(new EventStoreRelations(
            context.StoreOptions.Events.DatabaseSchemaName,
            new Dictionary<string, EventStoreRelation>(StringComparer.Ordinal) { [progression.Name] = progression })));
    }

    /// <summary>Puts a failed read of the shards' rows in the sweep's memo, as a role with no SELECT on the table leaves it.</summary>
    private static async Task RowsFailAsync(HealthCheckContext context)
    {
        Func<Task> read = () => context.Shared<IReadOnlyList<DaemonShardRow>>(
            DaemonShardRow.SharedKey(context.StoreOptions.Events.DatabaseSchemaName),
            static _ => throw new NpgsqlException("permission denied for table mt_event_progression"));

        await read.Should().ThrowAsync<NpgsqlException>();
    }

    [Fact]
    public async Task Nothing_remembered_reads_no_row()
    {
        using DocumentStore store = Store();
        await using ServiceProvider services = Services();
        HealthCheckContext context = await ContextAsync(store, services);

        ShardFailedOrPausedFacts facts = await new ShardFailedOrPausedCheck().GatherAsync(context, CancellationToken.None);

        facts.Configuration.AsyncShards.Should().Equal([Shard], "the store runs the shard the other tests remember");
        facts.Remembered.Should().BeEmpty();
        facts.RowPositions.Should().BeEmpty();
        context.Sql.Statements.Should().BeEmpty("the store writes no extended tracking, and no shard's position is wanted");
    }

    [Fact]
    public async Task A_remembered_shards_position_is_its_rows_and_0_where_it_has_none()
    {
        using DocumentStore store = Store();
        await using ServiceProvider services = Services();
        string rows = DaemonShardRow.SharedKey(store.Options.Events.DatabaseSchemaName);

        foreach ((DaemonShardRow[] standing, long expected) in new (DaemonShardRow[], long)[] { ([new DaemonShardRow(Shard, 55, Now)], 55), ([], 0) })
        {
            HealthCheckContext context = await ContextAsync(store, services);
            services.GetRequiredService<HealthHistory>().Forget(context.StoreKey, context.DatabaseId);
            Remember(context);
            await ShapeIsAsync(context, "name", "last_seq_id", "last_updated");
            await context.Shared<IReadOnlyList<DaemonShardRow>>(rows, _ => Task.FromResult<IReadOnlyList<DaemonShardRow>>(standing));

            ShardFailedOrPausedFacts facts = await new ShardFailedOrPausedCheck().GatherAsync(context, CancellationToken.None);

            facts.Remembered.Should().Equal(Shard);
            facts.RowPositions.Should().Equal(new Dictionary<string, long> { [Shard] = expected });
            facts.Rows.Should().BeNull("the store writes no extended tracking");
        }
    }

    [Fact]
    public async Task A_store_that_partitions_its_events_by_tenant_reads_no_row_for_a_remembered_shard()
    {
        using DocumentStore store = Store(static options =>
        {
            options.Events.TenancyStyle = JasperFx.MultiTenancy.TenancyStyle.Conjoined;
            options.Events.UseTenantPartitionedEvents = true;
        });
        await using ServiceProvider services = Services();
        HealthCheckContext context = await ContextAsync(store, services);
        Remember(context);

        ShardFailedOrPausedFacts facts = await new ShardFailedOrPausedCheck().GatherAsync(context, CancellationToken.None);

        facts.Remembered.Should().Equal(Shard);
        facts.RowPositions.Should().BeEmpty("such a store has a row for each tenant and none for the shard");
        context.Sql.Statements.Should().BeEmpty();
    }

    /// <summary>The shard is still paused, whatever the studio's role may read: the check says so rather than "not checked".</summary>
    [Fact]
    public async Task A_failed_read_of_the_rows_keeps_what_the_daemon_here_says()
    {
        using DocumentStore store = Store();
        await using ServiceProvider services = Services();
        HealthCheckContext context = await ContextAsync(store, services);
        Remember(context);
        await ShapeIsAsync(context, "name", "last_seq_id", "last_updated");
        await RowsFailAsync(context);

        ShardFailedOrPausedCheck check = new();
        ShardFailedOrPausedFacts facts = await check.GatherAsync(context, CancellationToken.None);

        facts.Remembered.Should().Equal(Shard);
        facts.RowPositions.Should().BeEmpty();
        check.Evaluate(facts, HealthEvaluation.At(Now)).Findings.Should().ContainSingle().Which.Subject.Should().Be(Shard);
        check.Sample(facts).Should().Contain(
            new HealthSamplePart(DaemonSeries.AgentPosition(Shard), 40), "the agent here still says where the shard stands");
    }

    /// <summary>Under the extended tracking the rows are a source of their own, so a sweep that cannot read the store says so.</summary>
    [Fact]
    public async Task With_the_extended_tracking_a_failed_read_still_fails_the_check()
    {
        using DocumentStore store = Store(static options => options.Events.EnableExtendedProgressionTracking = true);
        await using ServiceProvider services = Services();
        HealthCheckContext context = await ContextAsync(store, services);
        Remember(context);

        Func<Task> shape = () => context.Shared<EventStoreRelations>(
            EventHealth.ShapeKey, static _ => throw new NpgsqlException("the connection was lost"));
        await shape.Should().ThrowAsync<NpgsqlException>();

        Func<Task> gather = () => new ShardFailedOrPausedCheck().GatherAsync(context, CancellationToken.None);

        await gather.Should().ThrowAsync<NpgsqlException>();
    }
}
