using DataStudio.Postgres.Services.Settings;
using DataStudio.Services.Settings;

using Microsoft.Extensions.Options;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Marten.Services;

/// <summary>
/// The Marten module's <see cref="IStudioSettings" />: the database kit's adapter (<see cref="DatabaseModuleSettings{TOptions}" />) over <see cref="MartenOptions" />, with what only the
/// Postgres engine and the store kit read of them.
/// </summary>
internal sealed class MartenSettings : DatabaseModuleSettings<MartenOptions>, IStudioSettings, IStoreSettings
{
    /// <summary>The settings over <paramref name="options" />, answering the shell's members from <paramref name="shell" />, the container's own.</summary>
    public MartenSettings(IOptions<MartenOptions> options, IShellSettings shell)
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
    public StoreText StoreText => MartenStoreText.Instance;

    /// <inheritdoc />
    /// <remarks>A link with a document type and a where clause opens the Query page's Marten mode, which reads one table and needs no capability.</remarks>
    public bool QueryOpensWithoutRunSql => true;

    /// <inheritdoc />
    public override string OptionsTypeName => nameof(MartenOptions);

    /// <inheritdoc />
    public override string CapabilitiesTypeName => nameof(MartenCapabilities);

    /// <inheritdoc />
    /// <remarks>The Marten module's own home, which the Postgres module's address redirects to in this host (issue #84).</remarks>
    public override string DatabaseHomeRoute => MartenRoutes.Root;

    /// <inheritdoc />
    public override StudioText Text => MartenText.Instance;

    /// <inheritdoc />
    /// <remarks>Every member: the Marten module offers all fourteen.</remarks>
    public override IReadOnlyList<StudioCapability> Capabilities => StudioCapabilityGuard.All;

    /// <inheritdoc />
    public override bool IsConfigured(StudioCapability capability) => IsConfigured(Value.Capabilities, capability);

    /// <inheritdoc />
    public override Func<Type, bool>? IsDocumentTypeVisible => Value.IsDocumentTypeVisible;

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
    /// The <see cref="MartenCapabilities" /> property behind <paramref name="capability" />.
    /// </summary>
    /// <remarks>
    /// The default arm throws rather than answering <see langword="false" />. A <c>_ =&gt; false</c> arm is
    /// how a capability added to the enum and forgotten here becomes a switch a host sets to
    /// <see langword="true" /> and the studio silently goes on refusing: the page names the option, the
    /// host sets it, and nothing changes. <c>StudioCapabilityGuardTests</c> walks every member so the
    /// omission fails a test rather than a support ticket.
    /// </remarks>
    internal static bool IsConfigured(MartenCapabilities capabilities, StudioCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capability switch
        {
            StudioCapability.EditDocuments => capabilities.EditDocuments,
            StudioCapability.DeleteDocuments => capabilities.DeleteDocuments,
            StudioCapability.ManageDeadLetters => capabilities.ManageDeadLetters,
            StudioCapability.RunSql => capabilities.RunSql,
            StudioCapability.BrowseDatabase => capabilities.BrowseDatabase,
            StudioCapability.ViewDatabaseActivity => capabilities.ViewDatabaseActivity,
            StudioCapability.RunLinqQueries => capabilities.RunLinqQueries,
            StudioCapability.ViewDefinitions => capabilities.ViewDefinitions,
            _ => throw new ArgumentOutOfRangeException(
                nameof(capability),
                capability,
                "No MartenCapabilities property is mapped to this capability."),
        };
    }

    /// <summary>
    /// <c>MartenOptions.Capabilities.X</c> - the option behind <paramref name="capability" />, for Marten-only code
    /// that has no settings object in hand. Shared code asks <see cref="StudioCapabilityGuard.OptionFor" />.
    /// </summary>
    internal static string CapabilityOption(StudioCapability capability) =>
        nameof(MartenOptions) + ".Capabilities." + capability;
}
