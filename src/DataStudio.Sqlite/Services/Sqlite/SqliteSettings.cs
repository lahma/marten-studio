using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The SQLite module's <see cref="IDatabaseSettings" />: the database kit's adapter (<see cref="DatabaseModuleSettings{TOptions}" />) over <see cref="SqliteOptions" />.
/// </summary>
internal sealed class SqliteSettings : DatabaseModuleSettings<SqliteOptions>, IHealthSettings
{
    /// <summary>The three capabilities the SQLite module offers, in the chip's order. All three are reads authorized like writes; the module has no mutating capability.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
    ];

    private static readonly IReadOnlyList<string> Main = ["main"];

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public SqliteSettings(IOptions<SqliteOptions> options, IShellSettings shell)
        : base(options, shell, static value => new DatabaseModuleValues
        {
            ScopePolicy = value.SourceAuthorizationPolicy,
            WritePolicy = value.WriteAuthorizationPolicy,
            ReadOnly = value.ReadOnly,
            DefaultPageSize = value.DefaultPageSize,
            MaxPageSize = value.MaxPageSize,
            MaxSqlConsoleRows = value.MaxSqlConsoleRows,
            MaxInlineValueBytes = value.MaxInlineValueBytes,
            ExactCountThreshold = value.ExactCountThreshold,
            QueryTimeout = value.QueryTimeout,
            NamedSources = value.DataSources.Count + value.DatabaseSources.Count,
        })
    {
    }

    /// <inheritdoc />
    public override string OptionsTypeName => SqliteText.OptionsName;

    /// <inheritdoc />
    public override string CapabilitiesTypeName => nameof(SqliteCapabilities);

    /// <inheritdoc />
    public override DatabaseText Text => SqliteText.Instance;

    /// <inheritdoc />
    public override IReadOnlyList<StudioCapability> Capabilities => Offered;

    /// <inheritdoc />
    public override bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public TimeSpan EffectiveHealthInterval => DatabaseOptionsBounds.EffectiveHealthInterval(Value.HealthInterval, RefreshInterval);

    /// <inheritdoc />
    /// <remarks>
    /// <c>main</c>, always: a SQLite file has the one schema, and an attached database is refused by the read guard, so there is no other to browse. A host cannot widen it.
    /// </remarks>
    public override IReadOnlyList<string> BrowsableSchemas => Main;

    /// <inheritdoc />
    public override string DatabaseHomeRoute => SqliteRoutes.Root;

    /// <inheritdoc />
    public override JsonCopyDialect JsonCopyDialect => JsonCopyDialect.ExtractFunctions;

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
