using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Postgres.Internal;

/// <summary>
/// Refuses to start the Postgres module beside any package it is built on but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// What is checked is this module's (<see cref="Required" />); why, how and what it cannot cover are the shared check's (<see cref="ModuleVersionGuard" />, compiled into each
/// package from <c>src/Shared/</c>). This type and the public <c>AddPostgres</c> that calls it first name no type of the packages checked, which <c>PostgresDiagnosticsVersionGuardTests</c> holds on the IL.
/// </para>
/// <para>
/// <b>What its public signature names.</b> <c>AddPostgres</c>'s own parameter type, <c>Action&lt;PostgresOptions&gt;</c>, names a type that derives from the engine's
/// <c>PostgresDiagnosticsOptions</c>, so the runtime loads the engine to compile <c>AddPostgres</c> itself, in every host, with a <c>configure</c> lambda or without, before the
/// guard's first line. A deployment with no engine, or an older one, therefore fails in the loader when <c>AddPostgres</c> is first called, with a
/// <see cref="FileNotFoundException" /> that names <c>DataStudio.Postgres.Diagnostics</c> and the version it wants (measured on 2026-11-01 against throwaway hosts: the engine
/// missing, and an older 0.9.0 under a 0.10.0 DataStudio.Postgres). This guard is what answers a <em>newer</em> engine, or another commit of the same version, with the
/// central-pin message; the shell is the same case. <c>DataStudio.Marten</c>'s <c>PostgresVersionGuard</c> runs before any options type is named, so for a Marten host it
/// answers a missing, older, newer or other-commit DataStudio.Postgres and engine itself; only the shell is the loader's when it is missing or older.
/// </para>
/// </remarks>
internal static class PostgresDiagnosticsVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Postgres";

    /// <summary>The engine's assembly name: a string, never a type, as every name here is.</summary>
    internal const string DiagnosticsAssemblyName = "DataStudio.Postgres.Diagnostics";

    /// <summary>The shell's assembly name.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name. The core is the engine's own exact dependency and reaches this module only through it.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name: the module's own exact dependency.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>The packages the module is built on, each with the package whose reference brings it, in the order they are checked.</summary>
    internal static IReadOnlyList<(string Name, string Bringer)> Required { get; } =
    [
        (DiagnosticsAssemblyName, PackageName),
        (ShellAssemblyName, PackageName),
        (DatabaseCoreAssemblyName, PackageName),
        (DatabaseKitAssemblyName, PackageName),
    ];

    /// <summary>Throws unless every package in <see cref="Required" /> this process loads is the build this DataStudio.Postgres was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => ModuleVersionGuard.Ensure(PackageName, typeof(PostgresDiagnosticsVersionGuard).Assembly, Required);

    /// <summary>The check with the loader given - the seam the tests use.</summary>
    /// <param name="module">The module's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads an assembly by name; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly module, Func<string, Assembly> load) => ModuleVersionGuard.Ensure(PackageName, module, Required, load);
}
