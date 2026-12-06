using Microsoft.AspNetCore.Components;

namespace DataStudio.Marten.Tests.Support;

/// <summary>
/// A read that completes on a thread-pool thread, as a store's or a broker's read does, and only once the dispatcher has finished the work it was running:
/// the caller has reached its <c>await</c> by then, so a continuation that drops the caller's context runs off the dispatcher every time, not when a race
/// goes its way (task 85p5, REVIEW-85P5).
/// </summary>
internal static class OffTheDispatcher
{
    /// <summary>Starts <paramref name="read" /> on the pool and completes its answer there, after <paramref name="dispatcher" />'s current work.</summary>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="dispatcher">The circuit's dispatcher, whose caller must have reached its await before the answer completes.</param>
    /// <param name="read">The read itself.</param>
    public static Task<T> Complete<T>(Dispatcher dispatcher, Func<Task<T>> read)
    {
        // Continuations run where the answer is set - the pool thread below - so a caller that dropped its context resumes there.
        TaskCompletionSource<T> answer = new();

        _ = Task.Run(async () =>
        {
            try
            {
                T value = await read().ConfigureAwait(false);

                // Queued behind what the dispatcher is running (the caller, up to its await), and resumed on the pool rather than inline on the dispatcher.
                await dispatcher.InvokeAsync(static () => { }).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                answer.SetResult(value);
            }
            catch (Exception exception)
            {
                answer.SetException(exception);
            }
        });

        return answer.Task;
    }
}
