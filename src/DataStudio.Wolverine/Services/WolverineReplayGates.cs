using System.Security.Claims;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>One message type a replay would touch that a gate refused, and why.</summary>
/// <param name="MessageType">The message type's full name as Wolverine stored it.</param>
/// <param name="Reason">The refusing gates' reasons, joined; a gate that threw or timed out says so in its own words.</param>
internal sealed record WolverineReplayRefusal(string MessageType, string Reason);

/// <summary>
/// The host's <see cref="IWolverineReplayGate" />s (D57): asked once per distinct message type a replay would touch, before Wolverine is called. Every gate must allow every type, so one refusal refuses the whole replay. A gate
/// that throws, answers nothing or runs out of time refuses, as a policy that throws does, and the write path says so as event 9706. <b>One call has one time budget</b>, <see cref="WolverineModuleOptions.QueryTimeout" />, shared by every
/// gate and every type it asks about: when it is spent, the type being asked and every one not yet asked are refused with <see cref="WolverineText.ReplayGateFailedReason" />, so a gate that never answers holds a page or a replay for one
/// timeout and not for one per type. Each question carries the visitor the policies judged.
/// </summary>
/// <param name="gates">The host's gates, each read from the circuit's container.</param>
/// <param name="options">The module's options.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9706 goes.</param>
internal sealed class WolverineReplayGates(IEnumerable<IWolverineReplayGate> gates, IOptions<WolverineModuleOptions> options, AuthenticationStateProvider authenticationStateProvider, ILogger<WolverineReplayGates> logger)
{
    /// <summary>The longest reason of a gate that is kept, in characters: it is the host's text and the page and the audit record show it.</summary>
    internal const int MaxReasonLength = 300;

    private readonly IWolverineReplayGate[] registered = [.. gates];

    /// <summary>Whether the host registered a gate.</summary>
    public bool Any => registered.Length > 0;

    /// <summary>Asks every gate about every message type, in one time budget.</summary>
    /// <param name="messageTypes">The types a replay would touch; each distinct one is asked once.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the replay names, or <see langword="null" /> for the whole store.</param>
    /// <param name="logFailures">Whether a gate that failed is written as event 9706: the write path does, the page's up-front question does not (it is asked on every read).</param>
    /// <param name="cancellationToken">Abandons the question; the budget running out is a refusal, never this.</param>
    /// <returns>The types a gate refused; empty when every gate allowed every type.</returns>
    public async Task<IReadOnlyList<WolverineReplayRefusal>> CheckAsync(IEnumerable<string> messageTypes, string store, string? tenantId, bool logFailures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageTypes);
        ArgumentNullException.ThrowIfNull(store);

        if (registered.Length == 0)
        {
            return [];
        }

        string[] types = [.. messageTypes.Distinct(StringComparer.Ordinal)];
        ClaimsPrincipal? user = await PrincipalAsync().ConfigureAwait(false);

        if (user is null)
        {
            // Nobody can say who asks, so no gate is asked: a policy that depends on the visitor has allowed nothing.
            return [.. types.Select(static x => new WolverineReplayRefusal(x, WolverineText.ReplayGateFailedReason))];
        }

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(options.Value.QueryTimeout);

        string capability = WolverineCapability.ReplayDeadLetters.ToString();
        List<WolverineReplayRefusal> refusals = [];

        foreach (string type in types)
        {
            List<string> reasons = [];
            WolverineReplayQuestion question = new() { MessageType = type, Resource = new WolverineStoreResource(store, tenantId, capability), User = user };

            foreach (IWolverineReplayGate gate in registered)
            {
                if (budget.IsCancellationRequested)
                {
                    // The budget of the whole question is spent: this gate and type, and every one after them, are refused unasked (the caller's own cancellation propagates, below).
                    cancellationToken.ThrowIfCancellationRequested();
                    reasons.Add(WolverineText.ReplayGateFailedReason);
                    break;
                }

                string? reason = await AskAsync(gate, question, logFailures, budget.Token, cancellationToken).ConfigureAwait(false);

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

    private async Task<string?> AskAsync(IWolverineReplayGate gate, WolverineReplayQuestion question, bool logFailures, CancellationToken budget, CancellationToken caller)
    {
        try
        {
            Task<WolverineReplayVerdict> asking = gate.CanReplayAsync(question, budget).AsTask();
            await WolverineDeadLettersService.Observed(asking).WaitAsync(budget).ConfigureAwait(false);

            // A gate that answers nothing has not allowed anything.
            WolverineReplayVerdict? verdict = asking.Result;

            if (verdict is null)
            {
                return Failed(gate, question, logFailures, new InvalidOperationException("The replay gate returned no verdict."));
            }

            return verdict.Allowed ? null : Clean(verdict.Reason);
        }
        catch (Exception exception) when (!(caller.IsCancellationRequested && exception is OperationCanceledException))
        {
            return Failed(gate, question, logFailures, exception);
        }
    }

    private string Failed(IWolverineReplayGate gate, WolverineReplayQuestion question, bool logFailures, Exception exception)
    {
        if (logFailures)
        {
            logger.ReplayGateFailed(exception, gate.GetType().FullName ?? gate.GetType().Name, question.MessageType, question.Resource.Store);
        }

        return WolverineText.ReplayGateFailedReason;
    }

    private async Task<ClaimsPrincipal?> PrincipalAsync()
    {
        try
        {
            return (await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false)).User;
        }
        catch (Exception)
        {
            return null;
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
