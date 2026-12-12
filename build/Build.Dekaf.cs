using System;
using System.Xml.Linq;

using Fallout.Common;

using Serilog;

/// <summary>
/// Which Dekaf the projects that reach it are restored, compiled and tested against (the Dekaf driver, DataStudio.Kafka.Dekaf, and the Kafka test projects and sample that
/// reach it through the driver) - the floor DataStudio.Kafka.Dekaf depends on, or the newest release CI also tests (docs/maintainers/package-budget-changes.md, 2026-12-02).
/// </summary>
/// <remarks>
/// <para>
/// Both versions live in <c>Directory.Packages.props</c> and nowhere else: <c>DataStudioDekafFloor</c> and
/// <c>DataStudioDekafLatest</c>. This file only reads them (with <see cref="ReadPackagesProperty"/> and
/// <see cref="ExactVersion"/>, Build.Marten.cs's), so bumping either one is an edit to that file and to nothing in
/// <c>build/</c> or <c>.github/</c>. The <c>marten-latest</c> workflow sets <c>DEKAF_VERSION: latest</c>, which
/// Fallout binds to <see cref="DekafVersion"/>; every other workflow, and every local run that does not ask, gets
/// the floor. A test project that no moved version reaches is skipped there (Build.Switches.cs).
/// </para>
/// <para>
/// Unlike Confluent's, the central rows are <em>conditional</em> (<c>DataStudioKafkaDekafDriver</c>, set by the driver project alone: an unconditional
/// <c>Dekaf</c> row would write Dekaf into the nuspec of the Wolverine adapter), and the packed nuspec carries no range, only a minimum, as NuGet reads a bare version. The property
/// still goes to the whole solution, all the same: only the driver (and what references the driver) reads it, so no other project is affected, and it is passed to Restore, Compile and Test
/// <em>always</em>, the floor included, so that an environment variable of that name (MSBuild reads every environment variable as a property) cannot quietly change what a Fallout run tests;
/// Restore needs it as much as Compile does, because Compile runs <c>--no-restore</c>.
/// </para>
/// <para>
/// <c>Pack</c> refuses any version but the floor (<see cref="AssertPackingAtTheDekafFloor"/>), and the driver project's own <c>KafkaDekafPackOnlyAtTheDekafFloor</c> error is the second guard
/// for a bare <c>dotnet pack</c>. DataStudio.Kafka.Dekaf is the one package that depends on Dekaf, and the guard keeps it from raising a host's Dekaf by being packed on the latest leg.
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>The MSBuild property <c>Directory.Packages.props</c> takes the Dekaf version from; Pack says it explicitly, at the floor, for the same reason it says the others.</summary>
    const string DekafVersionProperty = "DataStudioDekafVersion";

    [Parameter("The Dekaf version the Dekaf driver, DataStudio.Kafka.Dekaf, and the projects that reach it are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Kafka.Dekaf depends on, and the only one Pack packs at), 'latest' (the " +
               "newest release CI tests, pinned in Directory.Packages.props), or an exact version such as 1.31.0. " +
               "(env: DEKAF_VERSION)")]
    readonly string DekafVersion;

    /// <summary><c>DataStudioDekafFloor</c> from <c>Directory.Packages.props</c>: the Dekaf version the Dekaf driver is packed at, and the only one.</summary>
    string DekafFloor { get; set; }

    /// <summary><c>DataStudioDekafLatest</c> from <c>Directory.Packages.props</c>.</summary>
    string DekafLatest { get; set; }

    /// <summary>The exact Dekaf version this run restores, compiles and tests against.</summary>
    string ResolvedDekafVersion { get; set; }

    /// <summary>
    /// Reads the two versions out of <c>Directory.Packages.props</c> and settles which one this run uses. Called from
    /// <c>OnBuildInitialized</c>, so a misspelt <c>--dekaf-version</c> fails before anything is restored.
    /// </summary>
    void ResolveDekafVersion()
    {
        var props = XDocument.Load(PackagesPropsFile);

        DekafFloor = ReadPackagesProperty(props, "DataStudioDekafFloor");
        DekafLatest = ReadPackagesProperty(props, "DataStudioDekafLatest");

        var requested = DekafVersion?.Trim();

        ResolvedDekafVersion = requested switch
        {
            null or "" => DekafFloor,
            _ when requested.Equals("floor", StringComparison.OrdinalIgnoreCase) => DekafFloor,
            _ when requested.Equals("latest", StringComparison.OrdinalIgnoreCase) => DekafLatest,
            _ when ExactVersion.IsMatch(requested) => requested,
            _ => throw new ArgumentException(
                $"--dekaf-version '{requested}' is neither 'floor', 'latest' nor an exact version such as " +
                $"{DekafLatest}. A range or a wildcard is not accepted: the point of the parameter is that a run " +
                "says exactly which Dekaf it tested."),
        };

        var which = ResolvedDekafVersion == DekafFloor ? "the floor"
            : ResolvedDekafVersion == DekafLatest ? "the latest tested"
            : "an explicit version";

        Log.Information("Dekaf {Version} ({Which}; floor {Floor}, latest tested {Latest})",
            ResolvedDekafVersion, which, DekafFloor, DekafLatest);
    }

    /// <summary>
    /// DataStudio.Kafka.Dekaf, the Dekaf driver, is packed at the Dekaf floor or not at all: a nuspec written at a newer version would say
    /// <c>Dekaf {that version}</c> (a minimum) and raise every host's Dekaf. The driver's own <c>KafkaDekafPackOnlyAtTheDekafFloor</c> error is the second guard.
    /// </summary>
    void AssertPackingAtTheDekafFloor()
    {
        Assert.True(ResolvedDekafVersion == DekafFloor,
            $"Refusing to pack with --dekaf-version {ResolvedDekafVersion}: DataStudio.Kafka.Dekaf is packed only at the " +
            $"Dekaf floor ({DekafFloor}, DataStudioDekafFloor in Directory.Packages.props). The nuspec " +
            $"would say 'Dekaf {ResolvedDekafVersion}' (a minimum) and raise every host's Dekaf (a " +
            "Wolverine host pins its own). Run Pack without --dekaf-version (and without DEKAF_VERSION in " +
            "the environment), or raise the floor deliberately and record why in " +
            "docs/maintainers/package-budget-changes.md.");
    }
}
