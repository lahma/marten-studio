using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Database.Services;

namespace DataStudio.Sqlite.Internal;

/// <summary>
/// Refuses to start the SQLite module beside any DataStudio (the shell), DataStudio.Database.Core or DataStudio.Database (the kit) but its own build - including none at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The module is one program with the three packages it is built on: they grant it their internals, so a DataStudio.Sqlite 3.0.0 beside a DataStudio.Database 3.0.1 is a
/// <see cref="MissingMethodException" /> on the first internal signature that moved. The nuspec pins each exactly, and NuGet enforces that pin everywhere but one place: with
/// <c>CentralPackageTransitivePinningEnabled</c> and a central <c>PackageVersion</c> for one of them at another version, the resolver drops it from the graph without a diagnostic
/// - a green build and a <see cref="FileNotFoundException" /> at startup. The same guard, for the same reason, as the other database modules' guards.
/// </para>
/// <para>
/// <b>What the split and the scan are for.</b> This type names no type of the packages it checks, and neither does the public <c>AddSqlite</c> that calls it first: everything that does
/// is behind a <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until this guard has passed. The assemblies are loaded by name, from methods of their
/// own. <c>SqliteVersionGuardTests</c> scans the IL of both to keep it that way. The comparison itself is the core's <see cref="StudioVersionGuard" />, which lives in an assembly this
/// guard checks: the method that names it is compiled only after the core was loaded here, and a core that is missing is answered by this guard's own sentence (the core's
/// <c>StudioVersionGuard.MissingMessage</c>, repeated word for word, which <c>SqliteVersionGuardTests</c> pins), so a deployment without it is told why.
/// </para>
/// <para>
/// <b>What it cannot cover.</b> <c>AddSqlite</c> extends the shell's <c>DataStudioBuilder</c>, so a missing or older shell fails in the loader before the guard's first line, with a
/// <see cref="FileNotFoundException" /> that names it; this guard answers a <em>newer</em> one, or another commit of the same version.
/// </para>
/// </remarks>
internal static class SqliteVersionGuard
{
    /// <summary>The package's own name, as a refusal names it.</summary>
    internal const string PackageName = "DataStudio.Sqlite";

    /// <summary>The shell's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>The database core's assembly name, checked the same way.</summary>
    internal const string DatabaseCoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>The database kit's assembly name, checked the same way.</summary>
    internal const string DatabaseKitAssemblyName = "DataStudio.Database";

    /// <summary>Throws unless the DataStudio, DataStudio.Database.Core and DataStudio.Database this process loads are the builds this DataStudio.Sqlite was packed with.</summary>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => Ensure(typeof(SqliteVersionGuard).Assembly, LoadShell, LoadDatabaseCore, LoadDatabaseKit);

    /// <summary>The whole check with the three assemblies supplied - a seam the tests use: the core first (its absence is answered here), then the shell, then the kit.</summary>
    /// <param name="sqliteAssembly">DataStudio.Sqlite's own assembly, whose version is the one required.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseCore">Loads the database core's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadDatabaseKit">Loads the database kit's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version.</exception>
    internal static void Ensure(Assembly sqliteAssembly, Func<Assembly> loadShell, Func<Assembly> loadDatabaseCore, Func<Assembly> loadDatabaseKit)
    {
        ArgumentNullException.ThrowIfNull(sqliteAssembly);

        Assembly core;

        try
        {
            core = loadDatabaseCore();
        }
        catch (FileNotFoundException e)
        {
            // The comparison lives in the core, which is not here to name it: the sentence is the core's own (StudioVersionGuard.MissingMessage), repeated.
            string required = ReleaseVersion(sqliteAssembly);
            throw new InvalidOperationException(
                $"{PackageName} {required} needs {DatabaseCoreAssemblyName} {required} exactly, and this application was " +
                $"deployed without {DatabaseCoreAssemblyName}. The usual cause is a central PackageVersion for " +
                $"{DatabaseCoreAssemblyName} at another version under CentralPackageTransitivePinningEnabled: NuGet then " +
                $"drops {DatabaseCoreAssemblyName} from the graph without a warning. The packages are released together: pin " +
                $"{DatabaseCoreAssemblyName} to {required}, or remove its PackageVersion row and let {PackageName} bring it.",
                e);
        }

        Compare(sqliteAssembly, loadShell, () => core, loadDatabaseKit);
    }

    /// <summary>The comparison, once the core is known to be loadable: the only method that names a type of another package.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Compare(Assembly sqliteAssembly, Func<Assembly> loadShell, Func<Assembly> core, Func<Assembly> loadDatabaseKit)
    {
        StudioVersionGuard.Ensure(PackageName, sqliteAssembly, ShellAssemblyName, loadShell);
        StudioVersionGuard.Ensure(PackageName, sqliteAssembly, DatabaseCoreAssemblyName, core);
        StudioVersionGuard.Ensure(PackageName, sqliteAssembly, DatabaseKitAssemblyName, loadDatabaseKit);
    }

    /// <summary>An assembly's informational version up to the <c>+</c> build metadata, or its assembly version, or <c>?</c>.</summary>
    private static string ReleaseVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString();

        if (string.IsNullOrWhiteSpace(version))
        {
            return "?";
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);

        return plus < 0 ? version : version[..plus];
    }

    /// <summary>Loads the shell by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadShell() => Assembly.Load(new AssemblyName(ShellAssemblyName));

    /// <summary>Loads the database core by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseCore() => Assembly.Load(new AssemblyName(DatabaseCoreAssemblyName));

    /// <summary>Loads the database kit by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDatabaseKit() => Assembly.Load(new AssemblyName(DatabaseKitAssemblyName));
}
