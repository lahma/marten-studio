using System.Security.Claims;

using DataStudio.Services;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// Decides which of the module's audit entries a visitor may read (D34, D57): an entry names a store and perhaps a tenant, so it is shown only to a visitor who may make the same read. Judged here and never by the
/// host's other policies, which are written for other resources.
/// </summary>
/// <remarks>
/// An entry is shown when the store policy allows <c>(Store, TenantId, null)</c> and, when it carries a capability, that capability is on and the write policy allows it too. An entry whose scope is not the
/// module's own is hidden: fail closed.
/// </remarks>
/// <param name="authorization">The module's policies.</param>
/// <param name="capabilities">Which capabilities the process has on.</param>
internal sealed class WolverineAuditGate(WolverineAuthorization authorization, WolverineCapabilityGuard capabilities) : IStudioAuditScopeGate
{
    /// <inheritdoc />
    public string Kind => WolverineText.Key;

    /// <inheritdoc />
    public IStudioAuditSweep BeginSweep(Func<ValueTask<ClaimsPrincipal>> principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return new Sweep(principal, authorization, capabilities);
    }

    /// <summary>One sweep: the answers are this visitor's, kept for the sweep only and never where another circuit could read them.</summary>
    private sealed class Sweep(Func<ValueTask<ClaimsPrincipal>> principal, WolverineAuthorization authorization, WolverineCapabilityGuard capabilities) : IStudioAuditSweep
    {
        private readonly Dictionary<Question, bool> answers = [];
        private ClaimsPrincipal? user;

        public async ValueTask<bool> IsVisibleAsync(StudioActionLogEntry entry, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(entry);

            // The visitor is fetched with the first entry of this kind.
            user ??= await principal().ConfigureAwait(false);

            if (entry.Scope.Value is not WolverineAuditScope scope)
            {
                return false;
            }

            WolverineCapability? capability = null;

            if (entry.Capability is not null)
            {
                if (!Enum.TryParse(entry.Capability, ignoreCase: false, out WolverineCapability parsed) || !Enum.IsDefined(parsed) || !capabilities.IsEnabled(parsed))
                {
                    return false;
                }

                capability = parsed;
            }

            if (!await AskAsync(scope, capability: null, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            return capability is null || await AskAsync(scope, capability, cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask<bool> AskAsync(WolverineAuditScope scope, WolverineCapability? capability, CancellationToken cancellationToken)
        {
            Question question = new(scope.Store, scope.TenantId, capability);

            if (answers.TryGetValue(question, out bool known))
            {
                return known;
            }

            bool answer = await authorization.IsAuthorizedAsync(user!, scope.Store, scope.TenantId, capability, cancellationToken).ConfigureAwait(false);
            answers[question] = answer;
            return answer;
        }

        private readonly record struct Question(string Store, string? TenantId, WolverineCapability? Capability);
    }
}
