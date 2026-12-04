using DataStudio.Database.Services.Sources;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Services.Settings;

/// <summary>
/// The engine's claim on the core's source seam: <c>AddPostgresDiagnostics()</c> alone, or a database module's <c>AddPostgres()</c> or <c>AddMarten()</c>, which registers the
/// engine too.
/// </summary>
/// <remarks>
/// One registration of the engine per container: its services are single registrations (the sweep cache, the history, the source registry), so a database module added
/// beside <c>AddPostgresDiagnostics()</c> would share them with a configuration that is not its own. The claim itself is the core's (<see cref="StudioSourceSeamClaim" />),
/// which every database module makes, so that the engine alone is refused beside the SQLite module too; this type is the sentence the Postgres and Marten modules give.
/// </remarks>
internal static class DiagnosticsSeamClaim
{
    /// <summary>
    /// Registers the claim, or does nothing when the same kind of registration is already there.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="registeredBy">The method registering, as the refusal names it.</param>
    /// <param name="byStudio">Whether a database module registers the engine as part of itself.</param>
    /// <exception cref="InvalidOperationException">The other kind of registration is already in this container.</exception>
    public static void Claim(IServiceCollection services, string registeredBy, bool byStudio)
        => StudioSourceSeamClaim.Claim(services, registeredBy, byStudio, byStudio ? Refusal : null);

    private static string Refusal(string module, string diagnostics, bool diagnosticsLast)
    {
        string registeredBy = diagnosticsLast ? diagnostics : module;
        string existing = diagnosticsLast ? module : diagnostics;

        return $"{registeredBy} was called in an application that already called {existing}. "
            + $"The database module ({module}) already registers the diagnostics engine, so {diagnostics} would register it twice "
            + "with a configuration of its own. Remove AddPostgresDiagnostics() and configure the engine's options on the module's.";
    }
}
