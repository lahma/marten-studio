using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Marten.Internal;

/// <summary>
/// Refuses to start the Marten module beside any package it is built on but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// What is checked is this module's (<see cref="Required" />); why, how and what it cannot cover are the shared check's (<see cref="ModuleVersionGuard" />, compiled into each
/// package from <c>src/Shared/</c>). This type and the public <c>AddMarten</c> that calls it first name no type of the packages checked, which <c>PostgresVersionGuardTests</c> holds on the IL.
/// </para>
/// <para>
/// <c>AddMartenDiagnostics</c> on the health checks builder calls it first too. Neither public signature names a package checked but the shell, through <c>AddMarten</c>'s builder:
/// a missing or older DataStudio.Postgres or engine reaches this guard, as it does not reach <c>AddPostgres</c>'s own.
/// </para>
/// <para>
/// <b>Who brings what.</b> The module references the Postgres module and the store kit itself; the rest reaches it through the Postgres module, which is what a refusal names.
/// </para>
/// </remarks>
internal static class PostgresVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Marten";

    /// <summary>The Postgres module's assembly name: a string, never a type, as every name here is.</summary>
    internal const string PostgresAssemblyName = "DataStudio.Postgres";

    /// <summary>The engine's assembly name.</summary>
    internal const string DiagnosticsAssemblyName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The shell's assembly name.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>The store kit's assembly name.</summary>
    internal const string StoreKitAssemblyName = "DataStudio.JasperFx";

    /// <summary>The packages the module is built on, each with the package whose reference brings it, in the order they are checked.</summary>
    internal static IReadOnlyList<(string Name, string Bringer)> Required { get; } =
    [
        (PostgresAssemblyName, PackageName),
        (DiagnosticsAssemblyName, PostgresAssemblyName),
        (ShellAssemblyName, PostgresAssemblyName),
        (DatabaseCoreAssemblyName, PostgresAssemblyName),
        (DatabaseKitAssemblyName, PostgresAssemblyName),
        (StoreKitAssemblyName, PackageName),
    ];

    /// <summary>Throws unless every package in <see cref="Required" /> this process loads is the build this DataStudio.Marten was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => ModuleVersionGuard.Ensure(PackageName, typeof(PostgresVersionGuard).Assembly, Required);

    /// <summary>The check with the loader given - the seam the tests use.</summary>
    /// <param name="module">The module's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads an assembly by name; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly module, Func<string, Assembly> load) => ModuleVersionGuard.Ensure(PackageName, module, Required, load);
}
