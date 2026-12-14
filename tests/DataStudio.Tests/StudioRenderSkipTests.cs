using DataStudio.Services;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Tests;

/// <summary>
/// The event dispatch of a component that does not draw itself again for an event whose handler changed nothing a render would show (920-R; it was the Kafka
/// module's keystroke skip): it skips the render only when the handler asked, during its own event, and finished; everything else renders as ComponentBase does.
/// </summary>
public class StudioRenderSkipTests
{
    private static EventCallbackWorkItem Callback(Func<Task> handler) => new(handler);

    [Fact]
    public async Task An_event_that_asked_and_finished_renders_nothing()
    {
        StudioRenderSkip skip = new();
        int renders = 0;

        await skip.HandleAsync(Callback(() =>
        {
            skip.Request();
            return Task.CompletedTask;
        }), null, () => renders++);

        renders.Should().Be(0);
    }

    [Fact]
    public async Task An_event_that_did_not_ask_renders_once()
    {
        StudioRenderSkip skip = new();
        int renders = 0;

        await skip.HandleAsync(Callback(() => Task.CompletedTask), null, () => renders++);

        renders.Should().Be(1);
    }

    [Fact]
    public async Task A_request_never_outlives_its_event()
    {
        StudioRenderSkip skip = new();
        int renders = 0;

        await skip.HandleAsync(Callback(() =>
        {
            skip.Request();
            return Task.CompletedTask;
        }), null, () => renders++);
        await skip.HandleAsync(Callback(() => Task.CompletedTask), null, () => renders++);

        renders.Should().Be(1, "the second event did not ask");
    }

    [Fact]
    public async Task A_handler_that_awaits_renders_when_it_starts_and_again_when_it_ends()
    {
        StudioRenderSkip skip = new();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int renders = 0;

        Task handled = skip.HandleAsync(Callback(() =>
        {
            skip.Request();
            return gate.Task;
        }), null, () => renders++);

        renders.Should().Be(1, "an unfinished handler draws what it has so far, request or not");

        gate.SetResult();
        await handled;

        renders.Should().Be(2);
    }

    [Fact]
    public async Task A_cancelled_handler_returns_quietly_and_a_fault_propagates()
    {
        StudioRenderSkip skip = new();
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource faulted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int renders = 0;

        Task first = skip.HandleAsync(Callback(() => cancelled.Task), null, () => renders++);
        cancelled.SetCanceled(TestContext.Current.CancellationToken);
        await first;

        Task second = skip.HandleAsync(Callback(() => faulted.Task), null, () => renders++);
        faulted.SetException(new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        renders.Should().Be(2, "one render when each started, none when they ended badly");
    }
}
