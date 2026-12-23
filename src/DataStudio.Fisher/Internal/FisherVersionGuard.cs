using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Internal;

namespace DataStudio.Fisher.Internal;

/// <summary>
/// Refuses to start the Fisher module beside any package it is built on but its own build - including none at all.
/// </summary>
/// <remarks>
/// What is checked is this module's (<see cref="Required" />); why, how and what it cannot cover are the shared check's (<see cref="ModuleVersionGuard" />, compiled into each
/// package from <c>src/Shared/</c>). This type and the public <c>AddFisher</c> that calls it first name no type of the packages checked, which <c>FisherVersionGuardTests</c> holds on the IL.
/// </remarks>
internal static class FisherVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Fisher";

    /// <summary>The SQLite module's assembly name.</summary>
    internal const string SqliteAssemblyName = "DataStudio.Sqlite";

    /// <summary>The shell's assembly name: a string, never a type, as every name here is.</summary>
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
        (SqliteAssemblyName, PackageName),
        (ShellAssemblyName, PackageName),
        (DatabaseCoreAssemblyName, PackageName),
        (DatabaseKitAssemblyName, PackageName),
        (StoreKitAssemblyName, PackageName),
    ];

    /// <summary>Throws unless every package in <see cref="Required" /> this process loads is the build this DataStudio.Fisher was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => ModuleVersionGuard.Ensure(PackageName, typeof(FisherVersionGuard).Assembly, Required);

    /// <summary>The check with the loader given - the seam the tests use.</summary>
    /// <param name="module">The module's own assembly, whose version is the one required.</param>
    /// <param name="load">Loads an assembly by name; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly module, Func<string, Assembly> load) => ModuleVersionGuard.Ensure(PackageName, module, Required, load);
}
