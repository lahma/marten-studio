using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

using DataStudio.Ci;
using static DataStudio.Ci.VersionSwitches;

using Fallout.Common;
using Fallout.Common.IO;

using Serilog;

/// <summary>
/// The version switches, as the build runs them: which version of a package the solution is restored, compiled and tested against - the floor the package of ours that depends on it
/// ships with, or the newest release also tested (docs/maintainers/package-budget-changes.md) - and <c>--skip-floor-identical</c>.
/// </summary>
/// <remarks>
/// <para>
/// The table of the seven switches, what each one says, the derived reach of each, the one resolver of a requested version and the generator's list of shards are in
/// <c>VersionSwitches.cs</c> (no Fallout, compiled into <c>DataStudio.Marten.Tests</c> too); this file is what needs the build. Npgsql is not here: its pass is another thing
/// (<c>Build.Npgsql.cs</c>).
/// </para>
/// <para>
/// Both versions of a switch live in <c>Directory.Packages.props</c> and nowhere else (<c>DataStudioXFloor</c> and <c>DataStudioXLatest</c>), so bumping either one is an edit to
/// that file and to nothing in <c>build/</c> or <c>.github/</c>. <c>marten-latest.yml</c> asks for <c>latest</c> with <c>MARTEN_VERSION</c>, <c>CONFLUENT_VERSION</c>,
/// <c>DEKAF_VERSION</c> and <c>WOLVERINE_VERSION</c>, which Fallout binds to the parameters below; every other workflow, and every local run that does not ask, gets the floor.
/// No workflow asks for the latest Microsoft.Data.Sqlite.Core or FirebirdSql.Data.FirebirdClient: they are run by hand (<c>--sqlite-version latest</c>, <c>--firebird-version latest</c>).
/// </para>
/// <para>
/// A resolved version is passed as <c>-p:DataStudioXVersion=</c> to Restore, Compile and Test <em>always</em>, the floor included, so that an environment variable of that name
/// (MSBuild reads every environment variable as a property) cannot quietly change what a Fallout run tests. Restore needs it as much as Compile does: Compile runs
/// <c>--no-restore</c> after Restore, so a version passed only to Compile would build against the floor's assets file. The property may go to the whole solution: a central row
/// that would reach a project which must not see it is conditional (<c>Directory.Packages.props</c>).
/// </para>
/// <para>
/// <c>Pack</c> refuses any version but the floor, because NuGet writes the dependency range from what was restored: a package packed on the latest leg would raise every host's
/// floor without anybody having decided to. A bare <c>dotnet pack</c> is refused by <c>DataStudioPackOnlyAtTheFloor</c> in <c>src/Directory.Build.targets</c>.
/// </para>
/// <para>
/// <c>marten-latest.yml</c> runs the suites at the newest versions CI knows, but a test project sees other packages there only if a moved switch reaches it; with
/// <c>--skip-floor-identical</c> the plan leaves out the others (<c>TestShards.ComputeTestPlan</c>), because <c>build.yml</c> has run them at the same packages.
/// </para>
/// </remarks>
partial class Build
{
    [Parameter("The Marten version to restore, compile and test against: 'floor' (the default - the version " +
               "the package depends on, and the only one Pack packs at), 'latest' (the newest Marten CI tests, " +
               "pinned in Directory.Packages.props), or an exact version such as 10.0.0-rc.5. (env: MARTEN_VERSION)")]
    readonly string MartenVersion;

    [Parameter("The Confluent.Kafka version the Confluent driver and its tests are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Kafka.Confluent depends on, and the only one Pack packs at), 'latest' (the " +
               "newest release CI tests, pinned in Directory.Packages.props), or an exact version such as 2.16.0. " +
               "(env: CONFLUENT_VERSION)")]
    readonly string ConfluentVersion;

