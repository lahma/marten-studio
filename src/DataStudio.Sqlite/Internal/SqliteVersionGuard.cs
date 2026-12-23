using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Sqlite.Internal;

/// <summary>
/// Refuses to start the SQLite module beside any package it is built on but its own build - including none at all.
/// </summary>
/// <remarks>
/// What is checked is this module's (<see cref="Required" />); why, and how, is the shared check's (<see cref="ModuleVersionGuard" />, compiled into each module from
/// <c>src/Shared/</c>). This type and the public <c>AddSqlite</c> that calls it first name no type of the packages checked, which <c>SqliteVersionGuardTests</c> holds on the IL.
/// </remarks>
internal static class SqliteVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Sqlite";

    /// <summary>The shell's assembly name: a string, never a type, as every name here is.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>The packages the module is built on, in the order they are checked.</summary>
    internal static IReadOnlyList<string> Required { get; } = [ShellAssemblyName, DatabaseCoreAssemblyName, DatabaseKitAssemblyName];

    /// <summary>Throws unless every package in <see cref="Required" /> this process loads is the build this DataStudio.Sqlite was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => ModuleVersionGuard.Ensure(PackageName, typeof(SqliteVersionGuard).Assembly, Required);

    /// <summary>The check with the loader, and optionally the comparison, given - the seam the tests use.</summary>
    /// <param name="module">The module's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads an assembly by name; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="compare">The comparison, or <see langword="null" /> for the core's.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version, or is a core whose startup check this module cannot call.</exception>
    internal static void Ensure(Assembly module, Func<string, Assembly> load, Action<Assembly, Func<string, Assembly>>? compare = null) =>
        ModuleVersionGuard.Ensure(PackageName, module, Required, load, compare);
}
