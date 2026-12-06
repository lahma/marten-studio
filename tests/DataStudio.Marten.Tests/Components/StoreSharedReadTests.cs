using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// What the Overview's health tile and region share (REVIEW-3E findings 3 and 5): one read for both on a tick, a read again only once the interval has passed, and a read at once for the visitor's
/// Refresh (<c>Reload</c>) or a Retry.
/// </summary>
public class StoreSharedReadTests
{
    private static readonly StudioScope A = new("default", "db.a", null);
    private static readonly StudioScope B = new("default", "db.b", null);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }

    private static Task<object> Reading() => Task.FromResult(new object());

    [Fact]
    public async Task Two_instances_on_one_tick_make_one_read()
    {
        StoreSharedRead shared = new(new Clock());

        object tile = await shared.ReadAsync(A, 1, 0, Interval, Reading);
        object region = await shared.ReadAsync(A, 1, 0, Interval, Reading);

        shared.Started.Should().Be(1);
        region.Should().BeSameAs(tile);
    }

    [Fact]
    public async Task A_tick_inside_the_interval_reads_nothing_and_a_tick_after_it_reads_once_for_both()
    {
        Clock clock = new();
        StoreSharedRead shared = new(clock);
        await shared.ReadAsync(A, 1, 0, Interval, Reading);

        clock.Advance(TimeSpan.FromSeconds(5));
        await shared.ReadAsync(A, 2, 0, Interval, Reading);
        await shared.ReadAsync(A, 2, 0, Interval, Reading);
        shared.Started.Should().Be(1, "the report is not older than the interval");

        clock.Advance(TimeSpan.FromSeconds(60));
        await shared.ReadAsync(A, 3, 0, Interval, Reading);
        await shared.ReadAsync(A, 3, 0, Interval, Reading);
        shared.Started.Should().Be(2, "one read for the tile and the region, however many instances ask");
    }

    [Fact]
    public async Task A_reload_reads_at_once_whatever_the_interval()
    {
        StoreSharedRead shared = new(new Clock());
        await shared.ReadAsync(A, 1, 0, Interval, Reading);

        await shared.ReadAsync(A, 2, 1, Interval, Reading);
        await shared.ReadAsync(A, 2, 1, Interval, Reading);

        shared.Started.Should().Be(2, "the visitor's Refresh is not a tick, and both parts join the one read it started");
    }

    [Fact]
    public async Task Another_scope_and_a_retry_each_read_again()
    {
        StoreSharedRead shared = new(new Clock());
        await shared.ReadAsync(A, 1, 0, Interval, Reading);

        await shared.ReadAsync(B, 1, 0, Interval, Reading);
        shared.Started.Should().Be(2, "another database is another report");

        await shared.ReadAsync(B, 1, 0, Interval, Reading, force: true);
        shared.Started.Should().Be(3, "a Retry is never answered with the read that failed");
    }

    /// <summary>REVIEW-3F finding 1: the instance that started a read is disposed (its token cancels it), and the other must not be handed that cancelled read for as long as the interval holds.</summary>
    [Fact]
    public async Task A_cancelled_read_is_not_handed_to_the_next_instance()
    {
        StoreSharedRead shared = new(new Clock());
        using CancellationTokenSource disposed = new();
        TaskCompletionSource<object> first = new();
        Task<object> cancelled = shared.ReadAsync(A, 1, 0, Interval, () => first.Task.WaitAsync(disposed.Token));
        await disposed.CancelAsync();
        (await Task.WhenAny(cancelled)).IsCanceled.Should().BeTrue("the premise: the first instance's read was cancelled");

        object answer = await shared.ReadAsync(A, 1, 0, Interval, Reading);

        shared.Started.Should().Be(2, "a cancelled read answers nobody");
        answer.Should().NotBeNull();
    }
}
