using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The host's <see cref="IWolverineReplayConfirmation" /> (D57): asked for the lines a visitor must confirm before one dead letter is replayed whose gate answered <see cref="WolverineReplayVerdict.Confirm" />, under one
/// <see cref="WolverineModuleOptions.QueryTimeout" />. No line, an exception and no answer in time all mean that nothing can be confirmed; the last two are written as event 9707.
/// </summary>
/// <param name="confirmations">The host's confirmation, read from the circuit's container; the startup guard refuses a second one.</param>
/// <param name="options">The module's options.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9707 goes.</param>
internal sealed class WolverineReplayConfirmations(
    IEnumerable<IWolverineReplayConfirmation> confirmations,
    IOptions<WolverineModuleOptions> options,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<WolverineReplayConfirmations> logger)
{
    /// <summary>The most lines a visitor is asked to read; a line that says how many more there were follows.</summary>
    internal const int MaxLines = 50;

    /// <summary>The most characters of one line.</summary>
    internal const int MaxLineLength = 1_000;

    private readonly IWolverineReplayConfirmation[] registered = [.. confirmations];

    /// <summary>Whether the host can say what is to be confirmed: it registered one, and no second that would leave it open which one a visitor read.</summary>
    public bool Any => registered.Length == 1;

    /// <summary>Asks the host for the lines of one dead letter.</summary>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The dead letter's own tenant, or <see langword="null" />.</param>
    /// <param name="id">The dead letter.</param>
    /// <param name="messageType">Its message type as Wolverine stored it.</param>
    /// <param name="cancellationToken">Abandons the question; the budget running out is no answer, never this.</param>
    /// <returns>The lines as they are shown and recorded; empty when nothing can be confirmed.</returns>
    public async Task<IReadOnlyList<string>> DescribeAsync(string store, string? tenantId, Guid id, string messageType, CancellationToken cancellationToken)
    {
        if (!Any || await WolverineVisitor.PrincipalAsync(authenticationStateProvider).ConfigureAwait(false) is not { } user)
        {
            return [];
        }

        IWolverineReplayConfirmation confirmation = registered[0];
        WolverineReplayConfirmationQuestion question = new()
        {
            Id = id,
            MessageType = messageType,
            Resource = new WolverineStoreResource(store, tenantId, WolverineCapability.ReplayDeadLetters.ToString()),
            User = user,
        };

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(options.Value.QueryTimeout);

        try
        {
            Task<IReadOnlyList<string>> asking = confirmation.DescribeAsync(question, budget.Token);
            await WolverineDeadLettersService.Observed(asking).WaitAsync(budget.Token).ConfigureAwait(false);

            return Clean(asking.Result);
        }
        catch (Exception exception) when (!(cancellationToken.IsCancellationRequested && exception is OperationCanceledException))
        {
            logger.ReplayConfirmationFailed(exception, confirmation.GetType().FullName ?? confirmation.GetType().Name, messageType, id, store);

            return [];
        }
    }

    /// <summary>The host's lines as a visitor reads them and the audit record keeps them: no blank one, each one line and bounded, and the count of what was left out said as the last.</summary>
    internal static IReadOnlyList<string> Clean(IReadOnlyList<string>? lines)
    {
        string[] clean = [.. (lines ?? []).Select(static x => WolverineDisplay.OneLine(x, MaxLineLength)).Where(static x => x.Length > 0)];

        return clean.Length <= MaxLines ? clean : [.. clean.Take(MaxLines), WolverineText.AndMoreLines(WolverineDisplay.Number(clean.Length - MaxLines))];
    }
}
