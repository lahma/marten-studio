using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Settings;

/// <summary>
/// Everything the Postgres module's services and the Marten module's read from a host's options: the database kit's settings
/// (<see cref="IDatabaseSettings" />) and the diagnostics engine's (<see cref="IDiagnosticsSettings" />), behind one interface.
/// </summary>
/// <remarks>
/// <see cref="Text" /> is declared again so that a call through this interface is never ambiguous between the kit's words
/// (<see cref="DatabaseText" />) and the engine's, which are a superset of them (<see cref="StudioText" />).
/// </remarks>
internal interface IStudioSettings : IDatabaseSettings, IDiagnosticsSettings
{
    /// <summary>Every sentence the shared studio says in this module's own words.</summary>
    new StudioText Text { get; }
}
