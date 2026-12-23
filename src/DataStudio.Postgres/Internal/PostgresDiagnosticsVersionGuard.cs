using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Postgres.Internal;

/// <summary>
/// Refuses to start the Postgres module beside any DataStudio.Postgres.Diagnostics, DataStudio (the shell), DataStudio.Database.Core or DataStudio.Database (the kit) but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> DataStudio.Postgres and DataStudio.Postgres.Diagnostics are one program split in two files: the engine grants
/// DataStudio.Postgres its internals, so DataStudio.Postgres 2.0.0 beside DataStudio.Postgres.Diagnostics 2.0.1 is a
/// <see cref="MissingMethodException" /> on the first internal signature that moved. The nuspec pins
/// <c>DataStudio.Postgres.Diagnostics [&lt;version&gt;]</c> exactly (<c>DataStudio.Postgres.csproj</c>), and NuGet enforces that pin
/// everywhere but one place: with <c>CentralPackageTransitivePinningEnabled</c> and a central <c>PackageVersion</c> for
/// DataStudio.Postgres.Diagnostics at another version, the resolver drops it from the graph without a diagnostic - a green build
/// and a <see cref="FileNotFoundException" /> at startup (measured by PS-0 for the same pin one package up, 2026-10-20). A
/// host that silences NU1608 and references another DataStudio.Postgres.Diagnostics directly gets the other half: the wrong
/// assembly, loaded. The same guard, for the same reason, as <c>DataStudio.Marten.Internal.PostgresVersionGuard</c>.
/// </para>
/// <para>
/// <b>What the split and the scan are for.</b> This type names no DataStudio.Postgres.Diagnostics or DataStudio type, and neither does the
/// public <c>AddPostgres</c> that calls it first: everything that does is behind a
/// <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until this guard has passed. The
/// assembly is loaded by name, from a <see cref="MethodImplOptions.NoInlining" /> method of its own.
/// <c>PostgresDiagnosticsVersionGuardTests</c> scans the IL of both to keep it that way, because in every test host
/// the engine is present and the same build, and a reference that crept in would break nothing there: it matters for a
/// newer engine whose members moved, which would otherwise fail on a bare <see cref="MissingMethodException" /> before the
/// guard could say why.
/// </para>
/// <para>
/// <b>What it cannot cover.</b> <c>AddPostgres</c>'s own parameter type, <c>Action&lt;PostgresOptions&gt;</c>,
/// names a type that derives from the engine's <c>PostgresDiagnosticsOptions</c>, so the runtime loads the engine to compile
/// <c>AddPostgres</c> itself, in every host, with a <c>configure</c> lambda or without, before the guard's first line.
/// A deployment with no engine, or an older one, therefore fails in the loader when <c>AddPostgres</c> is first called,
/// with a <see cref="FileNotFoundException" /> that names <c>DataStudio.Postgres.Diagnostics</c> and the version it wants (measured
/// on 2026-11-01 against throwaway hosts: the engine missing, and an older 0.9.0 under a 0.10.0 DataStudio.Postgres). This guard
/// is what answers a <em>newer</em> engine, or another commit of the same version, with the central-pin message. The shell is the
/// same case one package down: <c>AddPostgres</c> extends the shell's <c>DataStudioBuilder</c>, so the loader needs
/// <c>DataStudio</c> too before the guard's first line, and the guard answers a newer shell or another commit of the same version.
/// <c>DataStudio.Marten</c>'s <c>PostgresVersionGuard</c> names no options type before it runs, so for a Marten host it
/// answers a missing, older, newer or other-commit DataStudio.Postgres and engine itself; only the shell, which <c>AddMarten</c> extends as well,
/// is the loader's when it is missing or older.
/// </para>
/// <para>
/// <b>What it compares.</b> The informational versions, by the shared comparison (<see cref="ModuleVersionGuard" />, compiled into each module from <c>src/Shared/</c>).
/// </para>
/// </remarks>
internal static class PostgresDiagnosticsVersionGuard
{
    /// <summary>The engine's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string DiagnosticsAssemblyName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The shell's assembly name, checked the same way: a string, never a type.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>
    /// The database core's assembly name, checked the same way: a string, never a type. The core is the engine's own exact dependency, and reaches
    /// this module only through it, so a central pin that drops it is the same failure one package further down.
    /// </summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>
    /// The database kit's assembly name, checked the same way: a string, never a type. The kit is this module's own exact dependency (the pages and services the
    /// module draws with), and a central pin that drops it is the same failure as for the engine.
    /// </summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>
    /// Throws unless the DataStudio.Postgres.Diagnostics, the DataStudio, the DataStudio.Database.Core and the DataStudio.Database this process loads are the builds this DataStudio.Postgres was packed with.
    /// </summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => Ensure(typeof(PostgresDiagnosticsVersionGuard).Assembly, LoadDiagnostics, LoadShell, LoadDatabaseCore, LoadDatabaseKit);

