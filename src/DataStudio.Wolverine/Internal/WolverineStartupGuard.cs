using DataStudio.Services.Settings;
using DataStudio.Wolverine.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;


namespace DataStudio.Wolverine.Internal;

/// <summary>
/// Refuses to start a host that cannot serve the Wolverine module safely (D5, D57): one with no Wolverine, one that enabled a capability that no policy answers, and one that registered two write hooks or two
/// replay confirmations.
/// </summary>
/// <remarks>
/// <para>
/// <b>Registered at <c>AddWolverine()</c> time, checked at host start.</b> A refusal at registration would break order independence with the host's own registrations; there is no map call of the module's own
/// to refuse at. It is the module's only hosted service, and it touches nothing of Wolverine: the catalog's parts say from the registrations (<c>IServiceProviderIsService</c>) whether there is a runtime, and the runtime is never built here.
/// </para>
/// <para>
/// <b>A capability with no policy.</b> Replaying or discarding dead letters changes every message store the application holds, and the policies are the only per-store boundary the studio has. A capability turned
/// on with both master switches off and both policies blank is the "I forgot" state D5 refuses for the endpoint. There is no escape hatch: a development host states a one-line policy
/// (<c>p.RequireAssertion(_ =&gt; true)</c>), which is as greppable and deliberate as <c>AllowAnonymous()</c>.
/// </para>
/// <para>
/// <b>Two of one.</b> Two write hooks would need an order and one transaction between them, and two confirmations would leave it open which of them a visitor read, so the module takes one of each and says so at start.
/// </para>
/// </remarks>
/// <param name="provider">The application's services.</param>
internal sealed class WolverineStartupGuard(IServiceProvider provider) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Before ApplicationStarted the catalog's parts say from the registrations alone, and resolve nothing of Wolverine's, whether the host has a Wolverine runtime.
        if (provider.GetRequiredService<IWolverineStoreParts>().State == WolverineHostState.NoWolverine)
        {
            throw new InvalidOperationException(WolverineText.NoWolverineRegistered);
        }

        WolverineModuleOptions options = provider.GetRequiredService<IOptions<WolverineModuleOptions>>().Value;
        IShellSettings settings = provider.GetRequiredService<IShellSettings>();
        IReadOnlyList<WolverineCapability> configured = WolverineCapabilityGuard.ConfiguredIn(options.Capabilities);

        if (configured.Count > 0
            && !settings.ReadOnly
            && !options.ReadOnly
            && string.IsNullOrWhiteSpace(options.StoreAuthorizationPolicy)
            && string.IsNullOrWhiteSpace(options.WriteAuthorizationPolicy))
        {
            throw new InvalidOperationException(WolverineText.CapabilityWithoutPolicy(string.Join(", ", configured), settings.ReadOnlyOptionName));
        }

        RefuseSecond<IWolverineWriteHook>();
        RefuseSecond<IWolverineReplayConfirmation>();

        return Task.CompletedTask;
    }

    private void RefuseSecond<T>()
    {
        if (provider.GetRequiredService<WolverineHostSeams>().CountOf<T>() > 1)
        {
            throw new InvalidOperationException(WolverineText.SecondSeamRegistered(typeof(T).Name));
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
