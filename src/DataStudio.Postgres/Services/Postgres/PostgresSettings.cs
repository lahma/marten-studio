using Microsoft.Extensions.Options;

using DataStudio.Postgres.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The Postgres module's <see cref="IStudioSettings" />: the database kit's adapter (<see cref="DatabaseModuleSettings{TOptions}" />) over <see cref="PostgresOptions" />, with what only the
/// Postgres engine reads of them.
/// </summary>
internal sealed class PostgresSettings : DatabaseModuleSettings<PostgresOptions>, IStudioSettings
{
    /// <summary>The four capabilities the Postgres module offers, in the chip's order.</summary>
    internal static IReadOnlyList<StudioCapability> Offered { get; } =
    [
        StudioCapability.RunSql,
        StudioCapability.BrowseDatabase,
        StudioCapability.ViewDefinitions,
        StudioCapability.ViewDatabaseActivity,
    ];

    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public PostgresSettings(IOptions<PostgresOptions> options, IShellSettings shell)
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
    public override string OptionsTypeName => nameof(PostgresOptions);

    /// <inheritdoc />
    public override string CapabilitiesTypeName => nameof(PostgresCapabilities);

    /// <inheritdoc />
    public override StudioText Text => PostgresText.Instance;

    /// <inheritdoc />
    /// <remarks>The four reads authorized like writes; the Postgres module has no mutating capability.</remarks>
    public override IReadOnlyList<StudioCapability> Capabilities => Offered;

    /// <inheritdoc />
    public override bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public override string DatabaseHomeRoute => PostgresRoutes.Root;

    /// <inheritdoc />
    public int MaxStudioConnections => Value.MaxStudioConnections;

    /// <inheritdoc />
    public string? StudioApplicationName => Value.StudioApplicationName;

    /// <inheritdoc />
    /// <remarks><c>HealthInterval</c>, or the shell's <c>RefreshInterval</c> when that is longer: the advisor never runs faster than a page polls.</remarks>
    public TimeSpan EffectiveHealthInterval => DatabaseOptionsBounds.EffectiveHealthInterval(Value.HealthInterval, RefreshInterval);

    /// <inheritdoc />
    public string? SqlConsoleRole => Value.SqlConsoleRole;

    /// <inheritdoc />
    public override IReadOnlyList<string> BrowsableSchemas =>
        Value.BrowsableSchemas as IReadOnlyList<string> ?? [.. Value.BrowsableSchemas];

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> AcceptedChecks => Value.AcceptedCheckReasons;

    /// <inheritdoc />
    public override JsonCopyDialect JsonCopyDialect => JsonCopyDialect.ArrowOperators;

    /// <summary>
    /// The <see cref="PostgresCapabilities" /> property behind <paramref name="capability" />. The default arm throws
    /// rather than answering <see langword="false" />, as the Marten module's does: a capability this studio does not have is
    /// never asked about by shared code, and one asked by mistake must fail a test rather than be silently off.
    /// </summary>
    internal static bool IsConfigured(PostgresCapabilities capabilities, StudioCapability capability)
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
                "PostgresCapabilities has no property for this capability: the Postgres module does not offer it."),
        };
    }
}