    [Parameter("The Dekaf version the Dekaf driver, DataStudio.Kafka.Dekaf, and the projects that reach it are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Kafka.Dekaf depends on, and the only one Pack packs at), 'latest' (the " +
               "newest release CI tests, pinned in Directory.Packages.props), or an exact version such as 1.31.0. " +
               "(env: DEKAF_VERSION)")]
    readonly string DekafVersion;

    [Parameter("The Microsoft.Data.Sqlite.Core version the SQLite module, its tests and its sample host are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Sqlite depends on, and the only one Pack packs at), 'latest' (the newest release the suite was run at, " +
               "pinned in Directory.Packages.props), or an exact version such as 10.0.15. (env: SQLITE_VERSION)")]
    readonly string SqliteVersion;

    [Parameter("The FirebirdSql.Data.FirebirdClient version the Firebird module and its tests are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Firebird depends on, and the only one Pack packs at), 'latest' (the newest release the suite was run at, " +
               "pinned in Directory.Packages.props), or an exact version such as 10.3.4. (env: FIREBIRD_VERSION)")]
    readonly string FirebirdVersion;

    [Parameter("The Wolverine version the Wolverine module, its tests and its sample host are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Wolverine depends on, and the only one Pack packs at), 'latest' (the " +
               "newest release CI tests, pinned in Directory.Packages.props), or an exact version such as 7.0.0. " +
               "(env: WOLVERINE_VERSION)")]
    readonly string WolverineVersion;

    [Parameter("Skip every test project whose packages are, at the versions this run asked for, the floor run's, because build.yml has run it: " +
               "a project is run only where a version moved off its floor reaches it (build/VersionSwitches.cs). Fails when that leaves nothing to run; ignored, with a warning, when no version is moved. " +
               "(env: SKIP_FLOOR_IDENTICAL)")]
    readonly bool SkipFloorIdentical;

    // The MSBuild properties Directory.Packages.props takes the versions from. Wolverine's moves WolverineFx.Postgresql, WolverineFx.Marten, WolverineFx.RuntimeCompilation
    // and the Marten they ask for with it (DataStudioWolverineMartenMinimum).
    const string MartenVersionProperty = "DataStudioMartenVersion";
    const string ConfluentVersionProperty = "DataStudioConfluentVersion";
    const string DekafVersionProperty = "DataStudioDekafVersion";
    const string SqliteVersionProperty = "DataStudioSqliteVersion";
    const string FirebirdVersionProperty = "DataStudioFirebirdVersion";
    const string WolverineVersionProperty = "DataStudioWolverineVersion";

    AbsolutePath PackagesPropsFile => RootDirectory / "Directory.Packages.props";

    /// <summary>Each switch as this run settled it, by its name in <see cref="VersionSwitches.Table"/> (<c>OnBuildInitialized</c>).</summary>
    readonly Dictionary<string, SwitchVersion> SwitchVersions = new(StringComparer.Ordinal);

    string MartenFloor => SwitchVersions["Marten"].Floor;
    string ConfluentFloor => SwitchVersions["Confluent"].Floor;
    string DekafFloor => SwitchVersions["Dekaf"].Floor;
    string SqliteFloor => SwitchVersions["Sqlite"].Floor;
    string FirebirdFloor => SwitchVersions["Firebird"].Floor;
    string WolverineFloor => SwitchVersions["Wolverine"].Floor;

    string ResolvedMartenVersion => SwitchVersions["Marten"].Resolved;
    string ResolvedConfluentVersion => SwitchVersions["Confluent"].Resolved;
    string ResolvedDekafVersion => SwitchVersions["Dekaf"].Resolved;
    string ResolvedSqliteVersion => SwitchVersions["Sqlite"].Resolved;
    string ResolvedFirebirdVersion => SwitchVersions["Firebird"].Resolved;
    string ResolvedWolverineVersion => SwitchVersions["Wolverine"].Resolved;

    /// <summary>
    /// Settles which version of the switch <paramref name="name"/> this run uses, from what it was asked for. Called from <c>OnBuildInitialized</c>, so a misspelt
    /// argument fails before anything is restored rather than as a confusing NU1102 three targets later.
    /// </summary>
    void ResolveVersion(string name, string requested) =>
        SwitchVersions.Add(name, SwitchVersion.Resolve(VersionSwitches.Named(name), XDocument.Load(PackagesPropsFile), requested));

