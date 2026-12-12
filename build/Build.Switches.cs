using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Ci;

using Fallout.Common;
using Fallout.Common.IO;

/// <summary>
/// The version switches, as the build runs them: <c>--skip-floor-identical</c>, which switches this run moved, and the explanation it logs for a project it leaves out.
/// </summary>
/// <remarks>
/// The table of the five switches, the derived reach of each, the one resolver of a requested version and the generator's list of shards are in <c>VersionSwitches.cs</c>
/// (no Fallout, compiled into <c>DataStudio.Marten.Tests</c> too); this file is what needs the build. <c>marten-latest.yml</c> runs the suites at the newest versions CI knows,
/// but a test project sees other packages there only if a moved switch reaches it; with <c>--skip-floor-identical</c> the plan leaves out the others
/// (<c>TestShards.ComputeTestPlan</c>), because <c>build.yml</c> has run them at the same packages.
/// </remarks>
partial class Build
{
    [Parameter("Skip every test project whose packages are, at the versions this run asked for, the floor run's, because build.yml has run it: " +
               "a project is run only where a version moved off its floor reaches it (build/VersionSwitches.cs). Fails when that leaves nothing to run; ignored, with a warning, when no version is moved. " +
               "(env: SKIP_FLOOR_IDENTICAL)")]
    readonly bool SkipFloorIdentical;

    /// <summary>The names of the switches this run moved off their floor.</summary>
    IReadOnlySet<string> MovedSwitches =>
        ResolvedSwitchVersions.Where(x => x.Value.Resolved != x.Value.Floor).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Each switch's resolved version and floor, as this run settled them (<c>OnBuildInitialized</c>).</summary>
    IReadOnlyDictionary<string, (string Resolved, string Floor)> ResolvedSwitchVersions => new Dictionary<string, (string, string)>
    {
        ["Marten"] = (ResolvedMartenVersion, MartenFloor),
        ["Confluent"] = (ResolvedConfluentVersion, ConfluentFloor),
        ["Dekaf"] = (ResolvedDekafVersion, DekafFloor),
        ["Sqlite"] = (ResolvedSqliteVersion, SqliteFloor),
        ["Npgsql"] = (ResolvedNpgsqlVersion, NpgsqlFloor),
    };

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
}
