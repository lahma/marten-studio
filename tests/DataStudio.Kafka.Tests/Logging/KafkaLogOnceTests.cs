using DataStudio.Kafka.Core.Logging;

namespace DataStudio.Kafka.Tests.Logging;

/// <summary>
/// <see cref="KafkaLogOnce" /> answers "first" to exactly one of any number of concurrent callers for a key: two reads that fail together
/// (a group description and a group offsets read while the broker is away) must write one Warning 9654, not two. It never holds more than
/// <see cref="KafkaLogOnce.MaxKeys" /> per-resource keys and never evicts a per-cluster one, and a key inside its window is answered without taking the lock.
/// </summary>
public class KafkaLogOnceTests
{
    private const int Threads = 32;
    private const int Keys = 300;

    /// <summary>Fewer keys than the cap, so that none is ever evicted and each answers "first" exactly once per window.</summary>
    private const int KeysBelowCap = 1_000;

    /// <summary>The room left under the cap when the threads start, so that they reach it while they are acquiring.</summary>
    private const int RoomUnderCap = 400;

    /// <summary>The keys the threads ask for together: <see cref="RoomUnderCap" /> fill the helper and each of the rest evicts. Every key is a meeting of all the threads, which is what the test's time goes to.</summary>
    private const int KeysAcrossCap = 4_000;

    /// <summary>Fresh keys that arrive at a full helper whose every key has expired, fewer than the cap.</summary>
    private const int FreshKeys = 1_000;

    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void Exactly_one_of_many_concurrent_callers_is_first_for_a_key_and_exactly_one_again_after_the_window()
    {
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        int[] firstWindow = RunRound(once, "first|");

        // The window has passed: the keys are loggable again, and again exactly once each.
        clock.Advance(KafkaLogOnce.Window);
        int[] secondWindow = RunRound(once, "first|");

        // A key within its window stays quiet for every caller.
        int[] quiet = RunRound(once, "first|");

        for (int key = 0; key < Keys; key++)
        {
            firstWindow[key].Should().Be(1, $"key {key} is new, so exactly one of {Threads} concurrent callers is first");
            secondWindow[key].Should().Be(1, $"key {key}'s window has passed, so exactly one of {Threads} concurrent callers is first again");
            quiet[key].Should().Be(0, $"key {key} was logged a moment ago");
        }
    }

