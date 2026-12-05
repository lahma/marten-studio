using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The SQLite module's <see cref="IDatabaseSettings" />: a live adapter over <see cref="SqliteOptions" /> and the shell's settings.
/// </summary>
/// <remarks>
/// Every member reads its options again, so <c>MapDataStudio(pattern)</c>'s write of <c>DataStudioOptions.Path</c> onto the resolved instance after startup is seen by every
/// shared component. What belongs to the shell - the mount, the title, the entry policy, the poll interval - is answered from the shell's settings; <see cref="ReadOnly" /> is
/// either switch's (the shell's turns every module's capabilities off, this module's only its own).
/// </remarks>
internal sealed class SqliteSettings : IDatabaseSettings
{
    /// <summary>The three capabilities the SQLite module offers, in the chip's order. All three are reads authorized like writes; the module has no mutating capability.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
    ];

    private static readonly IReadOnlyList<string> Main = ["main"];

    private readonly IOptions<SqliteOptions> options;
    private readonly IShellSettings shell;

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public SqliteSettings(IOptions<SqliteOptions> options, IShellSettings shell)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shell);
        this.options = options;
        this.shell = shell;
    }

    private SqliteOptions Value => options.Value;

    /// <inheritdoc />
    public string ProductName => shell.ProductName;

    /// <inheritdoc />
    public string OptionsTypeName => SqliteText.OptionsName;

    /// <inheritdoc />
    public string CapabilitiesTypeName => nameof(SqliteCapabilities);

    /// <inheritdoc />
    public DatabaseText Text => SqliteText.Instance;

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
    public string? ScopePolicy => Value.SourceAuthorizationPolicy;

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
    /// <remarks>
    /// <c>main</c>, always: a SQLite file has the one schema, and an attached database is refused by the read guard, so there is no other to browse. A host cannot widen it.
    /// </remarks>
    public IReadOnlyList<string> BrowsableSchemas => Main;

    /// <inheritdoc />
    /// <remarks>Always <see langword="null" />: the SQLite module has no document types, so none can be hidden.</remarks>
    public Func<Type, bool>? IsDocumentTypeVisible => null;

    /// <inheritdoc />
    public string DatabaseHomeRoute => SqliteRoutes.Root;

    /// <inheritdoc />
    public JsonCopyDialect JsonCopyDialect => JsonCopyDialect.ExtractFunctions;

    /// <inheritdoc />
    /// <remarks>
    /// "Source" once <c>AddDataSource</c> or <c>AddDatabaseSource</c> named one - the only configurations with a source picker, and the ones where a host source's database picker,
    /// "Database", sits beside it - and otherwise the descriptor's "Database", which names the one data source in the unavailable and refusal sentences.
    /// </remarks>
    public string? SourceLabel => Value.DataSources.Count + Value.DatabaseSources.Count > 0 ? "Source" : null;

    /// <summary>
    /// The <see cref="SqliteCapabilities" /> property behind <paramref name="capability" />. The default arm throws rather than answering <see langword="false" />: a capability this
    /// module does not have is never asked about by shared code, and one asked by mistake must fail a test rather than be silently off.
    /// </summary>
    internal static bool IsConfigured(SqliteCapabilities capabilities, StudioCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capability switch
        {
            StudioCapability.RunSql => capabilities.RunSql,
            StudioCapability.BrowseDatabase => capabilities.BrowseDatabase,
            StudioCapability.ViewDefinitions => capabilities.ViewDefinitions,
            _ => throw new ArgumentOutOfRangeException(
                nameof(capability),
                capability,
                "SqliteCapabilities has no property for this capability: the SQLite module does not offer it."),
        };
    }
}
