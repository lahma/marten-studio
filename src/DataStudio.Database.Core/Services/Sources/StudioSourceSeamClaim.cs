using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// Who registered the core's source seam (<see cref="IStudioSourceProvider" />) in this container: a database module's <c>Add…()</c>, or an engine's registration alone
/// (which has no UI to mount).
/// </summary>
/// <remarks>
/// <para>
/// <b>One owner per container.</b> The seam is a single registration, and what answers it is one module's own source provider: a host that registered a module and
/// an engine of another kind would have the first registration win, and the host's own diagnostics would read one engine's sources with the other's SQL. A host runs one
/// database module (D51), and an engine alone is refused beside any of them, in either order. Two modules are told apart by the shell's marker, which each claims too; two
/// registrations of the same kind are allowed, as calling one <c>Add…()</c> twice always has been, and <see cref="Claim" /> does nothing for them.
/// </para>
/// <para>
/// <b>The words are the caller's.</b> This assembly says no sentence: a module passes the refusal it gives when an engine alone is added beside it, and the engine's own
/// registration passes none. A refusal is built by the registration that is a module's, whichever of the two calls came second.
/// </para>
/// </remarks>
/// <param name="RegisteredBy">The method that registered it, as a refusal names it.</param>
/// <param name="ByModule">Whether a database module registered it, rather than an engine alone.</param>
/// <param name="Refusal">What the module says when an engine alone is added beside it; null for an engine's own claim.</param>
internal sealed record StudioSourceSeamClaim(string RegisteredBy, bool ByModule, Func<string, string, bool, string>? Refusal)
{
    /// <summary>
    /// Registers the claim, or does nothing when the same kind of registration is already there.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="registeredBy">The method registering, as the refusal names it.</param>
    /// <param name="byModule">Whether it is a database module's.</param>
    /// <param name="refusal">
    /// A module's refusal, built from the module's caller, the engine's caller and whether the engine's was the later call; required when <paramref name="byModule" /> is
    /// <see langword="true" />, and ignored otherwise.
    /// </param>
    /// <exception cref="InvalidOperationException">The other kind of registration is already in this container.</exception>
    public static void Claim(IServiceCollection services, string registeredBy, bool byModule, Func<string, string, bool, string>? refusal = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(registeredBy);

        if (byModule)
        {
            ArgumentNullException.ThrowIfNull(refusal);
        }

        foreach (ServiceDescriptor descriptor in services)
        {
            if (descriptor.ServiceType == typeof(StudioSourceSeamClaim)
                && !descriptor.IsKeyedService
                && descriptor.ImplementationInstance is StudioSourceSeamClaim existing)
            {
                if (existing.ByModule == byModule)
                {
                    return;
                }

                string module = byModule ? registeredBy : existing.RegisteredBy;
                string engine = byModule ? existing.RegisteredBy : registeredBy;
                Func<string, string, bool, string> words = (byModule ? refusal : existing.Refusal)!;

                throw new InvalidOperationException(words(module, engine, !byModule));
            }
        }

        services.AddSingleton(new StudioSourceSeamClaim(registeredBy, byModule, byModule ? refusal : null));
    }
}