    /// <summary>The check for the engine alone, with the two assemblies supplied - a seam the tests use.</summary>
    /// <param name="postgresAssembly">DataStudio.Postgres' own assembly, whose version is the one required.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">DataStudio.Postgres.Diagnostics is missing, or is another version.</exception>
    internal static void Ensure(Assembly postgresAssembly, Func<Assembly> loadDiagnostics) =>
        EnsureAssembly(DiagnosticsAssemblyName, postgresAssembly, loadDiagnostics);

    /// <summary>
    /// The whole check, with the three assemblies supplied - a seam the tests use: the engine first, then the shell
    /// (<c>DataStudio</c>, v2 step 3), which this assembly names in every signature and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="postgresAssembly">DataStudio.Postgres' own assembly, whose version is the one required.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Either is missing, or is another version.</exception>
    internal static void Ensure(Assembly postgresAssembly, Func<Assembly> loadDiagnostics, Func<Assembly> loadShell)
    {
        EnsureAssembly(DiagnosticsAssemblyName, postgresAssembly, loadDiagnostics);
        EnsureAssembly(ShellAssemblyName, postgresAssembly, loadShell);
    }

    /// <summary>
    /// The whole check, with the four assemblies supplied - a seam the tests use: the engine, the shell, then the database core
    /// (<c>DataStudio.Database.Core</c>) the engine is built on, which this assembly reaches through the engine and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="postgresAssembly">DataStudio.Postgres' own assembly, whose version is the one required.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly postgresAssembly, Func<Assembly> loadDiagnostics, Func<Assembly> loadShell, Func<Assembly> loadDatabaseCore)
    {
        Ensure(postgresAssembly, loadDiagnostics, loadShell);
        EnsureAssembly(DatabaseCoreAssemblyName, postgresAssembly, loadDatabaseCore);
    }

    /// <summary>
    /// The whole check, with the five assemblies supplied - a seam the tests use: the engine, the shell, the database core, then the database kit
    /// (<c>DataStudio.Database</c>), which this module draws every page and service of its shared half with and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="postgresAssembly">DataStudio.Postgres' own assembly, whose version is the one required.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly postgresAssembly,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore,
        Func<Assembly> loadDatabaseKit)
    {
        Ensure(postgresAssembly, loadDiagnostics, loadShell, loadDatabaseCore);
        EnsureAssembly(DatabaseKitAssemblyName, postgresAssembly, loadDatabaseKit);
    }

    /// <summary>One required assembly, checked by the shared comparison in this module's name.</summary>
    private static void EnsureAssembly(string name, Assembly postgresAssembly, Func<Assembly> load) =>
        ModuleVersionGuard.EnsureAssembly("DataStudio.Postgres", name, "DataStudio.Postgres", postgresAssembly, load);

    /// <inheritdoc cref="ModuleVersionGuard.SameBuild" />
    internal static bool SameBuild(string? postgresVersion, string? loadedVersion, bool bothRelease) => ModuleVersionGuard.SameBuild(postgresVersion, loadedVersion, bothRelease);

    /// <inheritdoc cref="ModuleVersionGuard.IsReleaseBuild" />
    internal static bool IsReleaseBuild(Assembly assembly) => ModuleVersionGuard.IsReleaseBuild(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.ReleaseVersion(Assembly)" />
    internal static string ReleaseVersion(Assembly assembly) => ModuleVersionGuard.ReleaseVersion(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.InformationalVersion" />
    internal static string? InformationalVersion(Assembly assembly) => ModuleVersionGuard.InformationalVersion(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.ReleaseVersion(string)" />
    internal static string ReleaseVersion(string? informationalVersion) => ModuleVersionGuard.ReleaseVersion(informationalVersion);

    /// <summary>Loads the engine by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDiagnostics() => Assembly.Load(new AssemblyName(DiagnosticsAssemblyName));

    /// <summary>Loads the shell by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadShell() => Assembly.Load(new AssemblyName(ShellAssemblyName));

    /// <summary>Loads the database core by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseCore() => Assembly.Load(new AssemblyName(DatabaseCoreAssemblyName));

    /// <summary>Loads the database kit by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseKit() => Assembly.Load(new AssemblyName(DatabaseKitAssemblyName));
}
