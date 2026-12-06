using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="IDatabaseSettings" />: a live adapter over <see cref="FisherOptions" /> and the shell's settings, which the SQLite pages the module brings read.
/// </summary>
/// <remarks>
/// Every member reads its options again, so <c>MapDataStudio(pattern)</c>'s write of <c>DataStudioOptions.Path</c> onto the resolved instance after startup is seen by every shared
/// component. What belongs to the shell - the mount, the title, the entry policy, the poll interval - is answered from the shell's settings; <see cref="ReadOnly" /> is either
/// switch's (the shell's turns every module's capabilities off, this module's only its own).
/// </remarks>
internal sealed class FisherSettings : IStoreSettings
{
    private static readonly IReadOnlyDictionary<string, StoreLagThreshold> NoThresholds = new Dictionary<string, StoreLagThreshold>(StringComparer.Ordinal);

    /// <summary>The capabilities the Fisher module offers, in the chip's order: the mutating ones, then the three reads authorized like writes.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.EditDocuments,
        StudioCapability.DeleteDocuments,
        StudioCapability.ArchiveStreams,
        StudioCapability.ControlDaemon,
        StudioCapability.RebuildProjections,
        StudioCapability.CorrectProgression,
        StudioCapability.ApplySchemaChanges,
        StudioCapability.CompactStreams,
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
    ];

    private static readonly IReadOnlyList<string> Main = ["main"];

    private readonly IOptions<FisherOptions> options;
    private readonly IShellSettings shell;

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public FisherSettings(IOptions<FisherOptions> options, IShellSettings shell)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shell);
        this.options = options;
        this.shell = shell;
    }

    private FisherOptions Value => options.Value;

    /// <inheritdoc />
    public string ProductName => shell.ProductName;

    /// <inheritdoc />
    public string OptionsTypeName => FisherText.OptionsName;

    /// <inheritdoc />
    public string CapabilitiesTypeName => nameof(FisherCapabilities);

    /// <inheritdoc />
    public DatabaseText Text => FisherText.Instance;

    /// <inheritdoc />
    public string Title => shell.Title;

    /// <inheritdoc />
    public string TrimmedPath => shell.TrimmedPath;

    /// <inheritdoc />
    public string EscapedPath => shell.EscapedPath;

    /// <inheritdoc />
    public bool HasCustomPath => shell.HasCustomPath;

    /// <inheritdoc />
    public string? ApplicationPath => shell.ApplicationPath;

    /// <inheritdoc />
    public string? AuthorizationPolicy => shell.AuthorizationPolicy;

    /// <inheritdoc />
    public string? ScopePolicy => Value.StoreAuthorizationPolicy;

    /// <inheritdoc />
    public string? WritePolicy => Value.WriteAuthorizationPolicy;

    /// <inheritdoc />
    public bool ReadOnly => shell.ReadOnly || Value.ReadOnly;

    /// <inheritdoc />
    /// <remarks>The switch that is on: the shell's when it is, else this module's - which is also the one a host reads to learn which switch exists.</remarks>
    public string ReadOnlyOptionName => shell.ReadOnly ? shell.ReadOnlyOptionName : ((IDatabaseCoreSettings) this).OptionName("ReadOnly");

    /// <inheritdoc />
    public TimeSpan RefreshInterval => shell.RefreshInterval;

    /// <inheritdoc />
    public IReadOnlyList<StudioCapability> Capabilities => Offered;

    /// <inheritdoc />
    public bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public int DefaultPageSize => Value.DefaultPageSize;

    /// <inheritdoc />
    public int MaxPageSize => Value.MaxPageSize;

    /// <inheritdoc />
    public int MaxSqlConsoleRows => Value.MaxSqlConsoleRows;

    /// <inheritdoc />
    public int MaxInlineValueBytes => Value.MaxInlineValueBytes;

    /// <inheritdoc />
    public long ExactCountThreshold => Value.ExactCountThreshold;

    /// <inheritdoc />
    public TimeSpan QueryTimeout => Value.QueryTimeout;

    /// <inheritdoc />
    /// <remarks><c>main</c>, always: a SQLite file has the one schema, and an attached database is refused by the read guard, so there is no other to browse. A host cannot widen it.</remarks>
    public IReadOnlyList<string> BrowsableSchemas => Main;

    /// <inheritdoc />
    /// <remarks>Always <see langword="null" />: the pages the module brings have no document types to hide.</remarks>
    public Func<Type, bool>? IsDocumentTypeVisible => null;

    /// <inheritdoc />
    /// <remarks>The SQLite pages' home, which is where the module's pages are served until it has a home of its own.</remarks>
    public string DatabaseHomeRoute => SqliteRoutes.Root;

    /// <inheritdoc />
    public JsonCopyDialect JsonCopyDialect => JsonCopyDialect.ExtractFunctions;

    /// <inheritdoc />
    /// <remarks>Always <see langword="null" />: the module lists the application's Fisher stores as its sources (<see cref="FisherSourceProvider" />) and has no label of its own for them; the shared pickers use the descriptor's nouns.</remarks>
    public string? SourceLabel => null;

    /// <inheritdoc />
    public TimeSpan RebuildShardTimeout => Value.RebuildShardTimeout;

    /// <inheritdoc />
    /// <remarks>Always empty: the page's colours follow the per-shard thresholds Fisher stores in <c>fi_event_progression</c>, so the module has no option of its own to map.</remarks>
    public IReadOnlyDictionary<string, StoreLagThreshold> ProjectionLagThresholds => NoThresholds;

    /// <inheritdoc />
    public StoreText StoreText => FisherStoreText.Instance;

    /// <summary>
    /// The <see cref="FisherCapabilities" /> property behind <paramref name="capability" />. A capability this module does not offer (<see cref="StudioCapability.ManageDeadLetters" />,
    /// <see cref="StudioCapability.RunLinqQueries" /> and <see cref="StudioCapability.ViewDatabaseActivity" />) answers <see langword="false" />, not a throw: the store kit's pages ask about
    /// them without knowing which module they are drawn for, so "not offered" is simply "off".
    /// </summary>
    internal static bool IsConfigured(FisherCapabilities capabilities, StudioCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capability switch
        {
            StudioCapability.EditDocuments => capabilities.EditDocuments,
            StudioCapability.DeleteDocuments => capabilities.DeleteDocuments,
            StudioCapability.ArchiveStreams => capabilities.ArchiveStreams,
            StudioCapability.ControlDaemon => capabilities.ControlDaemon,
            StudioCapability.RebuildProjections => capabilities.RebuildProjections,
            StudioCapability.CorrectProgression => capabilities.CorrectProgression,
            StudioCapability.ApplySchemaChanges => capabilities.ApplySchemaChanges,
            StudioCapability.CompactStreams => capabilities.CompactStreams,
            StudioCapability.RunSql => capabilities.RunSql,
            StudioCapability.BrowseDatabase => capabilities.BrowseDatabase,
            StudioCapability.ViewDefinitions => capabilities.ViewDefinitions,
            StudioCapability.ManageDeadLetters or StudioCapability.RunLinqQueries or StudioCapability.ViewDatabaseActivity => false,
            _ => throw new ArgumentOutOfRangeException(
                nameof(capability),
                capability,
                "A capability was added to the enum and neither offered nor refused by the Fisher module: place it here deliberately."),
        };
    }
}
