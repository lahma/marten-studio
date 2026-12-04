using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Aurora;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Postgres.Tests.Aurora;

/// <summary>
/// W5-AUR A8: the host's <see cref="IPostgresCapacitySource" /> is found in the container once, asked at most once per
/// database and instance per <c>HealthInterval</c> - one call however many ask at once - and given five seconds; null, a
/// timeout and an exception are each "unknown" for the interval, and an exception is event 9500, at Warning once in ten
/// minutes and at Debug in between.
/// </summary>
public sealed class CapacityReaderTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly PostgresPlatform Aurora = new(PostgresPlatformKind.AmazonAurora, "marker");

    private readonly NpgsqlDataSource dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=app;Username=app;Password=secret;Timeout=1");

    private readonly CapturingLoggerProvider logs = new();

    private readonly ManualTimeProvider clock = new(Start);

    private sealed class Source(Func<PostgresDatabaseRef, PostgresServerInfo, CancellationToken, ValueTask<PostgresComputeCapacity?>> answer) : IPostgresCapacitySource
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public List<(PostgresDatabaseRef Database, PostgresServerInfo Server)> Asked { get; } = [];

        public ValueTask<PostgresComputeCapacity?> GetCapacityAsync(PostgresDatabaseRef database, PostgresServerInfo server, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);

            lock (Asked)
            {
                Asked.Add((database, server));
            }

            return answer(database, server, cancellationToken);
        }
    }

    private sealed class Database(NpgsqlDataSource dataSource) : IStudioDatabase
    {
        public string Identity => "orders-db";

        public string Name => "orders";

        public string Server => "127.0.0.1:1";

        public System.Data.Common.DbDataSource? DataSource => dataSource;

        public System.Data.Common.DbConnection CreateConnection(StudioConnectionUsage usage) => dataSource.CreateConnection();
    }

    private ResolvedSource Resolved => new(
        new StudioScope("orders", "orders-db", null),
        new StudioSourceRegistration("orders", "Orders", StudioSourceKind.DataSource),
        new Database(dataSource));

    private static PostgresServerFacts Server(string? instance = "studio-test-instance-1") =>
        new(Start, 160004, "16.4", Aurora) { Instance = instance, InRecovery = false, StartedAt = Start.AddDays(-1) };

    private CapacityReader Reader(IPostgresCapacitySource? source, TimeSpan? timeout = null)
    {
        ServiceCollection services = new();

        if (source is not null)
        {
            services.AddSingleton(source);
        }

        return ReaderOver(services, timeout);
    }

    private CapacityReader ReaderOver(ServiceCollection services, TimeSpan? timeout = null)
    {
        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        PostgresOptions options = new() { HealthInterval = TimeSpan.FromSeconds(60) };

        return new CapacityReader(
            provider,
            PostgresSettings.Of(Options.Create(options)),
            new StudioLogThrottle(clock),
            logs.CreateFactory().CreateLogger<CapacityReader>(),
            clock)
        {
            Timeout = timeout ?? CapacityReader.DefaultTimeout,
        };
    }

    public void Dispose()
    {
        dataSource.Dispose();
        logs.Dispose();
    }

    [Fact]
    public void A_source_is_given_five_seconds()
    {
        CapacityReader.DefaultTimeout.Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task With_no_source_registered_the_capacity_is_unknown_and_nothing_is_asked()
    {
        CapacityReader reader = Reader(null);

        CapacityReading reading = await reader.GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);

        reading.Should().Be(new CapacityReading(null, Start, null, false));
        reader.SourceRegistered.Should().BeFalse();
        reader.Asked.Should().Be(0);
    }

    [Fact]
    public async Task A_reading_is_handed_on_with_the_database_and_the_instance_that_answered()
    {
        PostgresComputeCapacity capacity = PostgresComputeCapacity.AuroraServerlessV2(4.5, 0.5, 16, Start.AddMinutes(-1));
        Source source = new((_, _, _) => ValueTask.FromResult<PostgresComputeCapacity?>(capacity));

        CapacityReading reading = await Reader(source).GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);

        reading.Capacity.Should().BeSameAs(capacity);
        reading.Unknown.Should().BeNull();
        reading.IsAcu.Should().BeTrue();
        reading.Text.Should().Be("4.5 ACU (min 0.5, max 16), measured 2026-10-26 11:59:00 UTC");

        source.Asked.Should().ContainSingle();
        source.Asked[0].Database.Should().Be(new PostgresDatabaseRef("orders", "orders-db"));
        source.Asked[0].Server.Instance.Should().Be("studio-test-instance-1");
        source.Asked[0].Server.Platform.Should().Be(PostgresPlatformKind.AmazonAurora);
    }

    [Fact]
    public async Task A_null_answer_is_unknown_for_the_interval()
    {
        Source source = new((_, _, _) => ValueTask.FromResult<PostgresComputeCapacity?>(null));
        CapacityReader reader = Reader(source);

        CapacityReading reading = await reader.GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);

        reading.Capacity.Should().BeNull();
        reading.SourceRegistered.Should().BeTrue();
        reading.Unknown.Should().Be("the capacity source does not know this database");

        await reader.GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);
        source.Calls.Should().Be(1, "unknown is an answer, kept for the interval like any other");
        logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Information);
    }

    [Fact]
    public async Task A_source_past_its_timeout_is_unknown_and_nobody_waits_for_it_longer()
    {
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Source source = new(async (_, _, _) =>
        {
            // Ignores its token on purpose: the reader's own wait is what bounds it.
            await never.Task.Bounded();
            return null;
        });

        CapacityReading reading = await Reader(source, TimeSpan.FromMilliseconds(100)).GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);

        reading.Capacity.Should().BeNull();
        reading.Unknown.Should().Be("the capacity source took longer than 100 ms");
        logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Information, "a slow source is a value, said at Debug");
        never.SetResult();
    }

    [Fact]
    public async Task A_source_that_honours_its_token_is_cancelled_at_the_timeout()
    {
        CancellationToken handed = default;
        Source source = new(async (_, _, token) =>
        {
            handed = token;
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        });

        CapacityReading reading = await Reader(source, TimeSpan.FromMilliseconds(100)).GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);

        reading.Unknown.Should().StartWith("the capacity source took longer than");
        handed.IsCancellationRequested.Should().BeTrue("the token the source was handed fires at the timeout");
    }

    [Fact]
    public async Task Many_callers_at_once_share_one_ask()
    {
        TaskCompletionSource<PostgresComputeCapacity?> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Source source = new((_, _, _) => new ValueTask<PostgresComputeCapacity?>(release.Task));
        CapacityReader reader = Reader(source);

        int entered = 0;
        Task<CapacityReading>[] callers =
        [
            .. Enumerable.Range(0, 20).Select(_ => Task.Run(() =>
            {
                // GetAsync hands back its task once it has started the ask or joined it (StudioSnapshotCache's Lazy), so a
                // caller counted here is one the source is already holding.
                Task<CapacityReading> waiting = reader.GetAsync(Resolved, Server(), TestContext.Current.CancellationToken);
                Interlocked.Increment(ref entered);
                return waiting;
            })),
        ];

        // Released only once all twenty are waiting on the ask (W5-AUR-fix F8): a caller arriving after the release would
        // take the cached answer and prove nothing about the single flight.
        SpinWait.SpinUntil(() => Volatile.Read(ref entered) == callers.Length, TimeSpan.FromSeconds(10)).Should().BeTrue();
        source.Calls.Should().Be(1, "twenty callers are waiting and the source has been asked once");
        release.SetResult(PostgresComputeCapacity.Of(2, 1, 4, "vCPU", Start));

        CapacityReading[] readings = await Task.WhenAll(callers);

        source.Calls.Should().Be(1);
        readings.Should().OnlyContain(static x => x.Capacity != null && x.Capacity.Unit == "vCPU");
    }

    [Fact]
    public async Task Each_interval_and_each_instance_asks_again()
    {
        Source source = new((_, server, _) => ValueTask.FromResult<PostgresComputeCapacity?>(PostgresComputeCapacity.Of(1, 1, 1, server.Instance ?? "none", Start)));
        CapacityReader reader = Reader(source);
        CancellationToken token = TestContext.Current.CancellationToken;

        await reader.GetAsync(Resolved, Server(), token);
        await reader.GetAsync(Resolved, Server(), token);
        source.Calls.Should().Be(1);

        (await reader.GetAsync(Resolved, Server("studio-test-instance-2"), token)).Capacity!.Unit.Should().Be("studio-test-instance-2",
            "a failover to another instance is another capacity");
        source.Calls.Should().Be(2);

        clock.Advance(TimeSpan.FromSeconds(61));
        await reader.GetAsync(Resolved, Server(), token);
        source.Calls.Should().Be(3, "a new HealthInterval asks again");
    }

    [Fact]
    public async Task An_exception_is_unknown_and_event_9500_at_Warning_once_in_ten_minutes_and_Debug_between()
    {
        Source source = new((_, _, _) => throw new InvalidOperationException("CloudWatch said no"));
        CapacityReader reader = Reader(source);
        CancellationToken token = TestContext.Current.CancellationToken;

        CapacityReading reading = await reader.GetAsync(Resolved, Server(), token);

        reading.Capacity.Should().BeNull();
        reading.Unknown.Should().Be("the capacity source failed (InvalidOperationException)");

        clock.Advance(TimeSpan.FromMinutes(1));
        await reader.GetAsync(Resolved, Server(), token);

        clock.Advance(TimeSpan.FromMinutes(10));
        await reader.GetAsync(Resolved, Server(), token);

        source.Calls.Should().Be(3);
        logs.Entries.Where(static x => x.EventId.Id == 9500).Select(static x => x.Level)
            .Should().Equal(LogLevel.Warning, LogLevel.Debug, LogLevel.Warning);
        logs.Entries.Where(static x => x.EventId.Id == 9500).Should().OnlyContain(static x => !x.Message.Contains("CloudWatch said no", StringComparison.Ordinal),
            "the source's own words are the exception's, never the message");
    }

    /// <summary>
    /// W5-AUR-fix F4: only the reader's own five seconds are "took longer". A source's own <see cref="TimeoutException" /> - its
    /// SDK's HTTP timeout - and a cancellation of its own are failures like any other: event 9500.
    /// </summary>
    [Fact]
    public async Task A_sources_own_timeout_or_cancellation_is_a_failure_and_event_9500()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        CapacityReading timedOut = await Reader(new Source((_, _, _) => throw new TimeoutException("CloudWatch timed out"))).GetAsync(Resolved, Server(), token);
        timedOut.Unknown.Should().Be("the capacity source failed (TimeoutException)");

        CapacityReading cancelled = await Reader(new Source((_, _, _) => ValueTask.FromCanceled<PostgresComputeCapacity?>(new CancellationToken(canceled: true))))
            .GetAsync(Resolved, Server("studio-test-instance-2"), token);
        cancelled.Unknown.Should().StartWith("the capacity source failed (", "the reader's own token did not fire").And.NotContain("took longer");

        logs.Entries.Where(static x => x.EventId.Id == 9500).Should().HaveCount(2);
    }

    /// <summary>
    /// W5-AUR-fix F4: a source the container cannot hand over - one registered scoped, resolved from the root, or one whose
    /// construction throws - is said once as event 9500 and read as no source, so nothing that asks for the capacity fails.
    /// </summary>
    [Fact]
    public async Task A_source_the_container_cannot_build_is_no_source_and_event_9500_once()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        ServiceCollection throwing = new();
        throwing.AddSingleton<IPostgresCapacitySource>(_ => throw new NotSupportedException("no credentials"));
        CapacityReader reader = ReaderOver(throwing);

        CapacityReading reading = await reader.GetAsync(Resolved, Server(), token);
        reader.SourceRegistered.Should().BeFalse();
        await reader.GetAsync(Resolved, Server(), token);

        reading.Should().Be(new CapacityReading(null, Start, null, false));
        logs.Entries.Where(static x => x.EventId.Id == 9500).Should().ContainSingle("the container is asked once, and the answer kept")
            .Which.Level.Should().Be(LogLevel.Warning);

        ServiceCollection scoped = new();
        scoped.AddScoped<IPostgresCapacitySource>(_ => new Source((_, _, _) => ValueTask.FromResult<PostgresComputeCapacity?>(null)));
        CapacityReader fromRoot = ReaderOver(scoped);

        (await fromRoot.GetAsync(Resolved, Server(), token)).SourceRegistered.Should().BeFalse("a scoped source cannot be resolved from the root container");
        logs.Entries.Where(static x => x.EventId.Id == 9500).Should().HaveCount(2);
    }
}
