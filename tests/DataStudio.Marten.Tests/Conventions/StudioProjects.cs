using System.Reflection;

using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The four projects of the studio under <c>src/</c>: the shell, <c>DataStudio</c> (v2 step 3), the shared studio, <c>DataStudio.Postgres</c>, the
/// diagnostics engine it is built on, <c>DataStudio.Postgres.Diagnostics</c> (no ASP.NET Core), and <c>DataStudio.Marten</c>, which references
/// them. The Kafka module is a studio of its own and is read by its own suite. A convention that scanned one folder or one assembly before the move scans all of them through here, and asserts
/// what it found is not nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it exists.</b> Before PS-2 every rule here read <c>src/DataStudio.Marten/</c> or <c>DataStudio.Marten.dll</c>, and that was
/// everything. After it, a scan of one folder or one assembly keeps passing while the code it was written about sits in
/// the other: a fence over <c>Services/Health/Checks/</c> that reads the Marten module's alone finds four table checks where
/// there are nineteen, and an IL scan of the shared assembly alone never sees the Marten module's checks calling into it. So
/// the folders and assemblies are named once, here, and every caller asserts that each one it reads holds something.
/// </para>
/// </remarks>
internal static class StudioProjects
{
    /// <summary>The shell's project folder name under <c>src/</c>, and its assembly name.</summary>
    public const string Shell = "DataStudio";

    /// <summary>The shared studio's project folder name under <c>src/</c>, and its assembly name.</summary>
    public const string Shared = "DataStudio.Postgres";

    /// <summary>The database kit's project folder name under <c>src/</c>, and its assembly name (3.0): the pages and services every database module shares.</summary>
    public const string Kit = "DataStudio.Database";

    /// <summary>The database core's project folder name under <c>src/</c>, and its assembly name (3.0): the scope, the source seam and the log values under the engine and the kit.</summary>
    public const string Core = "DataStudio.Database.Core";

    /// <summary>The store kit's project folder name under <c>src/</c>, and its assembly name (3.0): the pages and services every event-store module shares.</summary>
    public const string StoreKit = "DataStudio.JasperFx";

    /// <summary>The diagnostics engine's project folder name under <c>src/</c>, and its assembly name.</summary>
    public const string Diagnostics = "DataStudio.Postgres.Diagnostics";

    /// <summary>The Marten module's project folder name under <c>src/</c>, and its assembly name.</summary>
    public const string Marten = "DataStudio.Marten";

    /// <summary>
    /// All seven: the shared studio first, the database kit second, the engine it is built on third, the Marten module fourth, the store kit fifth, the database core sixth and the shell, which
    /// all sit on, last. The Kafka family, the SQLite, Fisher and Firebird modules and their tests are read by suites of their own (<see cref="ReadBySuitesOfTheirOwn" />).
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = [Shared, Kit, Diagnostics, Marten, StoreKit, Core, Shell];

    /// <summary>
    /// The projects under <c>src/</c> that this suite does not scan, each read by the suite of its own: the Kafka module, its engine and its drivers by <c>DataStudio.Kafka.Tests</c> and
    /// <c>DataStudio.Kafka.Wolverine.Tests</c>, the SQLite module by <c>DataStudio.Sqlite.Tests</c>, the Fisher module by <c>DataStudio.Fisher.Tests</c>, the Wolverine module by <c>DataStudio.Wolverine.Tests</c> and the Firebird module by <c>DataStudio.Firebird.Tests</c>. <c>CoversEveryProjectTests</c> holds every other project of <c>src/</c> to <see cref="Names" />.
    /// </summary>
    public static IReadOnlyList<string> ReadBySuitesOfTheirOwn { get; } =
    [
        "DataStudio.Kafka", "DataStudio.Kafka.Core", "DataStudio.Kafka.Confluent", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Wolverine", "DataStudio.Sqlite", "DataStudio.Fisher", "DataStudio.Wolverine",
        "DataStudio.Firebird",
    ];

