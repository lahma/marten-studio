using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Database;

/// <summary>
/// The SQLite module's <see cref="IDatabaseDeclarationsSource" />: a SQLite source declares nothing, so every object is the application's own (<see cref="SqliteObjectClassifier" />) and
/// its one schema, <c>main</c>, is the source's own - its structure is shown to anyone the source policy admits (D27).
/// </summary>
/// <remarks>
/// <b>Never fails, and reads nothing.</b> The own schemas are the settings' <c>BrowsableSchemas</c>, which is <c>main</c> and cannot be widened, so both reads answer the same schemas whichever
/// database a scope resolved to, and nothing here connects (AGENTS.md hard rule 14). One source is one database: no other source's objects are classified as its.
/// </remarks>
internal sealed class SqliteDatabaseDeclarationsSource : IDatabaseDeclarationsSource
{
    private static readonly IReadOnlyDictionary<string, DatabaseStoreAccess> NoOtherSources =
        new Dictionary<string, DatabaseStoreAccess>(StringComparer.OrdinalIgnoreCase);

    private readonly IDatabaseSettings settings;

    /// <param name="settings">The module's settings, whose <c>BrowsableSchemas</c> are the own schemas.</param>
    public SqliteDatabaseDeclarationsSource(IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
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
        new(SqliteObjectClassifier.Instance, [.. settings.BrowsableSchemas.Where(static x => !SqliteDescriptor.IsSystemSchema(x))], null);
}
