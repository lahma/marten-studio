using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>How a write ended that ran inside the host's hook, or without one.</summary>
internal enum WolverineHookOutcome
{
    /// <summary>The statement ran, and the hook, when there is one, ended after it.</summary>
    Ran,

    /// <summary>The hook ended without running the statement: nothing was written.</summary>
    Skipped,

    /// <summary>The hook failed before it ran the statement: nothing was written.</summary>
    FailedBefore,

    /// <summary>The hook failed after the statement had run: only the host knows whether its transaction kept it.</summary>
    FailedAfter,
}

/// <summary>What a write around which the hook ran gave.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Affected">How many dead letters the statement affected, when it ran and the store reported it.</param>
internal sealed record WolverineHookedWrite(WolverineHookOutcome Outcome, int? Affected = null);

/// <summary>
/// The host's <see cref="IWolverineWriteHook" /> around the one statement of a replay or a discard (D57). It runs <b>inside</b> the read runner's callback, so that one <see cref="WolverineModuleOptions.QueryTimeout" /> covers the statement and the
/// hook together and a statement that failed reaches the runner as the exception it was, whatever the hook made of it. What the statement did is the module's own knowledge: neither a receipt the hook made up nor an exception it swallowed
/// changes what is reported.
/// </summary>
/// <param name="hooks">The host's hook, read from the circuit's container; the startup guard refuses a second one.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9708 goes.</param>
internal sealed class WolverineWriteHooks(IEnumerable<IWolverineWriteHook> hooks, AuthenticationStateProvider authenticationStateProvider, ILogger<WolverineWriteHooks> logger)
{
    private readonly IWolverineWriteHook[] registered = [.. hooks];

    /// <summary>Whether the host registered a hook.</summary>
    public bool Any => registered.Length > 0;

    /// <summary>Runs <paramref name="statement" /> inside the host's hook, or alone when there is none.</summary>
    /// <param name="write">What is about to be written; the visitor is filled in here.</param>
    /// <param name="statement">Wolverine's statement, which gives the count it affected.</param>
    /// <param name="budget">Cancelled when the statement and the hook together run out of time; never the visitor's.</param>
    /// <exception cref="Exception">What the statement threw.</exception>
    public async Task<WolverineHookedWrite> RunAsync(WolverineWriteContext write, Func<CancellationToken, Task<int?>> statement, CancellationToken budget)
    {
        if (registered.Length == 0)
        {
            return new WolverineHookedWrite(WolverineHookOutcome.Ran, await statement(budget).ConfigureAwait(false));
        }

        IWolverineWriteHook hook = registered[0];
        OneStatement once = new(statement, budget);
        Exception? failure = null;

        try
        {
            if (registered.Length > 1)
            {
                // The startup guard counts the registrations of the service collection; a container a host fills otherwise is caught here, before anything runs.
                throw new InvalidOperationException(WolverineText.SecondSeamRegistered(nameof(IWolverineWriteHook)));
            }

            WolverineWriteContext told = write with { User = await WolverineVisitor.PrincipalAsync(authenticationStateProvider).ConfigureAwait(false) ?? WolverineVisitor.Nobody() };

            await WolverineDeadLettersService.Observed(hook.RunAsync(told, once.RunAsync, budget)).WaitAsync(budget).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        // From here on the hook can start nothing: a call it makes later throws.
        if (once.Close() is not { } running)
        {
            if (failure is null)
            {
                return new WolverineHookedWrite(WolverineHookOutcome.Skipped);
            }

            Log(hook, write, failure, ran: false);

            return new WolverineHookedWrite(WolverineHookOutcome.FailedBefore);
        }

        // A hook that did not wait for the statement cannot have decided anything on its result, whatever it returned.
        if (failure is null && !running.IsCompleted)
        {
            failure = new InvalidOperationException(WolverineText.WriteHookDidNotWait);
        }

        // The statement's own failure is the write's, before anything of the hook's: this throws it.
        int? affected = await running.ConfigureAwait(false);

        if (failure is null)
        {
            return new WolverineHookedWrite(WolverineHookOutcome.Ran, affected);
        }

        Log(hook, write, failure, ran: true);

        return new WolverineHookedWrite(WolverineHookOutcome.FailedAfter);
    }

    private void Log(IWolverineWriteHook hook, WolverineWriteContext write, Exception failure, bool ran) =>
        logger.WriteHookFailed(failure, hook.GetType().FullName ?? hook.GetType().Name, write.Action.ToString(), write.Resource.Store, write.Resource.TenantId, ran);

    /// <summary>The <c>next</c> a hook is given: the statement, at most once, and only while the hook runs and the budget lasts.</summary>
    private sealed class OneStatement(Func<CancellationToken, Task<int?>> statement, CancellationToken budget)
    {
        private readonly Lock sync = new();
        private TaskCompletionSource<int?>? running;
        private bool closed;

        public async Task<WolverineWriteReceipt> RunAsync(CancellationToken cancellationToken)
        {
            TaskCompletionSource<int?> mine = new(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (sync)
            {
                if (running is not null)
                {
                    throw new InvalidOperationException(WolverineText.WriteHookCalledTwice);
                }

                if (closed || budget.IsCancellationRequested)
                {
                    throw new InvalidOperationException(WolverineText.WriteHookCalledLate);
                }

                running = mine;
            }

            try
            {
                // Run here, in the hook's own execution context, so that a TransactionScope it opened is the ambient one of the statement's connection.
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget);
                int? affected = await statement(linked.Token).ConfigureAwait(false);
                mine.SetResult(affected);

                return new WolverineWriteReceipt { Affected = affected };
            }
            catch (Exception exception)
            {
                mine.SetException(exception);

                // Awaited by the module once the hook has ended; read here so that it is observed whatever happens to the hook.
                _ = mine.Task.Exception;

                throw;
            }
        }

        /// <summary>Lets nothing start from now on, and gives the statement when it was started, or <see langword="null" /> when it never was.</summary>
        public Task<int?>? Close()
        {
            lock (sync)
            {
                closed = true;

                return running?.Task;
            }
        }
    }
}
