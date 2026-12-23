using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>What a replay gate is asked about: a message type and the endpoint it was received at (#315).</summary>
/// <param name="MessageType">The message type's full name as Wolverine stored it.</param>
/// <param name="ReceivedAt">The endpoint's address exactly as Wolverine stored it, or <see langword="null" /> for none. It may carry a secret: a page, a sentence and the log never have it, only the gate.</param>
internal readonly record struct WolverineReplaySubject(string MessageType, string? ReceivedAt);

/// <summary>What the gates said about one subject they did not simply allow.</summary>
/// <param name="Subject">The message type and endpoint.</param>
/// <param name="Reason">The gates' reasons, joined; a gate that threw or timed out says so in its own words.</param>
/// <param name="NamesEndpoint">Whether the gates answered the same message type otherwise for another endpoint of the same question: a sentence then names the endpoint.</param>
internal sealed record WolverineReplayAnswer(WolverineReplaySubject Subject, string Reason, bool NamesEndpoint = false);

/// <summary>What the gates said about a replay: what they refuse, and what they allow only once the visitor has confirmed it. A subject in neither is allowed.</summary>
/// <param name="Refused">What a gate refused; one is enough to refuse the whole replay.</param>
/// <param name="ToConfirm">What no gate refused and one asked to have confirmed (<see cref="WolverineReplayVerdict.Confirm" />).</param>
internal sealed record WolverineReplayAnswers(IReadOnlyList<WolverineReplayAnswer> Refused, IReadOnlyList<WolverineReplayAnswer> ToConfirm)
{
    /// <summary>Every subject is allowed.</summary>
    public static WolverineReplayAnswers Allowed { get; } = new([], []);

    /// <summary>The answers about these subjects alone: a page asks about every row it shows, and a selection is some of them.</summary>
    /// <param name="subjects">The subjects.</param>
    public WolverineReplayAnswers For(IEnumerable<WolverineReplaySubject> subjects)
    {
        if (Refused.Count == 0 && ToConfirm.Count == 0)
        {
            return this;
        }

        HashSet<WolverineReplaySubject> named = [.. subjects];

        return new WolverineReplayAnswers([.. Refused.Where(x => named.Contains(x.Subject))], [.. ToConfirm.Where(x => named.Contains(x.Subject))]);
    }
}

/// <summary>
/// The host's <see cref="IWolverineReplayGate" />s (D57): asked once per distinct message type and endpoint a replay would touch, before Wolverine is called. Every gate must allow every one, so one refusal refuses the whole replay; a refusal wins
/// over a confirmation, and a confirmation over an allowance. A gate that throws, answers nothing or runs out of time refuses, as a policy that throws does, and the write path says so as event 9706; so does one that asks for a confirmation in a
/// host that registered no <see cref="IWolverineReplayConfirmation" />, because nobody could give it. <b>One call has one time budget</b>, <see cref="WolverineModuleOptions.QueryTimeout" />, shared by every gate and every question of it: when it
/// is spent, the one being asked and every one not yet asked are refused with <see cref="WolverineText.ReplayGateFailedReason" />, so a gate that never answers holds a page or a replay for one timeout and not for one per type. Each question
/// carries the visitor the policies judged.
/// </summary>
/// <param name="gates">The host's gates, each read from the circuit's container.</param>
/// <param name="confirmations">Whether the host can say what is to be confirmed.</param>
/// <param name="options">The module's options.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9706 goes.</param>
internal sealed class WolverineReplayGates(
    IEnumerable<IWolverineReplayGate> gates,
    WolverineReplayConfirmations confirmations,
    IOptions<WolverineModuleOptions> options,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<WolverineReplayGates> logger)
{
    /// <summary>The longest reason of a gate that is kept, in characters: it is the host's text and the page and the audit record show it.</summary>
    internal const int MaxReasonLength = 300;

    private readonly IWolverineReplayGate[] registered = [.. gates];

    /// <summary>What one gate said about one subject.</summary>
    private enum Answer
    {
        Allowed,
        ToConfirm,
        Refused,
    }

    /// <summary>Whether the host registered a gate.</summary>
    public bool Any => registered.Length > 0;

    /// <summary>Asks every gate about every subject, in one time budget.</summary>
    /// <param name="subjects">The message types and endpoints a replay would touch; each distinct pair is asked once.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the replay names, or <see langword="null" /> for the whole store.</param>
    /// <param name="logFailures">Whether a gate that failed is written as event 9706: the write path does, the page's up-front question does not (it is asked on every read).</param>
    /// <param name="cancellationToken">Abandons the question; the budget running out is a refusal, never this.</param>
    /// <returns>What a gate refused or asked to have confirmed; <see cref="WolverineReplayAnswers.Allowed" /> when every gate allowed everything.</returns>
    public async Task<WolverineReplayAnswers> CheckAsync(IEnumerable<WolverineReplaySubject> subjects, string store, string? tenantId, bool logFailures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(store);

        if (registered.Length == 0)
        {
            return WolverineReplayAnswers.Allowed;
        }

        WolverineReplaySubject[] distinct = [.. subjects.Distinct()];

        if (await WolverineVisitor.PrincipalAsync(authenticationStateProvider).ConfigureAwait(false) is not { } user)
        {
            // Nobody can say who asks, so no gate is asked: a policy that depends on the visitor has allowed nothing.
            return new WolverineReplayAnswers([.. distinct.Select(static x => new WolverineReplayAnswer(x, WolverineText.ReplayGateFailedReason))], []);
        }

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(options.Value.QueryTimeout);

        WolverineStoreResource resource = new(store, tenantId, WolverineCapability.ReplayDeadLetters.ToString());
        List<(WolverineReplaySubject Subject, Answer Answer, string Reason)> answers = [];

        foreach (WolverineReplaySubject subject in distinct)
        {
            WolverineReplayQuestion question = new() { MessageType = subject.MessageType, ReceivedAt = subject.ReceivedAt, Resource = resource, User = user };
            (Answer answer, string reason) = await AskAllAsync(question, logFailures, budget.Token, cancellationToken).ConfigureAwait(false);
            answers.Add((subject, answer, reason));
        }

        // A type the gates answered alike at every endpoint is named alone; one they answered otherwise is named with its endpoint, or the sentence would refuse what another row of the same type is allowed.
        HashSet<string> divided = [.. answers.GroupBy(static x => x.Subject.MessageType, StringComparer.Ordinal).Where(static x => x.Select(static y => (y.Answer, y.Reason)).Distinct().Count() > 1).Select(static x => x.Key)];

        return new WolverineReplayAnswers(Of(Answer.Refused), Of(Answer.ToConfirm));

        WolverineReplayAnswer[] Of(Answer kind) =>
            [.. answers.Where(x => x.Answer == kind).Select(x => new WolverineReplayAnswer(x.Subject, x.Reason, divided.Contains(x.Subject.MessageType)))];
    }

    /// <summary>The answers as one sentence's worth: each type's short name (with its endpoint when that is what tells it apart) and why, at most <paramref name="limit" /> of them and the count of the rest.</summary>
    /// <param name="answers">The answers.</param>
    /// <param name="limit">The most named.</param>
    public static string Describe(IReadOnlyList<WolverineReplayAnswer> answers, int limit) =>
        Listed(answers.Select(static x => WolverineText.ReplayRefusedType(Named(WolverineDisplay.ShortName(x.Subject.MessageType), x), x.Reason)), "; ", limit);

    /// <summary>The short names of the types alone, for the Activity page: at most <paramref name="limit" /> of them and the count of the rest.</summary>
    /// <param name="answers">The answers.</param>
    /// <param name="limit">The most named.</param>
    public static string Names(IReadOnlyList<WolverineReplayAnswer> answers, int limit) => Listed(answers.Select(static x => WolverineDisplay.ShortName(x.Subject.MessageType)), ", ", limit);

    /// <summary>The answers with their full type names, one per line, for the audit record a host keeps.</summary>
    /// <param name="answers">The answers.</param>
    public static string Lines(IReadOnlyList<WolverineReplayAnswer> answers) =>
        string.Join('\n', answers.Select(static x => Named(x.Subject.MessageType, x) + ": " + x.Reason).Distinct(StringComparer.Ordinal));

    /// <summary>A type's name, with its endpoint's address cleaned of what may be a secret when the endpoint is what tells it apart.</summary>
    private static string Named(string name, WolverineReplayAnswer answer) => answer.NamesEndpoint
        ? WolverineText.ReceivedFrom(name, answer.Subject.ReceivedAt is { } address ? WolverineDisplay.Address(address) : null)
        : name;

    private static string Listed(IEnumerable<string> labels, string separator, int limit)
    {
        string[] distinct = [.. labels.Distinct(StringComparer.Ordinal)];
        string named = string.Join(separator, distinct.Take(limit));

        return distinct.Length > limit ? named + separator + WolverineText.AndMore(WolverineDisplay.Number(distinct.Length - limit)) : named;
    }

    /// <summary>Every gate's answer about one subject as one: refused when one refused, with the refusals' reasons, else to confirm when one asked for it, with theirs.</summary>
    private async Task<(Answer Answer, string Reason)> AskAllAsync(WolverineReplayQuestion question, bool logFailures, CancellationToken budget, CancellationToken caller)
    {
        List<string> refused = [];
        List<string> toConfirm = [];

        foreach (IWolverineReplayGate gate in registered)
        {
            if (budget.IsCancellationRequested)
            {
                // The budget of the whole question is spent: this gate and subject, and every one after them, are refused unasked (the caller's own cancellation propagates).
                caller.ThrowIfCancellationRequested();
                refused.Add(WolverineText.ReplayGateFailedReason);
                break;
            }

            (Answer answer, string reason) = await AskAsync(gate, question, logFailures, budget, caller).ConfigureAwait(false);

            if (answer != Answer.Allowed)
            {
                (answer == Answer.Refused ? refused : toConfirm).Add(reason);
            }
        }

        return refused.Count > 0 ? (Answer.Refused, Joined(refused))
            : toConfirm.Count > 0 ? (Answer.ToConfirm, Joined(toConfirm))
            : (Answer.Allowed, string.Empty);

        static string Joined(List<string> reasons) => string.Join(" ", reasons.Distinct(StringComparer.Ordinal));
    }

    private async Task<(Answer Answer, string Reason)> AskAsync(IWolverineReplayGate gate, WolverineReplayQuestion question, bool logFailures, CancellationToken budget, CancellationToken caller)
    {
        try
        {
            Task<WolverineReplayVerdict> asking = gate.CanReplayAsync(question, budget).AsTask();
            await WolverineDeadLettersService.Observed(asking).WaitAsync(budget).ConfigureAwait(false);

            // A gate that answers nothing has not allowed anything.
            WolverineReplayVerdict? verdict = asking.Result;

            if (verdict is null)
            {
                return Failed(gate, question, logFailures, new InvalidOperationException(WolverineText.ReplayGateNoVerdict));
            }

            if (!verdict.Allowed)
            {
                return (Answer.Refused, Clean(verdict.Reason));
            }

            if (!verdict.NeedsConfirmation)
            {
                return (Answer.Allowed, string.Empty);
            }

            return confirmations.Any ? (Answer.ToConfirm, Clean(verdict.Reason)) : (Answer.Refused, WolverineText.ReplayConfirmationMissing);
        }
        catch (Exception exception) when (!(caller.IsCancellationRequested && exception is OperationCanceledException))
        {
            return Failed(gate, question, logFailures, exception);
        }
    }

    private (Answer Answer, string Reason) Failed(IWolverineReplayGate gate, WolverineReplayQuestion question, bool logFailures, Exception exception)
    {
        if (logFailures)
        {
            // The endpoint's address stays out of it: it may carry a secret.
            logger.ReplayGateFailed(exception, gate.GetType().FullName ?? gate.GetType().Name, question.MessageType, question.Resource.Store);
        }

        return (Answer.Refused, WolverineText.ReplayGateFailedReason);
    }

    /// <summary>The host's reason as a visitor reads it: one line, bounded, and never empty (a refusal without a reason is still a refusal).</summary>
    private static string Clean(string? reason) => WolverineDisplay.OneLine(reason, MaxReasonLength) is { Length: > 0 } text ? text : WolverineText.ReplayRefusedNoReason;
}
