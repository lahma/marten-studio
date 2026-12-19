using System;
using System.Xml.Linq;

using DataStudio.Ci;
using static DataStudio.Ci.VersionSwitches;

using Fallout.Common;

using Serilog;

/// <summary>
/// Which Wolverine the projects that reach it are restored, compiled and tested against (the Wolverine module, DataStudio.Wolverine, and the test projects and sample that reach it
/// through the module) - the floor DataStudio.Wolverine depends on, or the newest release CI also tests (docs/maintainers/package-budget-changes.md, 2026-12-19).
/// </summary>
/// <remarks>
/// <para>
/// Both versions live in <c>Directory.Packages.props</c> and nowhere else: <c>DataStudioWolverineFloor</c> and <c>DataStudioWolverineLatest</c>. This file only reads them (with
/// <see cref="VersionSwitches.ReadPackagesProperty"/> and <see cref="VersionSwitches.ExactVersion"/>, in VersionSwitches.cs), so bumping either one is an edit to that file and to nothing in
/// <c>build/</c> or <c>.github/</c>. The <c>marten-latest</c> workflow sets <c>WOLVERINE_VERSION: latest</c>, which Fallout binds to <see cref="WolverineVersion"/>; every other workflow, and every
/// local run that does not ask, gets the floor. A test project that no moved version reaches is skipped there (VersionSwitches.cs).
/// </para>
/// <para>
/// The central rows are <em>conditional</em> (<c>DataStudioWolverinePinsWolverine</c>, set by the module, its tests and its sample alone: an unconditional <c>WolverineFx</c> row would write
/// Wolverine into the nuspec of the Kafka adapter, which takes it through WolverineFx.Kafka). They move together: <c>WolverineFx</c>, <c>WolverineFx.Postgresql</c>, <c>WolverineFx.Marten</c>
/// and <c>WolverineFx.RuntimeCompilation</c>, and the Marten that WolverineFx.Marten asks for follows (<c>DataStudioWolverineMartenMinimum</c>, which only those projects read). The property goes to the whole solution
/// all the same, because only the projects that set the flag read it, and it is passed to Restore, Compile and Test <em>always</em>, the floor included, so that an environment variable of that name
/// (MSBuild reads every environment variable as a property) cannot quietly change what a Fallout run tests; Restore needs it as much as Compile does, because Compile runs <c>--no-restore</c>.
/// </para>
/// <para>
/// <c>Pack</c> refuses any version but the floor (<see cref="AssertPackingAtTheWolverineFloor"/>), and the module's own <c>WolverinePackOnlyAtTheWolverineFloor</c> error is the second guard
/// for a bare <c>dotnet pack</c>. DataStudio.Wolverine is the one package that depends on WolverineFx, and the guard keeps it from raising a host's by being packed on the latest leg.
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>The MSBuild property <c>Directory.Packages.props</c> takes the Wolverine version from; Pack says it explicitly, at the floor, for the same reason it says the others.</summary>
    const string WolverineVersionProperty = "DataStudioWolverineVersion";

    [Parameter("The Wolverine version the Wolverine module, its tests and its sample host are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Wolverine depends on, and the only one Pack packs at), 'latest' (the " +
               "newest release CI tests, pinned in Directory.Packages.props), or an exact version such as 7.0.0. " +
               "(env: WOLVERINE_VERSION)")]
    readonly string WolverineVersion;

    /// <summary><c>DataStudioWolverineFloor</c> from <c>Directory.Packages.props</c>: the Wolverine version the Wolverine module is packed at, and the only one.</summary>
    string WolverineFloor { get; set; }

    /// <summary><c>DataStudioWolverineLatest</c> from <c>Directory.Packages.props</c>.</summary>
    string WolverineLatest { get; set; }

    /// <summary>The exact Wolverine version this run restores, compiles and tests against.</summary>
    string ResolvedWolverineVersion { get; set; }

    /// <summary>
    /// Reads the two versions out of <c>Directory.Packages.props</c> and settles which one this run uses. Called from
    /// <c>OnBuildInitialized</c>, so a misspelt <c>--wolverine-version</c> fails before anything is restored.
    /// </summary>
    void ResolveWolverineVersion()
    {
        var props = XDocument.Load(PackagesPropsFile);

        WolverineFloor = ReadPackagesProperty(props, "DataStudioWolverineFloor");
        WolverineLatest = ReadPackagesProperty(props, "DataStudioWolverineLatest");

        var requested = WolverineVersion?.Trim();

        ResolvedWolverineVersion = TryResolveRequestedVersion(requested, WolverineFloor, WolverineLatest)
            ?? throw new ArgumentException(
                $"--wolverine-version '{requested}' is neither 'floor', 'latest' nor an exact version such as " +
                $"{WolverineLatest}. A range or a wildcard is not accepted: the point of the parameter is that a run " +
                "says exactly which Wolverine it tested.");

        var which = ResolvedWolverineVersion == WolverineFloor ? "the floor"
            : ResolvedWolverineVersion == WolverineLatest ? "the latest tested"
            : "an explicit version";

        Log.Information("Wolverine {Version} ({Which}; floor {Floor}, latest tested {Latest})",
            ResolvedWolverineVersion, which, WolverineFloor, WolverineLatest);
    }

    /// <summary>
    /// DataStudio.Wolverine is packed at the Wolverine floor or not at all: a nuspec written at a newer version would say
    /// <c>WolverineFx [that version, 8.0.0)</c> and raise every host's Wolverine. The module's own <c>WolverinePackOnlyAtTheWolverineFloor</c> error is the second guard.
    /// </summary>
    void AssertPackingAtTheWolverineFloor()
    {
        Assert.True(ResolvedWolverineVersion == WolverineFloor,
            $"Refusing to pack with --wolverine-version {ResolvedWolverineVersion}: DataStudio.Wolverine is packed only at the " +
            $"Wolverine floor ({WolverineFloor}, DataStudioWolverineFloor in Directory.Packages.props). The nuspec " +
            $"would say 'WolverineFx [{ResolvedWolverineVersion}, 8.0.0)' and raise every host's Wolverine. Run Pack without --wolverine-version (and without " +
            "WOLVERINE_VERSION in the environment), or raise the floor deliberately and record why in " +
            "docs/maintainers/package-budget-changes.md.");
    }
}
