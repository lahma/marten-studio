using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Postgres.Internal;

/// <summary>
/// Refuses to run the Postgres engine beside any DataStudio.Database.Core but its own build - including none at all - so that a host which uses the engine alone
/// (<c>AddPostgresDiagnostics()</c>, the health check, the connection history) is told why, whatever the module above it does.
/// </summary>
/// <remarks>
/// Why, how and what it cannot cover are the shared check's (<see cref="ModuleVersionGuard" />, compiled into each package from <c>src/Shared/</c>). Every public entry point of the
/// engine calls this first, and neither it nor they name a core type, which <c>DatabaseCoreVersionGuardTests</c> holds on the IL. No public signature of the engine names the
/// core, so a missing or older one reaches the guard too. The Postgres module's own guard (<c>PostgresDiagnosticsVersionGuard</c>) checks the core for a host that adds the
/// module; this one is for the host that does not.
/// </remarks>
internal static class DatabaseCoreVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The core's assembly name: a string, never a type, as every name here is.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The packages the engine is built on, each with the package whose reference brings it, in the order they are checked.</summary>
    internal static IReadOnlyList<(string Name, string Bringer)> Required { get; } =
    [
        (DatabaseCoreAssemblyName, PackageName),
    ];

    /// <summary>Throws unless every package in <see cref="Required" /> this process loads is the build this DataStudio.Postgres.Diagnostics was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => ModuleVersionGuard.Ensure(PackageName, typeof(DatabaseCoreVersionGuard).Assembly, Required);

    /// <summary>The check with the loader given - the seam the tests use.</summary>
    /// <param name="engine">The engine's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads an assembly by name; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly engine, Func<string, Assembly> load) => ModuleVersionGuard.Ensure(PackageName, engine, Required, load);
}
