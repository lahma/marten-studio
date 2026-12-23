using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Services.Health;

/// <summary>Every health check of the Postgres engine and of the studio built on it: a <see cref="HealthRegistry" /> of their areas.</summary>
/// <remarks>
/// <b>One public constructor, which the container can satisfy only with a studio registered.</b> A test that wants
/// exactly its own checks uses <see cref="ForTypes(IEnumerable{Type}, IStudioRuntime?)" />. A public constructor taking
/// <c>IEnumerable&lt;Type&gt;</c> was a trap: the container treats any <c>IEnumerable&lt;T&gt;</c> as resolvable - to an
/// empty list - and picks the greediest constructor it can satisfy, so every real host got a registry with no checks in
/// it. The descriptor is resolvable only where a studio registered one, and then it is the list to use. (A parameterless
/// constructor over the engine's own assembly existed until PS-1e: it resolved features against no runtime, so it would
/// have thrown the day a check required one, and after the move it would have found the shared checks alone. Nothing but
/// tests used it, and they now build the studio's own registry.)
/// </remarks>
internal sealed class HealthCheckRegistry : HealthRegistry
{
    /// <summary>Every check in the assemblies <paramref name="descriptor" /> names, resolved against the studio's runtime.</summary>
    /// <param name="descriptor">The studio's descriptor.</param>
    /// <param name="runtime">The studio's runtime, or <see langword="null" /> for a studio that registers none.</param>
    /// <param name="settings">
    /// The studio's settings, whose words title a check its own way (<see cref="StudioText.CheckTitles" />), or
    /// <see langword="null" /> for the attributes' titles.
    /// </param>
    public HealthCheckRegistry(DiagnosticsDescriptor descriptor, IStudioRuntime? runtime = null, IDiagnosticsSettings? settings = null)
        : this(
            DiscoverAll((descriptor ?? throw new ArgumentNullException(nameof(descriptor))).HealthCheckAssemblies),
            runtime ?? NoStudioRuntime.Instance,
            settings?.Text)
    {
    }

    private HealthCheckRegistry(
        IReadOnlyList<(Type Type, IReadOnlySet<StudioSourceKind>? SourceKinds)> checks,
        IStudioRuntime runtime,
        StudioText? text = null)
        : base(PostgresHealthAreas.Table, checks, runtime, text is null ? null : text.CheckTitle)
    {
    }

    /// <summary>Exactly these checks, each run against every kind of source, for a test that sweeps something it made up.</summary>
    /// <param name="checkTypes">The check classes.</param>
    /// <param name="runtime">
    /// The runtime their <c>RequiresFeature</c> is resolved against, or <see langword="null" /> for none - which refuses a
    /// check that requires a feature.
    /// </param>
    /// <exception cref="InvalidOperationException">One of them breaks a rule; the message lists every problem.</exception>
    internal static HealthCheckRegistry ForTypes(IEnumerable<Type> checkTypes, IStudioRuntime? runtime = null)
    {
        ArgumentNullException.ThrowIfNull(checkTypes);
        return new HealthCheckRegistry([.. checkTypes.Select(static x => (x, (IReadOnlySet<StudioSourceKind>?) null))], runtime ?? NoStudioRuntime.Instance);
    }

    /// <summary>Exactly these checks, each run against the kinds of source it names, for a test of the source filter.</summary>
    /// <param name="checks">The check classes, each with its source kinds (<see langword="null" /> for every kind).</param>
    /// <param name="runtime">The runtime, as <see cref="ForTypes(IEnumerable{Type}, IStudioRuntime?)" />.</param>
    internal static HealthCheckRegistry ForTypes(
        IEnumerable<(Type CheckType, IReadOnlySet<StudioSourceKind>? SourceKinds)> checks,
        IStudioRuntime? runtime = null)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return new HealthCheckRegistry([.. checks], runtime ?? NoStudioRuntime.Instance);
    }

    /// <summary>The metadata of one check class. It must carry the attribute.</summary>
    /// <param name="checkType">The check class.</param>
    /// <param name="runtime">The runtime its <c>RequiresFeature</c> is resolved against, or <see langword="null" /> for none.</param>
    /// <param name="text">
    /// The studio's words, whose <see cref="StudioText.CheckTitles" /> may title the check its own way; <see langword="null" />
    /// for the attribute's title. The docs heading is the attribute's title either way (<see cref="HealthCheckInfo.DocsTitle" />).
    /// </param>
    internal static HealthCheckInfo Describe(Type checkType, IStudioRuntime? runtime = null, StudioText? text = null) =>
        HealthRegistry.Describe(checkType, runtime, text is null ? null : text.CheckTitle);

    /// <summary>Everything wrong with a set of check classes of these areas (<see cref="HealthRegistry.Problems(IReadOnlyList{Type}, HealthAreaTable, IStudioRuntime?)" />).</summary>
    /// <param name="checkTypes">The check classes.</param>
    /// <param name="runtime">The runtime whose probe table a required feature must be in, or <see langword="null" /> for none.</param>
    internal static IReadOnlyList<string> Problems(IReadOnlyList<Type> checkTypes, IStudioRuntime? runtime = null) =>
        HealthRegistry.Problems(checkTypes, PostgresHealthAreas.Table, runtime);

    /// <summary>The area whose codes begin with <paramref name="letter" />, or <see langword="null" /> for none.</summary>
    /// <param name="letter">A code's first letter.</param>
    internal static HealthArea? AreaOf(char letter) =>
        PostgresHealthAreas.Table.Of(letter) is { } area ? PostgresHealthAreas.AreaOf(area) : null;
}
