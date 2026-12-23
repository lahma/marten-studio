using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The <see cref="IDatabaseDeclarationsSource" /> of a module with no store: a source declares nothing, so every object is the application's own (<see cref="NoStoreObjectClassifier" />)
/// and the module's browsable schemas are the source's own - their structure is shown to anyone the source policy admits (D27).
/// </summary>
/// <remarks>
/// <para>
/// <b>Never fails, and reads nothing.</b> The own schemas are the settings' <c>BrowsableSchemas</c> but the engine's own (<see cref="StudioDescriptor.IsSystemSchema" />), so both
/// reads answer the same schemas whichever database a scope resolved to, and nothing here connects (AGENTS.md hard rule 14). One source is one database: no other source's objects are
/// classified as its.
/// </para>
/// <para>
/// <b>A module registers it by name, and the kit does not register it for one.</b> A module that does have a store registers its own answer after <c>AddDatabaseBrowser</c>, with
/// <c>TryAdd</c>, so a default there would be the answer a store's tables are classified by - as the application's own, with none hidden. A module that registers neither does not build.
/// </para>
/// </remarks>
internal sealed class NoStoreDeclarationsSource : IDatabaseDeclarationsSource
{
    private static readonly IReadOnlyDictionary<string, DatabaseStoreAccess> NoOtherSources =
        new Dictionary<string, DatabaseStoreAccess>(StringComparer.OrdinalIgnoreCase);

    private readonly IDatabaseSettings settings;
    private readonly StudioDescriptor descriptor;

    /// <param name="settings">The module's settings, whose <c>BrowsableSchemas</c> are the own schemas.</param>
    /// <param name="descriptor">The module's descriptor, which says which schemas are the engine's own.</param>
    public NoStoreDeclarationsSource(IDatabaseSettings settings, StudioDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(descriptor);
        this.settings = settings;
        this.descriptor = descriptor;
    }

    /// <inheritdoc />
    public DatabaseDeclarations Read(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return Declare();
    }

    /// <inheritdoc />
    public DatabaseDeclarations Read(IStudioSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Declare();
    }

    /// <inheritdoc />
    public DatabaseDeclarations ReadUncached(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return Declare();
    }

    /// <inheritdoc />
    /// <remarks>Always empty: another data source's objects are never classified as this one's, so nobody is asked about one.</remarks>
    public Task<IReadOnlyDictionary<string, DatabaseStoreAccess>> OtherSourcesAsync(
        ResolvedSource resolved,
        IDatabaseObjectClassifier classifier,
        bool capabilityEnabled,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(classifier);

        return Task.FromResult(NoOtherSources);
    }

    private DatabaseDeclarations Declare() =>
        new(NoStoreObjectClassifier.Instance, [.. settings.BrowsableSchemas.Where(x => !descriptor.IsSystemSchema(x))], null);
}
