using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The Firebird module's <see cref="IDatabaseSettings" />: what <see cref="DatabaseModuleSettings{TOptions}" /> does not answer for every module.</summary>
internal sealed class FirebirdSettings : DatabaseModuleSettings<FirebirdOptions>, IHealthSettings
{
    /// <summary>
    /// The one schema the shared pages are given: Firebird 3 to 5 have none, so there is one that is the whole database, and no statement of the module writes it. It has the
    /// name Firebird 6 gives its default schema, so that an address written now still names the same objects then.
    /// </summary>
    internal const string Schema = "PUBLIC";

    /// <summary>The capabilities the Firebird module offers, in the chip's order. All are reads authorized like writes; the module has no mutating capability.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
        StudioCapability.ViewDatabaseActivity,
    ];

    private static readonly IReadOnlyList<string> Schemas = [Schema];

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public FirebirdSettings(IOptions<FirebirdOptions> options, IShellSettings shell)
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
    public override string OptionsTypeName => FirebirdText.OptionsName;

    /// <inheritdoc />
    public override string CapabilitiesTypeName => nameof(FirebirdCapabilities);

    /// <inheritdoc />
    public override DatabaseText Text => FirebirdText.Instance;

    /// <inheritdoc />
    public override IReadOnlyList<StudioCapability> Capabilities => Offered;

    /// <inheritdoc />
    public override bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public TimeSpan EffectiveHealthInterval => DatabaseOptionsBounds.EffectiveHealthInterval(Value.HealthInterval, RefreshInterval);

    /// <inheritdoc />
    /// <remarks>The one pseudo-schema, <see cref="Schema" />, which a host cannot widen.</remarks>
    public override IReadOnlyList<string> BrowsableSchemas => Schemas;

    /// <inheritdoc />
    public override string DatabaseHomeRoute => FirebirdRoutes.Root;

    /// <inheritdoc />
    /// <remarks>None: Firebird 3 to 5 have no JSON function, so an expression copied from here would run on none of them.</remarks>
    public override JsonCopyDialect JsonCopyDialect => JsonCopyDialect.None;

    /// <summary>
    /// The <see cref="FirebirdCapabilities" /> property behind <paramref name="capability" />. The default arm throws rather than answering <see langword="false" />: a capability this
    /// module does not have is never asked about by shared code, and one asked by mistake must fail a test rather than be silently off.
    /// </summary>
    internal static bool IsConfigured(FirebirdCapabilities capabilities, StudioCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capability switch
        {
            StudioCapability.RunSql => capabilities.RunSql,
            StudioCapability.BrowseDatabase => capabilities.BrowseDatabase,
            StudioCapability.ViewDefinitions => capabilities.ViewDefinitions,
            StudioCapability.ViewDatabaseActivity => capabilities.ViewDatabaseActivity,
            _ => throw new ArgumentOutOfRangeException(
                nameof(capability),
                capability,
                "FirebirdCapabilities has no property for this capability: the Firebird module does not offer it."),
        };
    }
}
