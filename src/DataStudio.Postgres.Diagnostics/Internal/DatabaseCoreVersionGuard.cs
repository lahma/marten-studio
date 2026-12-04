using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataStudio.Postgres.Internal;

/// <summary>
/// Refuses to run the Postgres engine beside any DataStudio.Database.Core but its own build - including none at all - so that a host which uses the
/// engine alone (<c>AddPostgresDiagnostics()</c>, the health check, the connection history) is told why, whatever the module above it does.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The engine is built on the core and is packed with an exact dependency on it, which NuGet enforces everywhere but one place:
/// with <c>CentralPackageTransitivePinningEnabled</c> and a central <c>PackageVersion</c> for DataStudio.Database.Core at another version, the
/// resolver drops it from the graph without a diagnostic - a green build and a bare <see cref="FileNotFoundException" /> or
/// <see cref="MissingMethodException" /> at startup. The Postgres module's own guard (<c>PostgresDiagnosticsVersionGuard</c>) checks the core
/// for a host that adds the module; this one is for the host that does not.
/// </para>
/// <para>
/// <b>The comparison is the core's, and so is its refusal for a skewed build;</b> the one thing the core cannot say is that it is missing, because
/// a method that names a core type cannot be compiled then. So <see cref="Ensure()" /> names no core type: it calls the core's
/// <c>StudioVersionGuard</c> from a <see cref="MethodImplOptions.NoInlining" /> method of its own, catches the loader's
/// <see cref="FileNotFoundException" /> for the core, and words that refusal from <see cref="MissingWording" />, which a test pins to the core's
/// own. <c>DatabaseCoreVersionGuardTests</c> scans the IL to keep it that way.
/// </para>
/// </remarks>
internal static class DatabaseCoreVersionGuard
{
    /// <summary>The package that requires the core, as the guard's messages name it.</summary>
    internal const string RequiringPackage = "DataStudio.Postgres.Diagnostics";

    /// <summary>The core's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string CoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>Throws unless the DataStudio.Database.Core this process loads is the build this engine was packed with.</summary>
    /// <exception cref="InvalidOperationException">The core is missing, or is another version.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure()
    {
        Assembly engine = typeof(DatabaseCoreVersionGuard).Assembly;

        try
        {
            EnsureCore(engine);
        }
        catch (FileNotFoundException e) when (e.FileName?.StartsWith(CoreAssemblyName, StringComparison.Ordinal) == true)
        {
            // The loader could not compile the call into the core: it is not here.
            throw new InvalidOperationException(MissingWording(ReleaseVersion(engine)), e);
        }
    }

    /// <summary>The refusal for a core the deployment lacks, in the words the core's own guard uses for the same case.</summary>
    /// <param name="required">The engine's release version.</param>
    internal static string MissingWording(string required) =>
        $"{RequiringPackage} {required} needs {CoreAssemblyName} {required} exactly, and this application was " +
        $"deployed without {CoreAssemblyName}. The usual cause is a central PackageVersion for " +
        $"{CoreAssemblyName} at another version under CentralPackageTransitivePinningEnabled: NuGet then " +
        $"drops {CoreAssemblyName} from the graph without a warning. The packages are released together: pin " +
        $"{CoreAssemblyName} to {required}, or remove its PackageVersion row and let {RequiringPackage} bring it.";

    /// <summary>The check, in a method of its own so that the loader's failure for a missing core is raised here, inside the caller's <c>try</c>.</summary>
    /// <param name="engine">The engine's own assembly, whose version is the one required.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EnsureCore(Assembly engine) =>
        DataStudio.Database.Services.StudioVersionGuard.Ensure(RequiringPackage, engine, CoreAssemblyName, LoadCore);

    /// <summary>Loads the core by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadCore() => Assembly.Load(new AssemblyName(CoreAssemblyName));

    /// <summary>An assembly's informational version up to the <c>+</c> build metadata, or its assembly version without one.</summary>
    private static string ReleaseVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString();

        if (string.IsNullOrWhiteSpace(version))
        {
            return "?";
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);

        return plus < 0 ? version : version[..plus];
    }
}
