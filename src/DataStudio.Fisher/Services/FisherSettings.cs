using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="IDatabaseSettings" />: a live adapter over <see cref="FisherOptions" /> and the shell's settings, which the SQLite pages the module brings read.
/// </summary>
/// <remarks>
/// Every member reads its options again, so <c>MapDataStudio(pattern)</c>'s write of <c>DataStudioOptions.Path</c> onto the resolved instance after startup is seen by every shared
/// component. What belongs to the shell - the mount, the title, the entry policy, the poll interval - is answered from the shell's settings; <see cref="ReadOnly" /> is either
/// switch's (the shell's turns every module's capabilities off, this module's only its own).
/// </remarks>
internal sealed class FisherSettings : IDatabaseSettings
{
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
    /// <remarks>Always <see langword="null" />: the module lists the application's Fisher stores as its sources (<see cref="FisherSourceProvider" />) and has no label of its own for them; the shared pickers use the descriptor's nouns.</remarks>
    public string? SourceLabel => null;

    /// <summary>
    /// The <see cref="FisherCapabilities" /> property behind <paramref name="capability" />. The default arm throws rather than answering <see langword="false" />: a capability this
    /// module does not have is never asked about by shared code, and one asked by mistake must fail a test rather than be silently off.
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
            _ => throw new ArgumentOutOfRangeException(
                nameof(capability),
                capability,
                "FisherCapabilities has no property for this capability: the Fisher module does not offer it."),
        };
    }
}
