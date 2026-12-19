using DataStudio.Postgres.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The shared snapshots (D10, D57): one value per key per refresh interval, one read in flight per key whatever the number of circuits, and a failed read never cached past the next ask.</summary>
public class WolverineSnapshotCacheTests
{
    private static (WolverineSnapshotCache Cache, ManualTimeProvider Clock, FakeShellSettings Settings) Make()
    {
        ManualTimeProvider clock = new();
        FakeShellSettings settings = new() { RefreshInterval = TimeSpan.FromSeconds(5) };

        return (new WolverineSnapshotCache(settings, clock), clock, settings);
    }

    [Fact]
    public async Task One_read_serves_every_ask_inside_the_interval_and_a_later_ask_reads_again()
    {
        (WolverineSnapshotCache cache, ManualTimeProvider clock, _) = Make();
        int reads = 0;
        Task<WolverineReadResult<int>> Load() => Task.FromResult(WolverineReadResult<int>.Success(Interlocked.Increment(ref reads)));

        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(1);
        clock.Advance(TimeSpan.FromSeconds(4));
        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(1);
        clock.Advance(TimeSpan.FromSeconds(2));
        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(2, "the value is older than the refresh interval");

        reads.Should().Be(2);
    }

    [Fact]
    public async Task A_key_is_its_own_and_the_interval_is_read_live()
    {
        (WolverineSnapshotCache cache, ManualTimeProvider clock, FakeShellSettings settings) = Make();
        int reads = 0;
        Task<WolverineReadResult<int>> Load() => Task.FromResult(WolverineReadResult<int>.Success(Interlocked.Increment(ref reads)));

        await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken);
        await cache.GetAsync("counts", "b", Load, TestContext.Current.CancellationToken);
        reads.Should().Be(2);

        settings.RefreshInterval = TimeSpan.FromSeconds(1);
        clock.Advance(TimeSpan.FromSeconds(2));
        await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken);
        reads.Should().Be(3);
        cache.Count.Should().Be(2);
    }

    [Fact]
    public async Task Many_circuits_asking_at_once_share_one_read_in_flight()
    {
        (WolverineSnapshotCache cache, _, _) = Make();
        TaskCompletionSource<WolverineReadResult<int>> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;

        Task<WolverineReadResult<int>> Load()
        {
            Interlocked.Increment(ref reads);
            return release.Task;
        }

        Task<WolverineReadResult<int>>[] asks = [.. Enumerable.Range(0, 20).Select(_ => cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken))];

        release.SetResult(WolverineReadResult<int>.Success(42));
        WolverineReadResult<int>[] results = await Task.WhenAll(asks);

        reads.Should().Be(1);
        results.Should().OnlyContain(static x => x.Value == 42);
    }

    [Fact]
    public async Task A_caller_that_leaves_abandons_its_wait_and_not_the_read_others_wait_on()
    {
        (WolverineSnapshotCache cache, _, _) = Make();
        TaskCompletionSource<WolverineReadResult<int>> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource leaving = new();

        Task<WolverineReadResult<int>> leaver = cache.GetAsync("counts", "a", () => release.Task, leaving.Token);
        Task<WolverineReadResult<int>> stayer = cache.GetAsync("counts", "a", () => release.Task, TestContext.Current.CancellationToken);

        await leaving.CancelAsync();
        await FluentActions.Awaiting(() => leaver).Should().ThrowAsync<OperationCanceledException>();

        release.SetResult(WolverineReadResult<int>.Success(9));
        (await stayer).Value.Should().Be(9);
    }

    [Fact]
    public async Task A_failed_read_is_not_kept_past_the_next_ask()
    {
        (WolverineSnapshotCache cache, _, _) = Make();
        int reads = 0;

        Task<WolverineReadResult<int>> Load() => Task.FromResult(++reads == 1 ? WolverineReadResult<int>.Failed(WolverineReadFailure.Unreachable) : WolverineReadResult<int>.Success(5));

        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Failure.Should().Be(WolverineReadFailure.Unreachable);
        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(5, "the failure was not cached: this ask read again, inside the interval");
        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(5);

        reads.Should().Be(2);
    }

    [Fact]
    public async Task A_read_that_throws_is_not_kept_either()
    {
        (WolverineSnapshotCache cache, _, _) = Make();
        int reads = 0;

        Task<WolverineReadResult<int>> Load() => ++reads == 1 ? throw new InvalidOperationException("boom") : Task.FromResult(WolverineReadResult<int>.Success(3));

        await FluentActions.Awaiting(() => cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Should().ThrowAsync<InvalidOperationException>();
        (await cache.GetAsync("counts", "a", Load, TestContext.Current.CancellationToken)).Value.Should().Be(3);
    }

    [Fact]
    public async Task Two_kinds_of_read_of_one_store_are_two_values_and_never_each_others()
    {
        (WolverineSnapshotCache cache, _, _) = Make();
        int counts = 0;
        int stuck = 0;

        // The same store, two kinds, two types: one key per store would hand the string to the int and fail on the cast.
        WolverineReadResult<int> first = await cache.GetAsync("counts", "a", () => Task.FromResult(WolverineReadResult<int>.Success(Interlocked.Increment(ref counts))), TestContext.Current.CancellationToken);
        WolverineReadResult<string> second = await cache.GetAsync("stuck", "a", () => Task.FromResult(WolverineReadResult<string>.Success("stuck " + Interlocked.Increment(ref stuck))), TestContext.Current.CancellationToken);
        WolverineReadResult<int> again = await cache.GetAsync("counts", "a", () => Task.FromResult(WolverineReadResult<int>.Success(Interlocked.Increment(ref counts))), TestContext.Current.CancellationToken);

        first.Value.Should().Be(1);
        second.Value.Should().Be("stuck 1");
        again.Value.Should().Be(1, "the counts of the store are served from the counts' own entry");
        (counts, stuck, cache.Count).Should().Be((1, 1, 2));
    }
}
