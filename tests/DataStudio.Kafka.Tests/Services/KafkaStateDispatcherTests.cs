using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

using DataStudio.Marten.Tests.Conventions;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>
/// Task 85p5: every handler of <see cref="KafkaState.ClusterChanged" /> runs on the circuit's dispatcher. The handlers are component code (a page
/// clears what it showed and asks for a render before it awaits anything), and Blazor refuses a render from any other thread; the walk over the
/// handlers once resumed on whatever thread the last handler finished on, so after a page whose reload completed on a thread-pool thread every
/// later page was told off the dispatcher.
/// </summary>
public class KafkaStateDispatcherTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static KafkaClusterEntry Entry(string key) => new(key, null, key, null);

    [Fact]
    public async Task A_handler_after_one_that_awaited_off_the_dispatcher_still_runs_on_the_dispatcher()
    {
        using KafkaHarness harness = new(null, Entry("primary"), Entry("secondary"));
        harness.Context.Navigate("/studio/kafka");
        KafkaState state = new(harness.Entries, harness.KafkaAuthorization, harness.Navigation, NullLogger<KafkaState>.Instance);
        Dispatcher dispatcher = Dispatcher.CreateDefault();
        await dispatcher.InvokeAsync(() => state.EnsureInitializedAsync(Ct));
        bool? second = null;

        // The first page reloads through a read that completes on another thread, as a broker read does, once the walk has reached its await.
        state.ClusterChanged += () => OffTheDispatcher.Complete(dispatcher, static () => Task.FromResult(true));
        state.ClusterChanged += () =>
        {
            second = dispatcher.CheckAccess();
            return Task.CompletedTask;
        };

        await dispatcher.InvokeAsync(() => state.SetClusterAsync("secondary"));

        state.ActiveCluster!.Key.Should().Be("secondary", "the premise: the cluster changed, so the handlers were told");
        second.Should().BeTrue("the walk over the handlers resumes on the dispatcher after each one, not on the thread the last one finished on");
    }

    /// <summary>The rule behind the test above, at its source (docs/maintainers/ui.md, "Circuit state stays on the dispatcher").</summary>
    [Fact]
    public void The_state_never_lets_go_of_its_callers_context()
    {
        // The code alone, read to its end: the class's remarks name the call they rule out. Any form of the call is refused (false, ConfigureAwaitOptions,
        // continueOnCapturedContext): the state has no await that needs one.
        string code = SourceScanner.StripCommentsAndStrings(
            File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Kafka", "Services", "KafkaState.cs")), out bool endedInsideQuotedOrComment);

        endedInsideQuotedOrComment.Should().BeFalse("the premise: the scan read the file to its end as code");
        code.Should().Contain("await ", "the premise: the scan reads code").And
            .NotContain("ConfigureAwait(", "a continuation on a thread-pool thread raises ClusterChanged off the circuit's dispatcher");
    }
}