    /// <summary>The shell's assembly.</summary>
    public static Assembly ShellAssembly => typeof(DataStudio.Components.StudioRoutes).Assembly;

    /// <summary>
    /// The projects that hold database code: every one but the shell and the database kit, which holds pages and services but no SQL builder, health check or query page of its own (it is in <see cref="Names" />, so every rule that reads every file reads it). A convention about a database folder - a builder folder, a health check, a
    /// query page - asserts that each of these contributed to what it read, and the shell, which has none of those folders, is not asked to.
    /// </summary>
    public static IReadOnlyList<string> Databases { get; } = [Shared, Diagnostics, Marten];

    /// <summary>The shared studio's assembly.</summary>
    public static Assembly SharedAssembly => typeof(StudioCoreRegistration).Assembly;

    /// <summary>The database kit's assembly.</summary>
    public static Assembly KitAssembly => typeof(DataStudio.Database.Services.StudioState).Assembly;

    /// <summary>The diagnostics engine's assembly.</summary>
    public static Assembly DiagnosticsAssembly => typeof(IDiagnosticsSettings).Assembly;

    /// <summary>The Marten module's assembly.</summary>
    public static Assembly MartenAssembly => typeof(MartenOptions).Assembly;

    /// <summary>The store kit's assembly.</summary>
    public static Assembly StoreKitAssembly => typeof(DataStudio.StoreKit.StoreKitAssembly).Assembly;

    /// <summary>The database core's assembly.</summary>
    public static Assembly CoreAssembly => typeof(DataStudio.Database.Services.StudioScope).Assembly;

    /// <summary>All seven assemblies, the shared studio's first; seven distinct ones, or the split did not happen.</summary>
    public static IReadOnlyList<Assembly> Assemblies => [SharedAssembly, KitAssembly, DiagnosticsAssembly, MartenAssembly, StoreKitAssembly, CoreAssembly, ShellAssembly];

    /// <summary>
    /// <c>src/&lt;project&gt;/&lt;segments&gt;</c> for each database project (<see cref="Databases" />), as a repository-relative path with forward
    /// slashes and a trailing slash - the form <see cref="SourceScanner.Relative" /> reports files in, so a prefix test reads naturally.
    /// </summary>
    /// <param name="segments">The folder below each project's root.</param>
    public static IReadOnlyList<string> Prefixes(params string[] segments) =>
        [.. Databases.Select(name => "src/" + name + "/" + string.Concat(segments.Select(static x => x + "/")))];

    /// <summary>Whether <paramref name="relativePath" /> is under <c>src/&lt;project&gt;/&lt;segments&gt;</c> of either project.</summary>
    public static bool IsUnder(string relativePath, params string[] segments) =>
        Prefixes(segments).Any(prefix => relativePath.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>
    /// The files matching <paramref name="pattern" /> in <c>src/&lt;project&gt;/&lt;segments&gt;</c> of each project that has the
    /// folder, build output excluded, in a stable order. Callers assert what they need of the result - that it is not
    /// empty, and usually that each project contributed - because a scan of nothing passes.
    /// </summary>
    /// <param name="pattern">A file pattern, <c>*.cs</c> or <c>*.razor</c>.</param>
    /// <param name="option">Whether to look below the folder too.</param>
    /// <param name="segments">The folder below each project's root.</param>
    public static string[] Files(string pattern, SearchOption option, params string[] segments) =>
        [.. Names
            .Select(name => RepositoryRoot.Combine(["src", name, .. segments]))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, pattern, option))
            .Where(static file => !SourceScanner.Relative(file).Split('/').Any(static x => x is "bin" or "obj"))
            .Order(StringComparer.Ordinal)];

    /// <summary>The project a repository-relative path under <c>src/</c> belongs to, or <see langword="null" />.</summary>
    public static string? ProjectOf(string relativePath) =>
        Names.FirstOrDefault(name => relativePath.StartsWith("src/" + name + "/", StringComparison.Ordinal));
}
