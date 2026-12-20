using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>One message type a replay would touch that a gate refused, and why.</summary>
/// <param name="MessageType">The message type's full name as Wolverine stored it.</param>
/// <param name="Reason">The refusing gates' reasons, joined; a gate that threw or timed out says so in its own words.</param>
internal sealed record WolverineReplayRefusal(string MessageType, string Reason);

/// <summary>
/// The host's <see cref="IWolverineReplayGate" />s (D57): asked once per distinct message type a replay would touch, before Wolverine is called. Every gate must allow every type, so one refusal refuses the whole replay. A gate that
/// throws or runs out of <see cref="WolverineModuleOptions.QueryTimeout" /> refuses, as a policy that throws does, and the write path says so as event 9706.
/// </summary>
/// <param name="gates">The host's gates, each read from the circuit's container.</param>
/// <param name="options">The module's options.</param>
/// <param name="logger">Where event 9706 goes.</param>
internal sealed class WolverineReplayGates(IEnumerable<IWolverineReplayGate> gates, IOptions<WolverineModuleOptions> options, ILogger<WolverineReplayGates> logger)
{
    /// <summary>The longest reason of a gate that is kept, in characters: it is the host's text and the page and the audit record show it.</summary>
    internal const int MaxReasonLength = 300;

    private readonly IWolverineReplayGate[] registered = [.. gates];

    /// <summary>Whether the host registered a gate.</summary>
    public bool Any => registered.Length > 0;

    /// <summary>Asks every gate about every message type.</summary>
    /// <param name="messageTypes">The types a replay would touch; each distinct one is asked once.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the replay names, or <see langword="null" /> for the whole store.</param>
    /// <param name="logFailures">Whether a gate that failed is written as event 9706: the write path does, the page's up-front question does not (it is asked on every read).</param>
    /// <param name="cancellationToken">Abandons the question; a gate's own timeout is a refusal, never this.</param>
    /// <returns>The types a gate refused; empty when every gate allowed every type.</returns>
    public async Task<IReadOnlyList<WolverineReplayRefusal>> CheckAsync(IEnumerable<string> messageTypes, string store, string? tenantId, bool logFailures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageTypes);
        ArgumentNullException.ThrowIfNull(store);

        if (registered.Length == 0)
        {
            return [];
        }

        WolverineStoreResource resource = new(store, tenantId, WolverineCapability.ReplayDeadLetters.ToString());
        List<WolverineReplayRefusal> refusals = [];

        foreach (string type in messageTypes.Distinct(StringComparer.Ordinal))
        {
            List<string> reasons = [];

            foreach (IWolverineReplayGate gate in registered)
            {
                string? reason = await AskAsync(gate, type, resource, logFailures, cancellationToken).ConfigureAwait(false);

                if (reason is not null)
                {
                    reasons.Add(reason);
                }
            }

            if (reasons.Count > 0)
            {
                refusals.Add(new WolverineReplayRefusal(type, string.Join(" ", reasons.Distinct(StringComparer.Ordinal))));
            }
        }

        return refusals;
    }

    /// <summary>The refusals as one sentence's worth: each type's short name and why, at most <paramref name="limit" /> of them and the count of the rest.</summary>
    /// <param name="refusals">The refusals.</param>
    /// <param name="limit">The most types named.</param>
    public static string Describe(IReadOnlyList<WolverineReplayRefusal> refusals, int limit)
    {
        string named = string.Join("; ", refusals.Take(limit).Select(static x => WolverineText.ReplayRefusedType(WolverineDisplay.ShortName(x.MessageType), x.Reason)));

        return refusals.Count > limit ? named + "; " + WolverineText.AndMore(WolverineDisplay.Number(refusals.Count - limit)) : named;
    }

    /// <summary>The refusals with their full type names, one per line, for the audit record a host keeps.</summary>
    /// <param name="refusals">The refusals.</param>
    public static string Lines(IReadOnlyList<WolverineReplayRefusal> refusals) => string.Join('\n', refusals.Select(static x => x.MessageType + ": " + x.Reason));

    private async Task<string?> AskAsync(IWolverineReplayGate gate, string messageType, WolverineStoreResource store, bool logFailures, CancellationToken cancellationToken)
    {
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancel.CancelAfter(options.Value.QueryTimeout);

        try
        {
            Task<WolverineReplayVerdict> asking = gate.CanReplayAsync(messageType, store, cancel.Token).AsTask();
            await WolverineDeadLettersService.Observed(asking).WaitAsync(cancel.Token).ConfigureAwait(false);

            // A gate that answers nothing has not allowed anything.
            WolverineReplayVerdict? verdict = asking.Result;

            if (verdict is null)
            {
                return WolverineText.ReplayGateFailedReason;
            }

            return verdict.Allowed ? null : Clean(verdict.Reason);
        }
        catch (Exception exception) when (!(cancellationToken.IsCancellationRequested && exception is OperationCanceledException))
        {
            if (logFailures)
            {
                logger.ReplayGateFailed(exception, gate.GetType().FullName ?? gate.GetType().Name, messageType, store.Store);
            }

            return WolverineText.ReplayGateFailedReason;
        }
    }

    /// <summary>The host's reason as a visitor reads it: one line, bounded, and never empty (a refusal without a reason is still a refusal).</summary>
    private static string Clean(string? reason)
    {
        string text = string.Concat((reason ?? string.Empty).Select(static c => char.IsControl(c) ? ' ' : c)).Trim();

        if (text.Length == 0)
        {
            return WolverineText.ReplayRefusedNoReason;
        }

        return text.Length <= MaxReasonLength ? text : text[..MaxReasonLength] + "…";
    }
}
