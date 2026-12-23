using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Marten.Internal;

/// <summary>
/// Refuses to start the Marten module beside any DataStudio.Postgres, DataStudio.Postgres.Diagnostics, DataStudio (the shell), DataStudio.Database.Core, DataStudio.Database (the database kit) or DataStudio.JasperFx (the store kit) but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> DataStudio.Marten and DataStudio.Postgres are one program split in two files: DataStudio.Postgres grants
/// DataStudio.Marten its internals, so DataStudio.Marten 2.0.0 beside DataStudio.Postgres 2.0.1 is a
/// <see cref="MissingMethodException" /> on the first internal signature that moved. The nuspec pins
/// <c>DataStudio.Postgres [&lt;version&gt;]</c> exactly (<c>DataStudio.Marten.csproj</c>), and NuGet enforces that pin
/// everywhere but one place: with <c>CentralPackageTransitivePinningEnabled</c> and a central
/// <c>PackageVersion</c> for DataStudio.Postgres at another version, SDK 10.0.402's resolver drops DataStudio.Postgres
/// from the graph without a diagnostic - a green build and a <see cref="FileNotFoundException" /> at startup
/// (measured by PS-0, 2026-10-20; closest upstream report NuGet/Home#14698). A host that silences NU1608 and
/// references another DataStudio.Postgres directly gets the other half: the wrong assembly, loaded.
/// </para>
/// <para>
/// <b>How it can run at all when DataStudio.Postgres is missing.</b> This type names no DataStudio.Postgres type, and
/// neither does the public <c>AddMarten</c> that calls it first: everything that does is behind a
/// <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until this guard has
/// passed. The assembly is loaded by name, from a <see cref="MethodImplOptions.NoInlining" /> method of its own.
/// <c>PostgresVersionGuardTests</c> scans the IL of both to keep it that way, because in every test
/// host DataStudio.Postgres is present and a reference that crept in would break nothing there.
/// </para>
/// <para>
/// <b>What it compares.</b> The informational versions, by the shared comparison (<see cref="ModuleVersionGuard" />, compiled into each module from <c>src/Shared/</c>).
/// </para>
/// </remarks>
internal static class PostgresVersionGuard
{
    /// <summary>The Postgres module's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string PostgresAssemblyName = "DataStudio.Postgres";

    /// <summary>The engine's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DiagnosticsAssemblyName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The shell's assembly name (v2 step 3), checked the same way: a string, never a type.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name, checked the same way: a string, never a type.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>The store kit's assembly name, checked the same way: a string, never a type.</summary>
    internal const string StoreKitAssemblyName = "DataStudio.JasperFx";

    /// <summary>
    /// Throws unless the DataStudio.Postgres, DataStudio.Postgres.Diagnostics, DataStudio, DataStudio.Database.Core, DataStudio.Database and DataStudio.JasperFx this process loads are the builds this
    /// DataStudio.Marten was packed with.
    /// </summary>
    /// <exception cref="InvalidOperationException">Either is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() =>
        Ensure(typeof(PostgresVersionGuard).Assembly, LoadPostgres, LoadDiagnostics, LoadShell, LoadDatabaseCore, LoadDatabaseKit, LoadStoreKit);

    /// <summary>The check for DataStudio.Postgres alone, with the two assemblies supplied - a seam the tests use.</summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">DataStudio.Postgres is missing, or is another version.</exception>
    internal static void Ensure(Assembly martenAssembly, Func<Assembly> loadPostgres) =>
        EnsureAssembly(PostgresAssemblyName, "DataStudio.Marten", martenAssembly, loadPostgres);

    /// <summary>
    /// The whole check, with the three assemblies supplied - the seam the tests use: DataStudio.Postgres first, then the
    /// DataStudio.Postgres.Diagnostics it is built on, which DataStudio.Marten reaches through DataStudio.Postgres and names directly
    /// (the health export), and which a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Either is missing, or is another version.</exception>
    internal static void Ensure(Assembly martenAssembly, Func<Assembly> loadPostgres, Func<Assembly> loadDiagnostics)
    {
        EnsureAssembly(PostgresAssemblyName, "DataStudio.Marten", martenAssembly, loadPostgres);
        EnsureAssembly(DiagnosticsAssemblyName, "DataStudio.Postgres", martenAssembly, loadDiagnostics);
    }

