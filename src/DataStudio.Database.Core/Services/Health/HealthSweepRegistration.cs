using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// Registers what runs a health sweep and keeps what it found, the same for every module: a module's engine calls it for a host with
/// no UI, and the database kit for a module's pages.
/// </summary>
/// <remarks>
/// <para>
/// What a sweep also needs is the caller's own to register: its <see cref="Settings.IHealthSettings" /> and its <see cref="IHealthEngine" />,
/// and, where it has one, the <see cref="IStudioRuntime" /> a check's required feature is resolved against.
/// </para>
/// <para>
/// <b>Nothing here runs anything.</b> No hosted service is added and no timer started: a sweep happens when somebody asks.
/// </para>
/// </remarks>
internal static class HealthSweepRegistration
{
    /// <summary>Registers the sweep's process-wide services, each with <c>TryAdd</c>.</summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddHealthSweep(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // DB-0: log hygiene
        // One process-wide memory of which anomalies have already been reported, so a failure on a path
        // every open page polls is a Warning once per source, database and exception type per ten minutes
        // and Debug in between. The host's TimeProvider when it registered one, the system clock when not.
        services.TryAddSingleton(static provider =>
            new StudioLogThrottle(provider.GetService<TimeProvider>() ?? TimeProvider.System));

        // H1: the history and the one sweep per database per interval are process-wide singletons - a sweep's facts are
        // about the database and the same for every reader.

        // W5-API: one process-wide bound on the databases the advisor keeps state for (API design §3.5) - whatever keeps
        // state per database registers with it, and they forget a database together.
        services.TryAddSingleton<HealthDatabaseBound>();
        services.TryAddSingleton<HealthHistory>();
        services.TryAddSingleton<HealthSweeper>();
        services.TryAddSingleton<HealthSweepCache>();
    }
}