    /// <summary>The packages that follow the switch <paramref name="name"/> are packed at its floor or not at all.</summary>
    void AssertPackingAtTheFloor(string name) => SwitchVersions[name].AssertPackingAtTheFloor();

    /// <summary>The names of the switches this run moved off their floor.</summary>
    IReadOnlySet<string> MovedSwitches =>
        ResolvedSwitchVersions.Where(x => x.Value.Resolved != x.Value.Floor).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Each switch's resolved version and floor, as this run settled them, Npgsql's included.</summary>
    IReadOnlyDictionary<string, (string Resolved, string Floor)> ResolvedSwitchVersions =>
        SwitchVersions.ToDictionary(x => x.Key, x => (x.Value.Resolved, x.Value.Floor))
            .Append(new("Npgsql", (ResolvedNpgsqlVersion, NpgsqlFloor)))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

    /// <summary>The whole-solution pass's reach of a test project, from this repository's project files.</summary>
    IReadOnlySet<string> ReachOfProject(string project) => VersionSwitches.ReachOf(RootDirectory.ToString(), project);

    /// <summary>
    /// One sentence per test project the floor rule left out of the plan of <paramref name="shard"/> (every shard when <see langword="null"/>), saying
    /// which versions reach it and that each is its floor. Empty without <c>--skip-floor-identical</c>.
    /// </summary>
    IReadOnlyList<(string Project, string Reason)> FloorIdenticalSkips(string shard)
    {
        if (!SkipFloorIdentical)
        {
            return [];
        }

        var moved = MovedSwitches;
        var versions = ResolvedSwitchVersions;
        var selected = shard == null ? TestShards.Table : [TestShards.Table.Single(x => x.Name == shard)];

        return selected.SelectMany(x => x.Entries)
            .Select(x => x.Project)
            .Distinct()
            .Where(x => !TestShards.WholePassNeeded(x, true, ReachOfProject, moved))
            .Select(project =>
            {
                var reach = ReachOfProject(project);
                var reason = reach.Count == 0
                    ? "no version this run can move reaches it"
                    : "reached only by " + string.Join(", ", reach.Order(StringComparer.Ordinal).Select(x => $"{x} {versions[x].Resolved}")) + " (each at its floor)";

                return (project, $"{reason}: build.yml has run its whole-solution pass at these packages");
            })
            .ToList();
    }

    /// <summary>One switch as a run settled it: the two versions of <c>Directory.Packages.props</c> and the one this run uses.</summary>
    sealed record SwitchVersion(VersionSwitch Switch, string Floor, string Resolved)
    {
        /// <summary>Resolves what <paramref name="requested"/> asks for, logs the choice, and refuses anything that is not a version.</summary>
        internal static SwitchVersion Resolve(VersionSwitch moved, XDocument props, string requested)
        {
            var floor = ReadPackagesProperty(props, moved.FloorProperty);
            var latest = ReadPackagesProperty(props, moved.LatestProperty);

            requested = requested?.Trim();

            var resolved = TryResolveRequestedVersion(requested, floor, latest)
                ?? throw new ArgumentException(moved.InvalidRequest(requested, latest));

            Log.Information(moved.Says + " {Version} ({Which}; floor {Floor}, latest tested {Latest})",
                resolved, VersionSwitch.Which(resolved, floor, latest), floor, latest);

            return new SwitchVersion(moved, floor, resolved);
        }

        /// <summary>
        /// Packed at the floor or not at all. The project has the same guard for a bare <c>dotnet pack</c> (src/Directory.Build.targets); this one fails first and names
        /// the Fallout parameter.
        /// </summary>
        internal void AssertPackingAtTheFloor() => Assert.True(Resolved == Floor, Switch.RefusalToPack(Resolved, Floor));
    }
}
