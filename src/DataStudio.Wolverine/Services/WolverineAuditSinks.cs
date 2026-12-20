using System.Security.Claims;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The host's <see cref="IWolverineAuditSink" />s (D57): every registered one is called, each on its own, once per moment that writes event 9700, 9701 or 9704. A sink that throws or runs out of
/// <see cref="WolverineModuleOptions.QueryTimeout" /> has failed alone: the next one is still called, the write stands, and event 9705 says which sink failed. The caller's token is never passed on: a write that ran always reaches
/// its audit record, whatever the visitor does.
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
    /// <param name="action">What was done.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the action named, or <see langword="null" />.</param>
    /// <param name="target">What it was aimed at.</param>
    /// <param name="ids">The dead letter or the rows named; empty for a filtered set.</param>
    /// <param name="filter">The filter in words, for a filtered set.</param>
    /// <param name="confirmed">The count the visitor confirmed, for a filtered set.</param>
    /// <param name="affected">How many Wolverine affected, or <see langword="null" />.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="refusedBecause">The gates' reasons, for a refusal.</param>
    /// <returns><see langword="true" /> when every sink took the record, or none is registered; <see langword="false" /> when one failed.</returns>
    public async Task<bool> RecordAsync(
        WolverineAuditAction action,
        string store,
        string? tenantId,
        WolverineAuditTarget target,
        IReadOnlyList<Guid> ids,
        string? filter,
        int? confirmed,
        int? affected,
        WolverineAuditOutcome outcome,
        string? refusedBecause)
    {
        if (registered.Length == 0)
        {
            return true;
        }

        string? capability = action switch
        {
            WolverineAuditAction.Replay => WolverineCapability.ReplayDeadLetters.ToString(),
            WolverineAuditAction.Discard => WolverineCapability.DiscardDeadLetters.ToString(),
            _ => null,
        };

        WolverineAuditRecord record = new(
            action,
            await PrincipalAsync().ConfigureAwait(false),
            new WolverineStoreResource(store, tenantId, capability),
            target,
            ids,
            filter,
            confirmed,
            affected,
            outcome,
            refusedBecause,
            time.GetUtcNow());

        bool allRecorded = true;
        TimeSpan timeout = options.Value.QueryTimeout;

        foreach (IWolverineAuditSink sink in registered)
        {
            using CancellationTokenSource cancel = new(timeout);

            try
            {
                await WolverineDeadLettersService.Observed(sink.RecordAsync(record, cancel.Token)).WaitAsync(cancel.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                allRecorded = false;
                logger.AuditSinkFailed(exception, sink.GetType().FullName ?? sink.GetType().Name, action.ToString(), store, tenantId);
            }
        }

        return allRecorded;
    }

    private async Task<ClaimsPrincipal> PrincipalAsync()
    {
        try
        {
            return (await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false)).User;
        }
        catch (Exception)
        {
            // The record is still written, for a visitor nobody could name.
            return new ClaimsPrincipal(new ClaimsIdentity());
        }
    }
}
