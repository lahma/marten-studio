using System.Reflection;

using Marten;

using Npgsql;

namespace DataStudio.Marten.Services.Configuration;

/// <summary>The packages of a Marten host's stack, as the kit's open <see cref="RuntimePackage" />: Marten, Weasel and Npgsql beside the two every store module brings.</summary>
internal static class MartenPackages
{
    /// <summary>Every package the Marten module reports, in the order it lists them.</summary>
    public static IReadOnlyList<RuntimePackage> All { get; } =
        [RuntimePackage.Marten, RuntimePackage.JasperFx, RuntimePackage.JasperFxEvents, RuntimePackage.WeaselCore, RuntimePackage.WeaselPostgresql, RuntimePackage.Npgsql];
}

/// <summary>The Marten module's packages, spelled as members of the kit's <see cref="RuntimePackage" />.</summary>
internal static class MartenRuntimePackageExtensions
{
    extension(RuntimePackage)
    {
        /// <summary><c>Marten</c>.</summary>
        public static RuntimePackage Marten => new("Marten");

        /// <summary><c>Weasel.Core</c>, which Marten brings - the migration model.</summary>
        public static RuntimePackage WeaselCore => new("Weasel.Core");

        /// <summary><c>Weasel.Postgresql</c>, which Marten brings - the Postgres schema objects.</summary>
        public static RuntimePackage WeaselPostgresql => new("Weasel.Postgresql");

        /// <summary><c>Npgsql</c>, which Weasel brings.</summary>
        public static RuntimePackage Npgsql => new("Npgsql");
    }
}

/// <summary>
/// The Marten this host runs, and the packages it brought: the F1 half of the plan's "floor plus run-time
/// light-up".
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the informational version, and never <see cref="AssemblyName.Version" />.</b> A strong-named
/// library is free to keep its assembly version fixed across releases so that binding redirects are never
/// needed, and a floor check against a fixed number would say every host runs the floor. The informational
/// version is what the package's build stamped - <c>9.31.0+&lt;commit&gt;</c> - and the part before the
/// <c>+</c> is the NuGet version. When an assembly carries none, the version is unknown rather than guessed.
/// </para>
/// <para>
/// <b>Read once.</b> The assemblies of a running process do not change, so <see cref="Current" /> is computed
/// on first use and kept. A test that needs an older or newer host builds one with
/// <see cref="ForVersions" />; such a runtime answers feature questions from its versions alone
/// (<see cref="RuntimeFeature.IsAvailable" />), because the probes can only ever see the assemblies this
/// process actually loaded.
/// </para>
/// </remarks>
internal sealed class MartenRuntime
{
    private static readonly Lazy<MartenRuntime> Detected = new(Detect, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Dictionary<RuntimePackage, RuntimeComponent> components;

    private MartenRuntime(IEnumerable<RuntimeComponent> components, bool isProcessRuntime)
    {
        this.components = components.ToDictionary(static x => x.Package);
        IsProcessRuntime = isProcessRuntime;
    }

    /// <summary>The runtime of this process: the assemblies it loaded, and the probes over them.</summary>
    public static MartenRuntime Current => Detected.Value;

    /// <summary>
    /// Whether this describes the assemblies the process loaded, so a probe's answer is about it - or a
    /// runtime a test made up, which only versions can answer for.
    /// </summary>
    public bool IsProcessRuntime { get; }

    /// <summary>Every package, in <see cref="MartenPackages.All" /> order.</summary>
    public IReadOnlyList<RuntimeComponent> Components =>
        [.. MartenPackages.All.Select(x => components[x])];

    /// <summary>The resolved version of <paramref name="package" />, or <see langword="null" /> when unknown.</summary>
    public Version? VersionOf(RuntimePackage package) =>
        components.TryGetValue(package, out RuntimeComponent? component) ? component.Version : null;

    /// <summary>"Marten 9.39.0", "JasperFx.Events 2.74.0" - or "Marten (version unknown)".</summary>
    public string Describe(RuntimePackage package) =>
        VersionOf(package) is { } version
            ? PackageName(package) + " " + Format(version)
            : PackageName(package) + " (version unknown)";

    /// <summary>
    /// What this host runs, as a person thinks of it - its Marten - with <paramref name="package" />'s own
    /// version in parentheses when the feature in question is that package's: "Marten 9.39.0 (JasperFx.Events
    /// 2.74.0)". A remedy says "Marten 9.50+", so the answer leads with the Marten it is compared to.
    /// </summary>
    public string DescribeHost(RuntimePackage package) =>
        package == RuntimePackage.Marten
            ? Describe(RuntimePackage.Marten)
            : Describe(RuntimePackage.Marten) + " (" + Describe(package) + ")";

    /// <summary>A runtime with exactly these versions, for a test about an older or newer host.</summary>
    /// <param name="versions">The versions, by package; a package not named is unknown.</param>
    public static MartenRuntime ForVersions(IReadOnlyDictionary<RuntimePackage, string> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);

        return new MartenRuntime(
            MartenPackages.All.Select(package => versions.TryGetValue(package, out string? text)
                ? new RuntimeComponent(package, PackageName(package), ParseVersion(text), text)
                : new RuntimeComponent(package, PackageName(package), null, null)),
            isProcessRuntime: false);
    }

    /// <summary>The package name as NuGet spells it.</summary>
    public static string PackageName(RuntimePackage package) => package.Name;

    /// <summary>
    /// A type that lives in <paramref name="package" />'s assembly - what the version is read off.
    /// </summary>
    /// <remarks>
    /// <c>MartenRuntimeProbeTests</c> asserts every one of these lives in an assembly of the package's own
    /// name, so a type that moves to another assembly in a later release fails a test rather than quietly
    /// reporting the wrong package's version.
    /// </remarks>
    internal static Type AnchorType(RuntimePackage package) =>
        package == RuntimePackage.Marten ? typeof(DocumentStore)
        : package == RuntimePackage.JasperFx ? typeof(JasperFx.AutoCreate)
        : package == RuntimePackage.JasperFxEvents ? typeof(JasperFx.Events.IEvent)
        : package == RuntimePackage.WeaselCore ? typeof(Weasel.Core.SchemaMigrationException)
        : package == RuntimePackage.WeaselPostgresql ? typeof(Weasel.Postgresql.Tables.Table)
        : package == RuntimePackage.Npgsql ? typeof(NpgsqlConnection)
        : throw new ArgumentOutOfRangeException(nameof(package), package, "No anchor type is mapped to this package.");

    /// <summary>
    /// The NuGet version an informational version names: the part before any <c>+</c> (build metadata) or
    /// <c>-</c> (a prerelease label), as a <see cref="Version" />; <see langword="null" /> when that is not one.
    /// </summary>
    internal static Version? ParseVersion(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational))
        {
            return null;
        }

        string text = informational.Trim();
        int cut = text.IndexOfAny(['+', '-']);
        if (cut >= 0)
        {
            text = text[..cut];
        }

        return Version.TryParse(text, out Version? version) ? version : null;
    }

    /// <summary>A version in the three parts NuGet prints.</summary>
    internal static string Format(Version version) => RuntimeVersions.Format(version);

    private static MartenRuntime Detect() =>
        new(MartenPackages.All.Select(Read), isProcessRuntime: true);

    private static RuntimeComponent Read(RuntimePackage package)
    {
        string? informational = null;

        try
        {
            informational = AnchorType(package).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A version is a fact for a person to read; one that cannot be read is "unknown", never a fault
            // on the Configuration page or in an advisor that only wanted to word a remedy.
        }

        return new RuntimeComponent(package, PackageName(package), ParseVersion(informational), informational);
    }
}
