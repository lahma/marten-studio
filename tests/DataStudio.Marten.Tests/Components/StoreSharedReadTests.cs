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

    private static Func<Task<int>> Reading(int[] counter) => () => Task.FromResult(++counter[0]);

    [Fact]
    public async Task Two_instances_on_one_tick_make_one_read()
    {
        StoreSharedRead shared = new(new Clock());
        int[] reads = [0];

        int tile = await shared.ReadAsync(A, 1, 0, Interval, Reading(reads));
        int region = await shared.ReadAsync(A, 1, 0, Interval, Reading(reads));

        reads[0].Should().Be(1);
        region.Should().Be(tile);
    }

    [Fact]
    public async Task A_tick_inside_the_interval_reads_nothing_and_a_tick_after_it_reads_once_for_both()
    {
        Clock clock = new();
        StoreSharedRead shared = new(clock);
        int[] reads = [0];
        await shared.ReadAsync(A, 1, 0, Interval, Reading(reads));

        clock.Advance(TimeSpan.FromSeconds(5));
        await shared.ReadAsync(A, 2, 0, Interval, Reading(reads));
        await shared.ReadAsync(A, 2, 0, Interval, Reading(reads));
        reads[0].Should().Be(1, "the report is not older than the interval");

        clock.Advance(TimeSpan.FromSeconds(60));
        await shared.ReadAsync(A, 3, 0, Interval, Reading(reads));
        await shared.ReadAsync(A, 3, 0, Interval, Reading(reads));
        reads[0].Should().Be(2, "one read for the tile and the region, however many instances ask");
    }

    [Fact]
    public async Task A_reload_reads_at_once_whatever_the_interval()
    {
        StoreSharedRead shared = new(new Clock());
        int[] reads = [0];
        await shared.ReadAsync(A, 1, 0, Interval, Reading(reads));

        await shared.ReadAsync(A, 2, 1, Interval, Reading(reads));
        await shared.ReadAsync(A, 2, 1, Interval, Reading(reads));

        reads[0].Should().Be(2, "the visitor's Refresh is not a tick, and both parts join the one read it started");
    }

    [Fact]
    public async Task Another_scope_and_a_retry_each_read_again()
    {
        StoreSharedRead shared = new(new Clock());
        int[] reads = [0];
        await shared.ReadAsync(A, 1, 0, Interval, Reading(reads));

        await shared.ReadAsync(B, 1, 0, Interval, Reading(reads));
        reads[0].Should().Be(2, "another database is another report");

        await shared.ReadAsync(B, 1, 0, Interval, Reading(reads), force: true);
        reads[0].Should().Be(3, "a Retry is never answered with the read that failed");
    }
}