    /// <summary>
    /// The whole check, with the four assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, then the shell
    /// (<c>DataStudio</c>), which DataStudio.Marten reaches through DataStudio.Postgres and names directly (the layout, the rail and the JSON viewer are its).
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics);
        EnsureAssembly(ShellAssemblyName, "DataStudio.Postgres", martenAssembly, loadShell);
    }

    /// <summary>
    /// The whole check, with the five assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, then the database core
    /// (<c>DataStudio.Database.Core</c>), which DataStudio.Marten names directly (the scope, the source seam and the log values are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell);
        EnsureAssembly(DatabaseCoreAssemblyName, "DataStudio.Postgres", martenAssembly, loadDatabaseCore);
    }

    /// <summary>
    /// The whole check, with the six assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, the database core, then the database kit
    /// (<c>DataStudio.Database</c>), which DataStudio.Marten names directly (the scope selector, the browser and the rail are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore,
        Func<Assembly> loadDatabaseKit)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell, loadDatabaseCore);
        EnsureAssembly(DatabaseKitAssemblyName, "DataStudio.Postgres", martenAssembly, loadDatabaseKit);
    }

    /// <summary>
    /// The whole check, with the seven assemblies supplied - the seam the tests use: DataStudio.Postgres, the engine, the shell, the database core, the database kit, then the store kit
    /// (<c>DataStudio.JasperFx</c>), which DataStudio.Marten names directly (the documents, streams, projections and tenants it shows are its) and a deployment can lack or skew in the same way.
    /// </summary>
    /// <param name="martenAssembly">DataStudio.Marten's own assembly, whose version is the one required.</param>
    /// <param name="loadPostgres">Loads the Postgres module's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDiagnostics">Loads the engine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadStoreKit">Loads the store kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(
        Assembly martenAssembly,
        Func<Assembly> loadPostgres,
        Func<Assembly> loadDiagnostics,
        Func<Assembly> loadShell,
        Func<Assembly> loadDatabaseCore,
        Func<Assembly> loadDatabaseKit,
        Func<Assembly> loadStoreKit)
    {
        Ensure(martenAssembly, loadPostgres, loadDiagnostics, loadShell, loadDatabaseCore, loadDatabaseKit);
        EnsureAssembly(StoreKitAssemblyName, "DataStudio.Marten", martenAssembly, loadStoreKit);
    }

    /// <summary>One required assembly, checked by the shared comparison in this module's name; <paramref name="bringer" /> is the package whose reference brings it.</summary>
    private static void EnsureAssembly(string name, string bringer, Assembly martenAssembly, Func<Assembly> load) =>
        ModuleVersionGuard.EnsureAssembly("DataStudio.Marten", name, bringer, martenAssembly, load);

    /// <inheritdoc cref="ModuleVersionGuard.SameBuild" />
    internal static bool SameBuild(string? martenVersion, string? loadedVersion, bool bothRelease) => ModuleVersionGuard.SameBuild(martenVersion, loadedVersion, bothRelease);

    /// <inheritdoc cref="ModuleVersionGuard.IsReleaseBuild" />
    internal static bool IsReleaseBuild(Assembly assembly) => ModuleVersionGuard.IsReleaseBuild(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.ReleaseVersion(Assembly)" />
    internal static string ReleaseVersion(Assembly assembly) => ModuleVersionGuard.ReleaseVersion(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.InformationalVersion" />
    internal static string? InformationalVersion(Assembly assembly) => ModuleVersionGuard.InformationalVersion(assembly);

    /// <inheritdoc cref="ModuleVersionGuard.ReleaseVersion(string)" />
    internal static string ReleaseVersion(string? informationalVersion) => ModuleVersionGuard.ReleaseVersion(informationalVersion);

    /// <summary>Loads the Postgres module by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadPostgres() => Assembly.Load(new AssemblyName(PostgresAssemblyName));

    /// <summary>Loads the engine by name, for the same reason and from a method of its own.</summary>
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

    /// <summary>Loads the store kit by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadStoreKit() => Assembly.Load(new AssemblyName(StoreKitAssemblyName));
}
