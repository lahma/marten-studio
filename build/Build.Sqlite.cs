using System;
using System.Xml.Linq;

using Fallout.Common;

using Serilog;

/// <summary>
/// Which Microsoft.Data.Sqlite.Core the SQLite module, its tests and its sample host are restored, compiled and tested against - the floor DataStudio.Sqlite depends on, or the newest
/// release the suite was run at (docs/maintainers/package-budget-changes.md, 2026-12-04).
/// </summary>
/// <remarks>
/// <para>
/// Both versions live in <c>Directory.Packages.props</c> and nowhere else: <c>DataStudioSqliteFloor</c> and <c>DataStudioSqliteLatest</c>. This file only reads them (with
/// <see cref="ReadPackagesProperty"/> and <see cref="ExactVersion"/>, Build.Marten.cs's), so bumping either one is an edit to that file and to nothing in <c>build/</c> or <c>.github/</c>.
/// The central row is <em>conditional</em> (<c>DataStudioSqlitePinsSqlite</c>, set by the module, its tests and its sample host alone), so the property reaches no other project; it is
/// passed to Restore, Compile and Test <em>always</em>, the floor included, so that an environment variable of that name (MSBuild reads every environment variable as a property)
/// cannot quietly change what a Fallout run tests; Restore needs it as much as Compile does, because Compile runs <c>--no-restore</c>. No workflow asks for the latest yet: the
/// latest-tested version is run by hand (<c>--sqlite-version latest</c>).
/// </para>
/// <para>
/// <c>Pack</c> refuses any version but the floor (<see cref="AssertPackingAtTheSqliteFloor"/>), and the module's own <c>SqlitePackOnlyAtTheSqliteFloor</c> error is the second guard for a bare
/// <c>dotnet pack</c>. DataStudio.Sqlite is the one package that depends on Microsoft.Data.Sqlite.Core, and the guard keeps it from raising a host's by being packed on the latest leg.
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>The MSBuild property <c>Directory.Packages.props</c> takes the Microsoft.Data.Sqlite.Core version from; Pack says it explicitly, at the floor, for the same reason it says the others.</summary>
    const string SqliteVersionProperty = "DataStudioSqliteVersion";

    [Parameter("The Microsoft.Data.Sqlite.Core version the SQLite module, its tests and its sample host are restored, compiled and tested against: 'floor' " +
               "(the default - the version DataStudio.Sqlite depends on, and the only one Pack packs at), 'latest' (the newest release the suite was run at, " +
               "pinned in Directory.Packages.props), or an exact version such as 10.0.15. (env: SQLITE_VERSION)")]
    readonly string SqliteVersion;

    /// <summary><c>DataStudioSqliteFloor</c> from <c>Directory.Packages.props</c>: the Microsoft.Data.Sqlite.Core version the SQLite module is packed at, and the only one.</summary>
    string SqliteFloor { get; set; }

    /// <summary><c>DataStudioSqliteLatest</c> from <c>Directory.Packages.props</c>.</summary>
    string SqliteLatest { get; set; }

    /// <summary>The exact Microsoft.Data.Sqlite.Core version this run restores, compiles and tests against.</summary>
    string ResolvedSqliteVersion { get; set; }

    /// <summary>
    /// Reads the two versions out of <c>Directory.Packages.props</c> and settles which one this run uses. Called from
    /// <c>OnBuildInitialized</c>, so a misspelt <c>--sqlite-version</c> fails before anything is restored.
    /// </summary>
    void ResolveSqliteVersion()
    {
        var props = XDocument.Load(PackagesPropsFile);

        SqliteFloor = ReadPackagesProperty(props, "DataStudioSqliteFloor");
        SqliteLatest = ReadPackagesProperty(props, "DataStudioSqliteLatest");

        var requested = SqliteVersion?.Trim();

        ResolvedSqliteVersion = requested switch
        {
            null or "" => SqliteFloor,
            _ when requested.Equals("floor", StringComparison.OrdinalIgnoreCase) => SqliteFloor,
            _ when requested.Equals("latest", StringComparison.OrdinalIgnoreCase) => SqliteLatest,
            _ when ExactVersion.IsMatch(requested) => requested,
            _ => throw new ArgumentException(
                $"--sqlite-version '{requested}' is neither 'floor', 'latest' nor an exact version such as " +
                $"{SqliteLatest}. A range or a wildcard is not accepted: the point of the parameter is that a run " +
                "says exactly which Microsoft.Data.Sqlite.Core it tested."),
        };

        var which = ResolvedSqliteVersion == SqliteFloor ? "the floor"
            : ResolvedSqliteVersion == SqliteLatest ? "the latest tested"
            : "an explicit version";

        Log.Information("Microsoft.Data.Sqlite.Core {Version} ({Which}; floor {Floor}, latest tested {Latest})",
            ResolvedSqliteVersion, which, SqliteFloor, SqliteLatest);
    }

    /// <summary>
    /// DataStudio.Sqlite is packed at the Microsoft.Data.Sqlite.Core floor or not at all: a nuspec written at a newer version would say
    /// <c>Microsoft.Data.Sqlite.Core {that version}</c> (a minimum) and raise every host's. The module's own <c>SqlitePackOnlyAtTheSqliteFloor</c> error is the second guard.
    /// </summary>
    void AssertPackingAtTheSqliteFloor()
    {
        Assert.True(ResolvedSqliteVersion == SqliteFloor,
            $"Refusing to pack with --sqlite-version {ResolvedSqliteVersion}: DataStudio.Sqlite is packed only at the " +
            $"Microsoft.Data.Sqlite.Core floor ({SqliteFloor}, DataStudioSqliteFloor in Directory.Packages.props). The nuspec " +
            $"would say 'Microsoft.Data.Sqlite.Core {ResolvedSqliteVersion}' (a minimum) and raise every host's. Run Pack without --sqlite-version (and " +
            "without SQLITE_VERSION in the environment), or raise the floor deliberately and record why in " +
            "docs/maintainers/package-budget-changes.md.");
    }
}
