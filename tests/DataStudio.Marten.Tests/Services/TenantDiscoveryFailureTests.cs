using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Support;

using Marten;
using Marten.Storage;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// #215, the states tier 3 can end in that need no database: a failed read is <see cref="TenantListSource.Failed" /> and never "off", it is empty and complete so that no typed tenant
/// is accepted, it is cached like an answer, and it is the one event 9219 through the shared throttle. The states that need a table to exist or not are in the live suite
/// (<c>TenantDiscoveryLiveTests</c>), where the database is real.
/// </summary>
public class TenantDiscoveryFailureTests
{
    private const string Unreachable = "Host=tenant-failure.invalid;Database=none;Username=u;Password=p";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class ConjoinedNote
    {
        public Guid Id { get; set; }
    }

    private sealed class PlainNote
    {
        public Guid Id { get; set; }
    }

    private static DocumentStore Conjoined()
    {
        StoreOptions options = new();
        options.Connection(Unreachable);
        options.Schema.For<ConjoinedNote>().MultiTenanted();

        return new DocumentStore(options);
    }

    private static TenantDiscovery Create(MartenOptions options, CapturingLoggerProvider logs, FakeTimeProvider clock) =>
        new(Options.Create(options), logs.CreateFactory().CreateLogger<TenantDiscovery>(), clock, new StudioLogThrottle(clock));

    [Fact]
    public async Task A_read_that_throws_is_Failed_and_empty_and_complete_so_that_no_typed_tenant_is_accepted()
    {
        await using DocumentStore store = Conjoined();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        CapturingLoggerProvider logs = new();

        TenantList tenants = await Create(new MartenOptions(), logs, clock).DiscoverAsync("default", store, database, [database], Token);

        tenants.Should().BeSameAs(TenantList.Failed);
        tenants.Source.Should().Be(TenantListSource.Failed);
        tenants.Ids.Should().BeEmpty();
        tenants.IsTruncated.Should().BeFalse("a failure is not an incomplete list: the box that takes any id is only for a list that is known to be cut");
        TenantList.IsAcceptable(tenants, "x").Should().BeFalse("a failure never lifts the check");
        TenantList.IsAcceptable(tenants, null).Should().BeTrue("all tenants is always acceptable");
    }

    [Fact]
    public async Task The_failure_is_event_9219_a_Warning_the_first_time_and_Debug_after_and_a_failure_is_cached_like_an_answer()
    {
        await using DocumentStore store = Conjoined();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        CapturingLoggerProvider logs = new();
        TenantDiscovery discovery = Create(new MartenOptions(), logs, clock);

        TenantList first = await discovery.DiscoverAsync("default", store, database, [database], Token);

        logs.Entries.Where(static x => x.EventId.Id == 9219).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);

        clock.Advance(TimeSpan.FromSeconds(30));
        TenantList again = await discovery.DiscoverAsync("default", store, database, [database], Token);

        again.Should().BeSameAs(first);
        logs.Entries.Where(static x => x.EventId.Id == 9219).Should().ContainSingle("a broken database is not read again on every render, so it is not logged again either");

        // The selector's refresh forgets it; the read is made again and, inside the throttle's window, is Debug.
        discovery.Invalidate();
        _ = await discovery.DiscoverAsync("default", store, database, [database], Token);

        logs.Entries.Where(static x => x.EventId.Id == 9219).Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
    }

    [Fact]
    public async Task A_cached_failure_is_read_again_once_the_minute_has_passed()
    {
        await using DocumentStore store = Conjoined();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        CapturingLoggerProvider logs = new();
        TenantDiscovery discovery = Create(new MartenOptions(), logs, clock);

        _ = await discovery.DiscoverAsync("default", store, database, [database], Token);
        clock.Advance(TimeSpan.FromSeconds(61));
        _ = await discovery.DiscoverAsync("default", store, database, [database], Token);

        logs.Entries.Count(static x => x.EventId.Id == 9219).Should().Be(2);
    }

    [Fact]
    public async Task A_cancellation_is_not_a_failure_and_is_not_cached()
    {
        await using DocumentStore store = Conjoined();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        CapturingLoggerProvider logs = new();
        TenantDiscovery discovery = Create(new MartenOptions(), logs, clock);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        Func<Task> ask = async () => await discovery.DiscoverAsync("default", store, database, [database], cancelled.Token);

        await ask.Should().ThrowAsync<OperationCanceledException>();
        logs.Entries.Should().NotContain(static x => x.EventId.Id == 9219);
    }

    [Fact]
    public async Task Discovery_switched_off_is_still_Unavailable_and_no_table_to_read_is_still_Unavailable_and_neither_connects()
    {
        FakeTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        CapturingLoggerProvider logs = new();

        await using (DocumentStore store = Conjoined())
        {
            IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
            TenantList off = await Create(new MartenOptions { DiscoverTenantIds = false }, logs, clock).DiscoverAsync("default", store, database, [database], Token);

            off.Should().BeSameAs(TenantList.Unavailable);
        }

        StoreOptions plain = new();
        plain.Connection(Unreachable);
        plain.Schema.For<PlainNote>();
        await using (DocumentStore store = new(plain))
        {
            IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
            TenantList none = await Create(new MartenOptions(), logs, clock).DiscoverAsync("default", store, database, [database], Token);

            none.Should().BeSameAs(TenantList.Unavailable, "the options name no tenanted table at all");
        }

        logs.Entries.Should().NotContain(static x => x.EventId.Id == 9219, "neither state is a failure");
    }
}
