// Linked into a module's compilation by its project (<Compile Include="../Shared/..." />); no project compiles this folder by itself.

using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Database.Services;

namespace DataStudio.Internal;

/// <summary>
/// The check of a module whose comparison is the core's own <see cref="StudioVersionGuard" />: the core first, then every package the module is built on, in the module's order.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> A module is one program with the packages it is built on: they grant it their internals, so a module beside a newer one of them is a
/// <see cref="MissingMethodException" /> on the first internal signature that moved. The nuspec pins each exactly, and NuGet enforces that pin everywhere but one place: with
/// <c>CentralPackageTransitivePinningEnabled</c> and a central <c>PackageVersion</c> for one of them at another version, the resolver drops it from the graph without a diagnostic
/// - a green build and a <see cref="FileNotFoundException" /> at startup.
/// </para>
/// <para>
/// <b>What the split and the scan are for.</b> A module's guard names no type of the packages it checks, and neither does the public <c>Add…()</c> that calls it first: everything
/// that does is behind a <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until the guard has passed. The assemblies are loaded by name. Each
/// module's version guard tests scan the IL to keep it that way. The comparison is the core's <see cref="StudioVersionGuard" />, which lives in an assembly being checked: the one
/// method that names it (<c>Compare</c>) is compiled only after the core was loaded, and a core that is missing is answered here, in the core's own words
/// (<c>StudioVersionGuard.MissingMessage</c>, which the same tests pin), so a deployment without it is told why.
/// </para>
/// <para>
/// <b>What it cannot cover.</b> A module's <c>Add…()</c> extends the shell's <c>DataStudioBuilder</c>, so a missing or older shell fails in the loader before the guard's first
/// line, with a <see cref="FileNotFoundException" /> that names it; the guard answers a <em>newer</em> one, or another commit of the same version.
/// </para>
/// </remarks>
internal static partial class ModuleVersionGuard
{
    /// <summary>The database core's assembly name: a string, never a type, for the reason in the remarks.</summary>
    private const string CoreAssemblyName = "DataStudio.Database.Core";

    /// <summary>Throws unless every package in <paramref name="required" /> is the build <paramref name="module" /> was packed with.</summary>
    /// <param name="package">The module's package name, as a refusal names it.</param>
    /// <param name="module">The module's own assembly, whose version is the one required.</param>
    /// <param name="required">The packages the module is built on, the database core among them, in the order they are compared.</param>
    /// <param name="load">Loads an assembly by name, or <see langword="null" /> for the runtime's own; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="compare">The comparison, or <see langword="null" /> for the core's: what a test gives to stand in for a core whose check changed shape.</param>
    /// <exception cref="InvalidOperationException">Any is missing, or is another version, or is a core whose startup check this module cannot call.</exception>
    internal static void Ensure(
        string package,
        Assembly module,
        IReadOnlyList<string> required,
        Func<string, Assembly>? load = null,
        Action<Assembly, Func<string, Assembly>>? compare = null)
    {
        ArgumentNullException.ThrowIfNull(module);

        Func<string, Assembly> loader = load ?? Load;
        Assembly core;

        try
        {
            core = loader(CoreAssemblyName);
        }
        catch (FileNotFoundException e)
        {
            // The comparison lives in the core, which is not here to name it: the sentence is the core's own, repeated.
            throw new InvalidOperationException(MissingMessage(package, ReleaseVersion(module), CoreAssemblyName, package), e);
        }

        Func<string, Assembly> withCore = name => name == CoreAssemblyName ? core : loader(name);

        try
        {
            if (compare is null)
            {
                Compare(package, module, required, withCore);
            }
            else
            {
                compare(module, withCore);
            }
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException)
        {
            // The core is here, but of a build whose StudioVersionGuard.Ensure moved or changed shape - a version skew, and the bare MissingMethodException this guard exists to
            // replace. Its version is read from the assembly, which needs no core type.
            throw new InvalidOperationException(SkewWording(package, ReleaseVersion(module), InformationalVersion(core)), e);
        }
    }

    /// <summary>
    /// The refusal for a core of another build whose own check could not be called, in the words the core's guard uses for a version skew (<c>StudioVersionGuard.Ensure</c>), with
    /// the cause this module can see added.
    /// </summary>
    private static string SkewWording(string package, string required, string? found) =>
        $"{package} {required} needs {CoreAssemblyName} {required} exactly, and found " +
        $"{CoreAssemblyName} {found ?? "of another build"}, whose startup check this version of {package} cannot call. " +
        $"The packages are released together and must be upgraded together: a central PackageVersion or a PackageReference for " +
        $"{CoreAssemblyName} must say {required}, or be removed and let {package} bring it.";

    /// <summary>The comparison, once the core is known to be loadable: the only method that names a type of another package.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Compare(string package, Assembly module, IReadOnlyList<string> required, Func<string, Assembly> load)
    {
        foreach (string name in required)
        {
            StudioVersionGuard.Ensure(package, module, name, () => load(name));
        }
    }

    /// <summary>Loads an assembly by name - the one place a checked package meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly Load(string name) => Assembly.Load(new AssemblyName(name));
}
