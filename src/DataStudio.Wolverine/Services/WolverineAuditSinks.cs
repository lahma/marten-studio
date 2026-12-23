using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The host's <see cref="IWolverineAuditSink" />s (D57): every registered one is called, at the same time and each on its own, once per moment that writes event 9700, 9701 or 9704, all under one
/// <see cref="WolverineModuleOptions.QueryTimeout" />, so an action waits at most one timeout however many sinks there are. A sink that throws or runs out of time has failed alone: the others are still told, the write
/// stands, and event 9705 says which sink failed. The caller's token is never passed on: a write that ran always reaches its audit record, whatever the visitor does. Each sink is given a record and lists of its own.
/// </summary>
/// <param name="sinks">The host's sinks, each read from the circuit's container.</param>
/// <param name="options">The module's options.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9705 goes.</param>
/// <param name="clock">The clock; the host's <c>TimeProvider</c> when it registered one, else the system's.</param>
internal sealed class WolverineAuditSinks(
    IEnumerable<IWolverineAuditSink> sinks,
    IOptions<WolverineModuleOptions> options,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<WolverineAuditSinks> logger,
    TimeProvider? clock = null)
{
    private readonly IWolverineAuditSink[] registered = [.. sinks];
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>Whether the host registered a sink.</summary>
    public bool Any => registered.Length > 0;

    /// <summary>Hands one record to every sink.</summary>
    /// <param name="record">What was done, to what and how it ended; the visitor and the time are filled in here.</param>
    /// <returns><see langword="true" /> when every sink took the record, or none is registered; <see langword="false" /> when one failed.</returns>
    public async Task<bool> RecordAsync(WolverineAuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (registered.Length == 0)
        {
            return true;
        }

        // The record is still written when nobody can say who asked, for a visitor nobody could name.
        WolverineAuditRecord told = record with { User = await WolverineVisitor.PrincipalAsync(authenticationStateProvider).ConfigureAwait(false) ?? WolverineVisitor.Nobody(), At = time.GetUtcNow() };

        // One budget for all of them, and every sink in flight at once: the slowest decides how long the action waits, never the sum.
        using CancellationTokenSource budget = new(options.Value.QueryTimeout);
        bool[] recorded = await Task.WhenAll(registered.Select(sink => TellAsync(sink, told with { Ids = [.. told.Ids], MessageTypes = [.. told.MessageTypes] }, budget.Token))).ConfigureAwait(false);

        return recorded.All(static x => x);
    }

    private async Task<bool> TellAsync(IWolverineAuditSink sink, WolverineAuditRecord record, CancellationToken budget)
    {
        try
        {
            await WolverineDeadLettersService.Observed(sink.RecordAsync(record, budget)).WaitAsync(budget).ConfigureAwait(false);

            return true;
        }
        catch (Exception exception)
        {
            logger.AuditSinkFailed(exception, sink.GetType().FullName ?? sink.GetType().Name, record.Action.ToString(), record.Resource.Store, record.Resource.TenantId);

            return false;
        }
    }
}
