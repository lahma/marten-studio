using Microsoft.AspNetCore.Components;

namespace DataStudio.Services;

/// <summary>
/// The event dispatch of a component that does not draw itself again for an event whose handler changed nothing a render would show: a keystroke the browser
/// already shows (a text box's own text) and a key the page ignores. A component keeps one of these and implements <c>IHandleEvent.HandleEventAsync</c>
/// with <see cref="HandleAsync" />; the handler calls <see cref="Request" /> during its own event, on every path where it changed nothing.
/// </summary>
/// <remarks>
/// The request is set during the event, and read and cleared by <see cref="HandleAsync" /> before that event returns, so it never outlives its event and can
/// swallow no other render (one that a timer, a batch or a navigation asks for). Everything else is as <c>ComponentBase</c> dispatches an event: a render after
/// the handler, another after an awaited one, a quiet return on cancellation and a fault that propagates.
/// </remarks>
internal sealed class StudioRenderSkip
{
    private bool requested;

    /// <summary>Asks that the event being handled does not render the component: its handler changed nothing a render would show (a keystroke the browser already shows, a key a row ignores).</summary>
    public void Request() => requested = true;

    /// <summary>Runs <paramref name="callback" /> and renders the body unless the handler asked to skip and finished.</summary>
    /// <param name="callback">The event's handler.</param>
    /// <param name="arg">The event's argument.</param>
    /// <param name="stateHasChanged">Asks the body to render.</param>
    public Task HandleAsync(EventCallbackWorkItem callback, object? arg, Action stateHasChanged)
    {
        ArgumentNullException.ThrowIfNull(stateHasChanged);

        requested = false;

        Task task = callback.InvokeAsync(arg);
        bool skip = requested;
        requested = false;

        if (skip && task.Status == TaskStatus.RanToCompletion)
        {
            return Task.CompletedTask;
        }

        bool shouldAwait = task.Status is not (TaskStatus.RanToCompletion or TaskStatus.Canceled);

        stateHasChanged();

        return shouldAwait ? RenderOnCompletionAsync(task, stateHasChanged) : Task.CompletedTask;
    }

    private static async Task RenderOnCompletionAsync(Task task, Action stateHasChanged)
    {
        try
        {
            await task;
        }
        catch when (task.IsCanceled)
        {
            return;
        }

        stateHasChanged();
    }
}
