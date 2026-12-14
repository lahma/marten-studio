using DataStudio.Kafka.Core.Logging;

namespace DataStudio.Kafka.Tests.Logging;

/// <summary>
/// <see cref="KafkaLogOnce" /> answers "first" to exactly one of any number of concurrent callers for a key: two reads that fail together
/// (a group description and a group offsets read while the broker is away) must write one Warning 9654, not two.
/// </summary>
public class KafkaLogOnceTests
{
    private const int Threads = 32;
    private const int Keys = 300;

    /// <summary>More keys than the prune threshold (1,024), so that a winner prunes while the other threads are still acquiring.</summary>
    private const int PrunedKeys = 2_000;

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
    public void Exactly_one_caller_is_first_for_a_key_while_the_winners_of_other_keys_prune_the_expired_ones()
    {
        DataStudio.Postgres.Tests.Support.ManualTimeProvider clock = new();
        KafkaLogOnce once = new(clock);

        for (int round = 0; round < 5; round++)
        {
            // More than the prune threshold of keys are recorded, one thread alone, and then all of them expire at once.
            // (Round 0 starts empty; a later round starts from what the last round's winners left, which the next advance expires.)
            clock.Advance(KafkaLogOnce.Window);

            for (int key = 0; key < PrunedKeys; key++)
            {
                once.ShouldLog("seed|" + key).Should().BeTrue($"key seed|{key} is new or expired in round {round}");
            }

            clock.Advance(KafkaLogOnce.Window);

            // Every thread walks every expired key from a start of its own and with nothing keeping them in step, so that the winner of one key
            // prunes (Count is above the threshold, every other key is expired) while the others are reading, updating or adding keys the prune
            // has just removed: whichever way it falls, each key is answered true exactly once.
            int[] firsts = new int[PrunedKeys];

            RunThreads(index =>
            {
                for (int step = 0; step < PrunedKeys; step++)
                {
                    int key = (index * (PrunedKeys / Threads) + step) % PrunedKeys;

                    if (once.ShouldLog("seed|" + key))
                    {
                        Interlocked.Increment(ref firsts[key]);
                    }
                }
            });

            for (int key = 0; key < PrunedKeys; key++)
            {
                firsts[key].Should().Be(1, $"key seed|{key} expired, so exactly one of {Threads} concurrent callers is first (round {round})");
            }
        }
    }

    /// <summary>Releases <see cref="Threads" /> threads together on each of <see cref="Keys" /> keys and counts the callers answered <c>true</c> per key.</summary>
    private static int[] RunRound(KafkaLogOnce once, string prefix)
    {
        int[] firsts = new int[Keys];
        using Barrier barrier = new(Threads);
        using CancellationTokenSource stop = new();

        RunThreads(
            _ =>
            {
                for (int key = 0; key < Keys; key++)
                {
                    // A thread that threw cancels the others' wait, so that they end instead of waiting for it for ever.
                    barrier.SignalAndWait(stop.Token);

                    if (once.ShouldLog(prefix + key))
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
