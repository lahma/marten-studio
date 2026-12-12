using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Ci;
using static DataStudio.Ci.VersionSwitches;

using Fallout.Common;
using Fallout.Common.IO;

using Serilog;

/// <summary>
/// Which Marten the solution is restored, compiled and tested against - the floor the package ships
/// with, or the newest 9.x CI also tests (docs/maintainers/package-budget-changes.md, 2026-10-15).
/// </summary>
/// <remarks>
/// <para>
/// Both versions live in <c>Directory.Packages.props</c> and nowhere else: <c>DataStudioMartenFloor</c>
/// and <c>DataStudioMartenLatest</c>. This file only reads them, so bumping either one is an edit to
/// that file and to nothing in <c>build/</c> or <c>.github/</c>. The <c>marten-latest</c> workflow sets
/// <c>MARTEN_VERSION: latest</c>, which Fallout binds to <see cref="MartenVersion"/>; every other
/// workflow, and every local run that does not ask, gets the floor. A test project that no moved version reaches is skipped there (VersionSwitches.cs).
/// </para>
/// <para>
/// The resolved version is passed as <c>-p:DataStudioMartenVersion=</c> to Restore, Compile and Test
/// <em>always</em>, the floor included, so an environment variable of that name on somebody's machine
/// (MSBuild reads every environment variable as a property) cannot quietly change what a Fallout run
/// tests. Restore needs it as much as Compile does: Compile runs <c>--no-restore</c> after Restore, so a
/// version passed only to Compile would build against the floor's assets file.
/// </para>
/// <para>
/// <c>Pack</c> refuses any version but the floor (<see cref="AssertPackingAtTheMartenFloor"/>), and
/// <c>src/DataStudio.Marten/DataStudio.Marten.csproj</c> refuses the same thing for a bare <c>dotnet pack</c> -
/// checking what <c>project.assets.json</c> resolved as well as the property, because that file is where
/// NuGet takes the range from: the nuspec says <c>Marten [{the version it was restored at}, 11.0.0)</c>, so a
/// package packed on the latest leg would raise every host's floor without anybody having decided to.
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>The MSBuild property <c>Directory.Packages.props</c> takes the Marten version from.</summary>
    const string MartenVersionProperty = "DataStudioMartenVersion";

    [Parameter("The Marten version to restore, compile and test against: 'floor' (the default - the version " +
               "the package depends on, and the only one Pack packs at), 'latest' (the newest Marten CI tests, " +
               "pinned in Directory.Packages.props), or an exact version such as 10.0.0-rc.5. (env: MARTEN_VERSION)")]
    readonly string MartenVersion;

    AbsolutePath PackagesPropsFile => RootDirectory / "Directory.Packages.props";

    /// <summary><c>DataStudioMartenFloor</c> from <c>Directory.Packages.props</c>.</summary>
    string MartenFloor { get; set; }

    /// <summary><c>DataStudioMartenLatest</c> from <c>Directory.Packages.props</c>.</summary>
    string MartenLatest { get; set; }

    /// <summary>The exact Marten version this run restores, compiles and tests against.</summary>
    string ResolvedMartenVersion { get; set; }

    /// <summary>
    /// Reads the two versions out of <c>Directory.Packages.props</c> and settles which one this run uses.
    /// Called from <c>OnBuildInitialized</c>, so a misspelt <c>--marten-version</c> fails before anything
    /// is restored rather than as a confusing NU1102 three targets later.
    /// </summary>
    void ResolveMartenVersion()
    {
        var props = XDocument.Load(PackagesPropsFile);

        MartenFloor = ReadPackagesProperty(props, "DataStudioMartenFloor");
        MartenLatest = ReadPackagesProperty(props, "DataStudioMartenLatest");

        var requested = MartenVersion?.Trim();

        ResolvedMartenVersion = TryResolveRequestedVersion(requested, MartenFloor, MartenLatest)
            ?? throw new ArgumentException(
                $"--marten-version '{requested}' is neither 'floor', 'latest' nor an exact version such as " +
                $"{MartenLatest}. A range or a wildcard is not accepted: the point of the parameter is that a run " +
                "says exactly which Marten it tested.");

        var which = ResolvedMartenVersion == MartenFloor ? "the floor"
            : ResolvedMartenVersion == MartenLatest ? "the latest tested"
            : "an explicit version";

        Log.Information("Marten {Version} ({Which}; floor {Floor}, latest tested {Latest})",
            ResolvedMartenVersion, which, MartenFloor, MartenLatest);
    }

    /// <summary>
    /// The package is packed at the floor or not at all. The csproj has the same guard for a bare
    /// <c>dotnet pack</c>; this one fails first and names the Fallout parameter.
    /// </summary>
    void AssertPackingAtTheMartenFloor()
    {
        Assert.True(ResolvedMartenVersion == MartenFloor,
            $"Refusing to pack against Marten {ResolvedMartenVersion}: the Marten module is packed only at the Marten " +
            $"floor ({MartenFloor}, DataStudioMartenFloor in Directory.Packages.props). The nuspec would say " +
            $"'Marten [{ResolvedMartenVersion}, 11.0.0)' and raise every host's floor. Run Pack without --marten-version " +
            "(and without MARTEN_VERSION in the environment), or raise the floor deliberately and record why in " +
            "docs/maintainers/package-budget-changes.md.");
    }
}
