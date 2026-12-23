using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="IDatabaseSettings" />: the database kit's adapter (<see cref="DatabaseModuleSettings{TOptions}" />) over <see cref="FisherOptions" />, which the SQLite pages the
/// module brings read.
/// </summary>
internal sealed class FisherSettings : DatabaseModuleSettings<FisherOptions>, IStoreSettings, IHealthSettings
{
    /// <summary>The capabilities the Fisher module offers, in the chip's order: the mutating ones, then the three reads authorized like writes.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.EditDocuments,
        StudioCapability.DeleteDocuments,
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
    ];

    private static readonly IReadOnlyList<string> Main = ["main"];

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    /// <remarks>
    /// The module lists the application's Fisher stores as its sources (<see cref="FisherSourceProvider" />) and has no label of its own for them, so it names no source; the shared pickers
    /// use the descriptor's nouns.
    /// </remarks>
    public FisherSettings(IOptions<FisherOptions> options, IShellSettings shell)
        : base(options, shell, static value => new DatabaseModuleValues
        {
            ScopePolicy = value.StoreAuthorizationPolicy,
            WritePolicy = value.WriteAuthorizationPolicy,
            ReadOnly = value.ReadOnly,
            DefaultPageSize = value.DefaultPageSize,
            MaxPageSize = value.MaxPageSize,
            MaxSqlConsoleRows = value.MaxSqlConsoleRows,
            MaxInlineValueBytes = value.MaxInlineValueBytes,
            ExactCountThreshold = value.ExactCountThreshold,
            QueryTimeout = value.QueryTimeout,
        })
    {
    }

    /// <inheritdoc />
    public override string OptionsTypeName => FisherText.OptionsName;

    /// <inheritdoc />
    public override string CapabilitiesTypeName => nameof(FisherCapabilities);

    /// <inheritdoc />
    public override DatabaseText Text => FisherText.Instance;

    /// <inheritdoc />
    public override IReadOnlyList<StudioCapability> Capabilities => Offered;

    /// <inheritdoc />
    public override bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public TimeSpan EffectiveHealthInterval => DatabaseOptionsBounds.EffectiveHealthInterval(Value.HealthInterval, RefreshInterval);

    /// <inheritdoc />
    /// <remarks><c>main</c>, always: a SQLite file has the one schema, and an attached database is refused by the read guard, so there is no other to browse. A host cannot widen it.</remarks>
    public override IReadOnlyList<string> BrowsableSchemas => Main;

    /// <inheritdoc />
    /// <remarks>The SQLite pages' home, which is where the module's pages are served until it has a home of its own.</remarks>
    public override string DatabaseHomeRoute => SqliteRoutes.Root;

    /// <inheritdoc />
    public override JsonCopyDialect JsonCopyDialect => JsonCopyDialect.ExtractFunctions;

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
