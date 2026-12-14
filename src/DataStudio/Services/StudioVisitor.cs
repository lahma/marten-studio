using Microsoft.AspNetCore.Components.Authorization;

namespace DataStudio.Services;

/// <summary>
/// The one way a module names the visitor for an audit entry, a refusal entry or a log line, and the one rule about the caller's cancellation.
/// </summary>
/// <remarks>
/// <para>
/// <b>A name never throws.</b> The name is asked for on the refusal path too - a policy that could not answer is a refusal, and the refusal is
/// audited under the visitor's name - so a host's authentication state provider that throws, synchronously or in the task it returns, must not turn the
/// refusal into an exception that writes no entry. When the provider cannot answer, the entry is written under <see cref="Unknown" />;
/// <see cref="Anonymous" /> keeps meaning what it did: a principal with no name.
/// </para>
/// <para>
/// <b>Whose cancellation it is.</b> <see cref="IsOwnCancellation" /> is the one test, for the resolver and for the policies' refusal paths: an
/// <see cref="OperationCanceledException" /> while the caller's own token is cancelled is the question abandoned, never the host's failure.
/// </para>
/// </remarks>
internal static class StudioVisitor
{
    /// <summary>The name an entry is written under when a principal has none.</summary>
    public const string Anonymous = "anonymous";

    /// <summary>The name an entry is written under when the authentication state provider could not say who the circuit belongs to.</summary>
    public const string Unknown = "(unknown)";

    /// <summary>
    /// Who the circuit belongs to, read from the already-completed task rather than awaited (a circuit's authentication state is settled long before a
    /// visitor can click anything), <see cref="Anonymous" /> when nothing has said, and <see cref="Unknown" /> when the provider has not answered or failed.
    /// </summary>
    /// <param name="authenticationStateProvider">Who is asking.</param>
    public static string NameOf(AuthenticationStateProvider authenticationStateProvider)
    {
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);

        Task<AuthenticationState> state;

        try
        {
            state = authenticationStateProvider.GetAuthenticationStateAsync();
        }
        catch (Exception)
        {
            return Unknown;
        }

        if (!state.IsCompletedSuccessfully)
        {
            // A faulted task's exception is observed, so that a provider that fails is not also an unobserved task exception.
            _ = state.Exception;
            return Unknown;
        }

        return NameOf(state.Result);
    }

    /// <summary>The same, awaiting the provider; a provider that throws is <see cref="Unknown" />.</summary>
    /// <param name="authenticationStateProvider">Who is asking.</param>
    public static async ValueTask<string> NameOfAsync(AuthenticationStateProvider authenticationStateProvider)
    {
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);

        try
        {
            return NameOf(await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false));
        }
        catch (Exception)
        {
            return Unknown;
        }
    }

    /// <summary>
    /// Whether <paramref name="exception" /> is the caller's own token being cancelled: the one thing that is not the host's failure.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    public static bool IsOwnCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private static string NameOf(AuthenticationState state)
    {
        string? name = state.User.Identity?.Name;
        return string.IsNullOrWhiteSpace(name) ? Anonymous : name;
    }
}
