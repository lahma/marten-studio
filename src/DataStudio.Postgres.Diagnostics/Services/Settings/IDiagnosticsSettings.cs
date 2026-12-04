using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Settings;

/// <summary>
/// Everything the diagnostics engine reads from a host's options, behind one interface - so that no engine type names an
/// options type, and so that <c>AddPostgresDiagnostics()</c> and a studio's <c>Add…()</c> answer it from their own.
/// </summary>
/// <remarks>
/// <para>
/// <b>Live, never a copy,</b> as <see cref="IDiagnosticsSettings" />'s members are: an implementation reads its options object
/// on every access. It never connects, never resolves a source and never throws for a value the host set - options
/// validation has already refused an invalid configuration - and it is a singleton: nothing on it is about a visitor.
/// </para>
/// <para>
/// A studio's <c>IDiagnosticsSettings</c> extends this with everything only a UI reads - the path, the policies, the
/// capabilities, the page sizes - and one object answers both in a host that registers a studio.
/// </para>
/// </remarks>
internal interface IDiagnosticsSettings : IDatabaseCoreSettings
{
    /// <summary>
    /// Every sentence the shared studio says in this module's own words (<see cref="StudioText" />), which is every sentence of <see cref="DatabaseText" /> and the
    /// engine's own besides. This member has no default implementation, so a module's settings must say, and no shared code falls back to one module's
    /// words when it is given none: every service reads the registered settings' words, and a host with no studio is read in the engine's own
    /// (<c>PostgresText.DiagnosticsInstance</c>).
    /// </summary>
    new StudioText Text { get; }

    /// <summary>
    /// The words the database kit reads, which are <see cref="Text" />.
    /// </summary>
    DatabaseText IDatabaseCoreSettings.Text => Text;

    /// <summary>
    /// Issue #84: the home page of the module that owns the databases: <c>postgres</c> is the engine's own answer, and the Postgres module's; the Marten
    /// module supplies its own (<c>marten</c>), because its home is the one the Postgres module's address redirects to. The engine names no module but
    /// its own.
    /// </summary>
    string IDatabaseCoreSettings.DatabaseHomeRoute => PostgresRoutes.Root;

    /// <summary>The health sweep interval, never shorter than <c>RefreshInterval</c>.</summary>
    TimeSpan EffectiveHealthInterval { get; }

    /// <summary>The role the console, the browser's reads and plans run as (<c>SET LOCAL ROLE</c>), or <see langword="null" />.</summary>
    string? SqlConsoleRole { get; }

    /// <summary>Issue #44: the most connections the studio holds of each pool at a time (<c>MaxStudioConnections</c>).</summary>
    int MaxStudioConnections => Internal.Sql.StudioConnectionPools.DefaultMax;

    /// <summary>
    /// Issue #44: the <c>application_name</c> the studio's sessions carry: the host's, <c>""</c> for the application's own, or
    /// <see langword="null" /> for the derived one (<c>StudioApplicationName</c>).
    /// </summary>
    string? StudioApplicationName => null;

    /// <summary>
    /// Issue #44: the name the derived session name ends with: <c>Data Studio</c>, or the engine's own on a host with no studio.
    /// </summary>
    string SessionProduct => "Data Studio";

    /// <summary>
    /// The checks the host accepted, by code with its reason (<c>AcceptedChecks</c>), keys compared ignoring case. Host
    /// configuration, validated at startup. Empty by default, so a settings object built without one accepts nothing.
    /// </summary>
    IReadOnlyDictionary<string, string> AcceptedChecks => EmptyAcceptedChecks.Instance;
}

/// <summary>The accepted checks of a settings object that has none.</summary>
internal static class EmptyAcceptedChecks
{
    /// <summary>No check accepted, keys compared ignoring case.</summary>
    public static IReadOnlyDictionary<string, string> Instance { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>The sentences built from <see cref="IDiagnosticsSettings" /> that more than one place writes.</summary>
internal static class DiagnosticsSettingsText
{
    /// <summary>
    /// The source picker's label: what <paramref name="settings" /> says for this configuration, or the descriptor's.
    /// </summary>
    public static string SourceLabelOf(this IDiagnosticsSettings settings, DiagnosticsDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(descriptor);
        return settings.SourceLabel ?? descriptor.SourceLabel;
    }
}