    [Fact]
    public void Exactly_one_caller_is_first_for_a_key_while_the_first_new_key_at_a_full_helper_drops_every_expired_one()
    {
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        for (int round = 0; round < 5; round++)
        {
            // The helper is filled to the cap by one thread (a later round starts from what the last round left, which the advance expires),
            // and then every key in it expires at once.
            clock.Advance(KafkaLogOnce.Window);

            for (int key = 0; key < KafkaLogOnce.MaxKeys; key++)
            {
                once.ShouldLog("seed|" + key, KafkaLogKeyKind.Resource).Should().BeTrue($"key seed|{key} is new or expired in round {round}");
            }

            once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys);
            clock.Advance(KafkaLogOnce.Window);

            // Every thread walks every fresh key from a start of its own and with nothing keeping them in step: the first fresh key to arrive finds
            // the helper full and drops all the expired seeds while the others are reading, updating or adding fresh keys; whichever way it falls,
            // each fresh key is answered true exactly once, and fewer than MaxKeys of them are live, so none is evicted.
            int[] firsts = new int[FreshKeys];

            RunThreads(index =>
            {
                for (int step = 0; step < FreshKeys; step++)
                {
                    int key = (index * (FreshKeys / Threads) + step) % FreshKeys;

                    if (once.ShouldLog("fresh|" + key, KafkaLogKeyKind.Resource))
                    {
                        Interlocked.Increment(ref firsts[key]);
                    }
                }
            });

            for (int key = 0; key < FreshKeys; key++)
            {
                firsts[key].Should().Be(1, $"key fresh|{key} is new, so exactly one of {Threads} concurrent callers is first (round {round})");
            }

            once.ResourceCount.Should().Be(FreshKeys, "the seeds were all expired when the first fresh key needed room, and were all dropped");
        }
    }

    [Fact]
    public void Exactly_one_of_many_concurrent_callers_is_first_for_each_of_the_keys_below_the_cap_and_none_is_first_again_inside_the_window()
    {
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        int[] first = RunRound(once, "below|", KeysBelowCap);
        int[] again = RunRound(once, "below|", KeysBelowCap);

        for (int key = 0; key < KeysBelowCap; key++)
        {
            first[key].Should().Be(1, $"key {key} is new and never evicted, so exactly one of {Threads} concurrent callers is first");
            again[key].Should().Be(0, $"key {key} is inside its window and was never evicted");
        }

        once.ResourceCount.Should().Be(KeysBelowCap);
    }

    [Fact]
    public void The_helper_never_holds_more_than_the_cap_inside_one_window_and_evicts_the_oldest_keys()
    {
        const int Extra = 500;
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);
        int total = KafkaLogOnce.MaxKeys + Extra;

        for (int key = 0; key < total; key++)
        {
            // A tick a key, so that "the oldest" is defined; all of them far inside one window.
            clock.Advance(TimeSpan.FromTicks(1));
            once.ShouldLog("cap|" + key, KafkaLogKeyKind.Resource).Should().BeTrue($"key cap|{key} is new");
            once.ResourceCount.Should().BeLessThanOrEqualTo(KafkaLogOnce.MaxKeys, $"after key cap|{key}");
        }

        once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys, $"{total} distinct keys were logged inside one window");

        // The newest keys are all still remembered (and asking about one changes nothing).
        for (int key = Extra; key < total; key++)
        {
            once.ShouldLog("cap|" + key, KafkaLogKeyKind.Resource).Should().BeFalse($"key cap|{key} is one of the newest {KafkaLogOnce.MaxKeys} and inside its window");
        }

        // The oldest were evicted, and err on the side of one more line: each is first again.
        for (int key = 0; key < Extra; key++)
        {
            once.ShouldLog("cap|" + key, KafkaLogKeyKind.Resource).Should().BeTrue($"key cap|{key} was the oldest and was evicted before its window ended");
        }

        once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys);
    }

    [Fact]
    public void A_new_key_at_the_cap_drops_the_expired_keys_and_no_live_one()
    {
        const int Old = 600;
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        for (int key = 0; key < Old; key++)
        {
            clock.Advance(TimeSpan.FromTicks(1));
            once.ShouldLog("old|" + key, KafkaLogKeyKind.Resource).Should().BeTrue();
        }

        clock.Advance(KafkaLogOnce.Window);

        int live = KafkaLogOnce.MaxKeys - Old;

        for (int key = 0; key < live; key++)
        {
            clock.Advance(TimeSpan.FromTicks(1));
            once.ShouldLog("live|" + key, KafkaLogKeyKind.Resource).Should().BeTrue();
        }

        once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys, "the cap is reached with the old keys expired and the live keys inside their window");

        once.ShouldLog("new", KafkaLogKeyKind.Resource).Should().BeTrue();
        once.ResourceCount.Should().Be(live + 1, "the new key took the room of every expired key, and of nothing else");

        for (int key = 0; key < live; key++)
        {
            once.ShouldLog("live|" + key, KafkaLogKeyKind.Resource).Should().BeFalse($"key live|{key} was inside its window and must not have been evicted");
        }

        once.ShouldLog("new", KafkaLogKeyKind.Resource).Should().BeFalse();
        once.ShouldLog("old|0", KafkaLogKeyKind.Resource).Should().BeTrue("an expired key was dropped and is first again");
    }

    [Fact]
    public void Threads_that_go_past_the_cap_together_never_push_the_count_past_it_and_exactly_one_is_first_for_each_key()
    {
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        for (int key = 0; key < KafkaLogOnce.MaxKeys - RoomUnderCap; key++)
        {
            once.ShouldLog("before|" + key, KafkaLogKeyKind.Resource).Should().BeTrue();
        }

        int[] firsts = new int[KeysAcrossCap];
        int highest = 0;
        object observed = new();
        using Barrier barrier = new(Threads);
        using CancellationTokenSource stop = new();

        RunThreads(
            _ =>
            {
                for (int key = 0; key < KeysAcrossCap; key++)
                {
                    // Every thread asks the same key at once, so the callers of a new key race to log it.
                    barrier.SignalAndWait(stop.Token);

                    if (once.ShouldLog("many|" + key, KafkaLogKeyKind.Resource))
                    {
                        Interlocked.Increment(ref firsts[key]);
                    }

                    int count = once.ResourceCount;

                    lock (observed)
                    {
                        highest = Math.Max(highest, count);
                    }
                }
            },
            stop);

        highest.Should().Be(KafkaLogOnce.MaxKeys, "the threads reached the cap, and no observation, by any of them, saw more keys than it");
        once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys);

        for (int key = 0; key < KeysAcrossCap; key++)
        {
            // Every thread asks key k, and only key k, between two barriers, so the only key that can arrive at a full set in that phase is k itself,
            // before it is stored: nothing can evict k while its callers are still asking, and exactly one of them is first.
            firsts[key].Should().Be(1, $"key {key} was new when {Threads} threads asked for it together, and nothing evicts it before they have all answered");
        }
    }

    [Fact]
    public void Per_cluster_keys_survive_any_number_of_per_resource_keys_inside_one_window()
    {
        const int ResourceKeys = 20_000;
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        string[] boundedKeys = ["a|unavailable", "auth|a", "index|a", "b|unavailable", "cluster-policy|a|System.InvalidOperationException"];

        foreach (string key in boundedKeys)
        {
            once.ShouldLog(key, KafkaLogKeyKind.Bounded).Should().BeTrue($"{key} is new");
        }

        for (int key = 0; key < ResourceKeys; key++)
        {
            clock.Advance(TimeSpan.FromTicks(1));
            once.ShouldLog("a|Metadata|Topic|topic-" + key, KafkaLogKeyKind.Resource).Should().BeTrue();
        }

        once.ResourceCount.Should().Be(KafkaLogOnce.MaxKeys, "the per-resource set is capped");
        once.ClusterCount.Should().Be(boundedKeys.Length, "no per-resource key took the room of a per-cluster one");

        foreach (string key in boundedKeys)
        {
            once.ShouldLog(key, KafkaLogKeyKind.Bounded).Should().BeFalse($"{key} is inside its window and was never evicted");
        }

        once.ClusterCount.Should().Be(boundedKeys.Length);

        // The same text under the other kind is another key: the two sets are held apart.
        once.ShouldLog(boundedKeys[0], KafkaLogKeyKind.Resource).Should().BeTrue();

        // A per-cluster key is first again once its window has passed, like any other.
        clock.Advance(KafkaLogOnce.Window);
        once.ShouldLog(boundedKeys[0], KafkaLogKeyKind.Bounded).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_inside_its_window_is_answered_while_another_thread_holds_the_lock(bool perResource)
    {
        KafkaLogKeyKind kind = perResource ? KafkaLogKeyKind.Resource : KafkaLogKeyKind.Bounded;
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);
        once.ShouldLog("hot", kind).Should().BeTrue();

        bool answer = true;
        using ManualResetEventSlim answered = new(false);

        Thread reader = new(() =>
        {
            answer = once.ShouldLog("hot", kind);
            answered.Set();
        })
        {
            IsBackground = true,
        };

        bool returned;

        using (once.Gate.EnterScope())
        {
            // The lock is held by this thread. A read of a present key inside its window must not wait for it: if it did, this would never return.
            reader.Start();
            returned = answered.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }

        returned.Should().BeTrue("a key inside its window is answered without the lock");
        reader.Join(TimeSpan.FromSeconds(30)).Should().BeTrue();
        answer.Should().BeFalse();
    }

    /// <summary>Releases <see cref="Threads" /> threads together on each of <see cref="Keys" /> keys and counts the callers answered <c>true</c> per key.</summary>
    private static int[] RunRound(KafkaLogOnce once, string prefix, int keys = Keys)
    {
        int[] firsts = new int[keys];
        using Barrier barrier = new(Threads);
        using CancellationTokenSource stop = new();

        RunThreads(
            _ =>
            {
                for (int key = 0; key < keys; key++)
                {
                    // A thread that threw cancels the others' wait, so that they end instead of waiting for it for ever.
                    barrier.SignalAndWait(stop.Token);

                    if (once.ShouldLog(prefix + key, KafkaLogKeyKind.Resource))
                    {
                        Interlocked.Increment(ref firsts[key]);
                    }
                }
            },
            stop);

        return firsts;
    }

    /// <summary>
    /// Runs <paramref name="body" /> on <see cref="Threads" /> threads of their own, started together, and fails the test with the first
    /// exception any of them threw, or when they do not all end within <see cref="JoinTimeout" />.
    /// </summary>
    private static void RunThreads(Action<int> body, CancellationTokenSource? stop = null)
    {
        using ManualResetEventSlim start = new(false);
        Exception? failure = null;
        Thread[] threads = new Thread[Threads];

        for (int i = 0; i < Threads; i++)
        {
            int index = i;

            threads[i] = new Thread(() =>
            {
                try
                {
                    start.Wait();
                    body(index);
                }
                catch (OperationCanceledException) when (stop is { IsCancellationRequested: true })
                {
                    // Another thread failed first and cancelled this one's wait: that thread's exception is the failure.
                }
                catch (Exception exception)
                {
                    Interlocked.CompareExchange(ref failure, exception, null);
                    stop?.Cancel();
                }
            })
            {
                IsBackground = true,
            };

            threads[i].Start();
        }

        start.Set();

        DateTime deadline = DateTime.UtcNow + JoinTimeout;
        bool allEnded = true;

        foreach (Thread thread in threads)
        {
            TimeSpan left = deadline - DateTime.UtcNow;

            if (!thread.Join(left > TimeSpan.Zero ? left : TimeSpan.Zero))
            {
                allEnded = false;
            }
        }

        if (!allEnded)
        {
            stop?.Cancel();
        }

        failure.Should().BeNull();
        allEnded.Should().BeTrue($"all {Threads} threads end within {JoinTimeout.TotalSeconds:F0} seconds");
    }
}
