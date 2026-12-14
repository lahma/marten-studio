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

    /// <summary>Releases <see cref="Threads" /> threads together on each of <see cref="Keys" /> keys and counts the callers answered <c>true</c> per key.</summary>
    private static int[] RunRound(KafkaLogOnce once, string prefix)
    {
        int[] firsts = new int[Keys];
        using Barrier barrier = new(Threads);
        Thread[] threads = new Thread[Threads];
        Exception? failure = null;

        for (int i = 0; i < Threads; i++)
        {
            threads[i] = new Thread(() =>
            {
                try
                {
                    for (int key = 0; key < Keys; key++)
                    {
                        barrier.SignalAndWait();

                        if (once.ShouldLog(prefix + key))
                        {
                            Interlocked.Increment(ref firsts[key]);
                        }
                    }
                }
                catch (Exception exception)
                {
                    Interlocked.CompareExchange(ref failure, exception, null);
                }
            })
            {
                IsBackground = true,
            };

            threads[i].Start();
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        failure.Should().BeNull();
        return firsts;
    }
}
