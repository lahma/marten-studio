using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// D38 on the Dekaf driver's own metadata reads: one all-topics request serves the calls that wait together and never a call that began after it did not begin before, a failure is
/// shared by the calls that joined it, and a call's cancellation ends its wait only. The request itself is the admin client's <c>ListTopicsAsync</c> and its refreshed <c>Metadata</c> (Dekaf 1.31.0), which the live
/// suite runs against a broker; there is no second connection pool any more, so nothing here maps connection options.
/// </summary>
public class DekafFreshMetadataTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DekafMetadataView View(string marker) => new([], [], marker, 0);

    /// <summary>A source that sends nothing: each request is a gate the test opens, with its own answer.</summary>
    private sealed class Requests
    {
        private readonly List<TaskCompletionSource<DekafMetadataView>> sent = [];
        private readonly Lock gate = new();

        public int Count
        {
            get
            {
                lock (gate)
                {
                    return sent.Count;
                }
            }
        }

        public Task<DekafMetadataView> Send(CancellationToken token)
        {
            TaskCompletionSource<DekafMetadataView> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(static state => ((TaskCompletionSource<DekafMetadataView>) state!).TrySetCanceled(), source);

            lock (gate)
            {
                sent.Add(source);
            }

            return source.Task;
        }

        /// <summary>Waits until the <paramref name="count" />th request was sent (a condition, not a delay).</summary>
        public async Task SentAsync(int count)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(30);

            while (Count < count)
            {
                end.Should().BeAfter(DateTime.UtcNow, $"request {count} should have been sent");
                await Task.Yield();
            }
        }

        public void Answer(int number, DekafMetadataView view)
        {
            lock (gate)
            {
                sent[number - 1].TrySetResult(view);
            }
        }

        public void Fail(int number, Exception exception)
        {
            lock (gate)
            {
                sent[number - 1].TrySetException(exception);
            }
        }
    }

    private static DekafFreshMetadata Source(Requests requests) => new(requests.Send, TimeSpan.FromSeconds(30));

    [Fact]
    public async Task Calls_that_wait_for_a_running_request_share_exactly_one_further_request_and_none_takes_the_running_ones_answer()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> first = fresh.ReadAsync(Token);
        await requests.SentAsync(1);

        // Seven calls begin while request 1 is in flight: each began after it did, so none may take its answer.
        Task<DekafMetadataView>[] waiting = [.. Enumerable.Range(0, 7).Select(_ => fresh.ReadAsync(Token))];

        requests.Answer(1, View("one"));
        (await first).ClusterId.Should().Be("one");
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        foreach (Task<DekafMetadataView> call in waiting)
        {
            (await call).ClusterId.Should().Be("two", "a request that began after the call is the one it takes");
        }

        // Nothing else was sent: seven calls cost one request, not seven.
        await Task.Yield();
        requests.Count.Should().Be(2);
    }

    [Fact]
    public async Task A_call_after_the_requests_ended_starts_a_request_of_its_own()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> first = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        requests.Answer(1, View("one"));
        (await first).ClusterId.Should().Be("one");

        Task<DekafMetadataView> second = fresh.ReadAsync(Token);
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        (await second).ClusterId.Should().Be("two", "the answer of an earlier request is never reused");
        requests.Count.Should().Be(2);
    }

    [Fact]
    public async Task A_failure_is_shared_by_the_calls_that_joined_that_request_and_the_next_call_starts_afresh()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> running = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        Task<DekafMetadataView> joinedA = fresh.ReadAsync(Token);
        Task<DekafMetadataView> joinedB = fresh.ReadAsync(Token);

        requests.Answer(1, View("one"));
        (await running).ClusterId.Should().Be("one");
        await requests.SentAsync(2);

        InvalidOperationException boom = new("the broker went away");
        requests.Fail(2, boom);

        (await Assert.ThrowsAsync<InvalidOperationException>(() => joinedA)).Should().BeSameAs(boom);
        (await Assert.ThrowsAsync<InvalidOperationException>(() => joinedB)).Should().BeSameAs(boom);

        Task<DekafMetadataView> after = fresh.ReadAsync(Token);
        await requests.SentAsync(3);
        requests.Answer(3, View("three"));

        (await after).ClusterId.Should().Be("three", "a failure is not remembered");
    }

    [Fact]
    public async Task A_calls_own_cancellation_ends_its_wait_and_never_the_request_another_call_waits_for()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);
        using CancellationTokenSource cancel = new();

        Task<DekafMetadataView> running = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        Task<DekafMetadataView> impatient = fresh.ReadAsync(cancel.Token);
        Task<DekafMetadataView> patient = fresh.ReadAsync(Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);

        requests.Answer(1, View("one"));
        (await running).ClusterId.Should().Be("one");
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        (await patient).ClusterId.Should().Be("two");
    }
}
