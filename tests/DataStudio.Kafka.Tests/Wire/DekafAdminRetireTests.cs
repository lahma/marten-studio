using Dekaf.Admin;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Dekaf.Wire;

using DataStudio.Postgres.Tests.Support;

using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// A replaced admin client may still carry a call, so it is disposed by age and never under the facade's lock: only after it has been retired for longer than twice the request timeout, by
/// the clock the engine gave, and outside <c>gate</c>. The clients are real (building one connects to nothing); the disposal is the test's own, which records and looks at the lock.
/// </summary>
public class DekafAdminRetireTests
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private sealed class Rig : IDisposable
    {
        private readonly List<AdminClient> disposed = [];
        private readonly List<bool> lockWasFree = [];

        public Rig()
        {
            Clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
            KafkaEngineOptions options = new();
            options.UseDekaf();
            options.AddCluster("c", new KafkaConnection { BootstrapServers = "127.0.0.1:1" });
            DekafAdminSettings settings = DekafClientSettings.Admin(new KafkaClusterRegistry(options).Get("c"), RequestTimeout);

            Reads = new DekafAdminReads(settings, NullLoggerFactory.Instance, Clock, DisposeAsync);
        }

        public ManualTimeProvider Clock { get; }

        public DekafAdminReads Reads { get; }

        public IReadOnlyList<AdminClient> Disposed
        {
            get
            {
                lock (disposed)
                {
                    return [.. disposed];
                }
            }
        }

        public IReadOnlyList<bool> LockWasFree
        {
            get
            {
                lock (disposed)
                {
                    return [.. lockWasFree];
                }
            }
        }

        public void Dispose() => Reads.Dispose();

        private async Task DisposeAsync(AdminClient client)
        {
            // Another thread asks for the lock with no wait: it is refused while this thread holds it, and a Lock is reentrant, so asking on this thread would prove nothing.
            bool free = await Task.Run(() =>
            {
                if (!Reads.Gate.TryEnter(TimeSpan.Zero))
                {
                    return false;
                }

                Reads.Gate.Exit();
                return true;
            });

            lock (disposed)
            {
                disposed.Add(client);
                lockWasFree.Add(free);
            }

            await client.DisposeAsync();
        }
    }

    [Fact]
    public void A_replaced_client_is_kept_until_it_is_older_than_twice_the_request_timeout_and_then_disposed()
    {
        using Rig rig = new();
        AdminClient first = rig.Reads.Current;

        rig.Reads.Replace(first).Should().BeTrue();
        rig.Reads.Current.Should().NotBeSameAs(first);
        rig.Reads.RetiredCount.Should().Be(1);

        // A call may have begun on it just before it was replaced, and takes at most the request timeout; a retry may take as long again.
        rig.Clock.Advance(TimeSpan.FromSeconds(20));
        rig.Reads.Replace(rig.Reads.Current).Should().BeTrue();
        rig.Disposed.Should().BeEmpty("exactly twice the request timeout is not yet longer than it");

        rig.Clock.Advance(TimeSpan.FromMilliseconds(1));
        rig.Reads.Replace(rig.Reads.Current).Should().BeTrue();

        rig.Disposed.Should().ContainSingle().Which.Should().BeSameAs(first, "the client that was retired longer than the bound ago goes, and no other");
        rig.Reads.RetiredCount.Should().Be(2);
    }

    [Fact]
    public void No_disposal_runs_under_the_lock()
    {
        using Rig rig = new();

        for (int i = 0; i < 5; i++)
        {
            rig.Reads.Replace(rig.Reads.Current).Should().BeTrue();
            rig.Clock.Advance(TimeSpan.FromSeconds(30));
        }

        rig.Disposed.Should().NotBeEmpty("the older ones were disposed as the clock moved");
        rig.LockWasFree.Should().OnlyContain(static free => free, "every client was disposed after the lock was left");
    }

    [Fact]
    public void There_is_no_count_bound_five_replacements_inside_the_timeout_dispose_nothing()
    {
        using Rig rig = new();

        for (int i = 0; i < 6; i++)
        {
            rig.Reads.Replace(rig.Reads.Current).Should().BeTrue();
        }

        rig.Disposed.Should().BeEmpty("a client a call may still be running on is never disposed for being the fifth");
        rig.Reads.RetiredCount.Should().Be(6);
    }

    [Fact]
    public void Disposing_the_facade_disposes_every_client_still_kept_and_the_current_one()
    {
        Rig rig = new();
        AdminClient first = rig.Reads.Current;
        rig.Reads.Replace(first);
        AdminClient second = rig.Reads.Current;
        rig.Reads.Replace(second);
        AdminClient third = rig.Reads.Current;

        rig.Reads.Dispose();

        // The two replaced clients go through the disposal the test gave; the current one is the facade's own to dispose.
        rig.Disposed.Should().BeEquivalentTo([first, second]);
        rig.Reads.RetiredCount.Should().Be(0);
        rig.Reads.Replace(third).Should().BeFalse("a facade that is shut down replaces nothing");
    }

    [Fact]
    public void A_client_that_another_call_already_replaced_is_not_replaced_twice()
    {
        using Rig rig = new();
        AdminClient stale = rig.Reads.Current;

        rig.Reads.Replace(stale).Should().BeTrue();
        rig.Reads.Replace(stale).Should().BeFalse("the stale one was replaced by the first call");
        rig.Reads.RetiredCount.Should().Be(1);
    }
}
