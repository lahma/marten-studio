using System.Reflection;

namespace DataStudio.Database.Services;

/// <summary>
/// The comparison every package's startup guard makes of one assembly it requires: loaded, and the same build as the requiring package's own.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it compares.</b> The informational versions. The packages are packed from one commit at one CHANGELOG version,
/// in Release, and SourceLink appends that commit after a <c>+</c>: when both assemblies are Release builds and both carry
/// one, the whole strings must match, so the same version packed from two commits is refused too. Otherwise - a Debug
/// build, where an IDE's incremental build after a commit legitimately leaves the two on different commits, or a build from
/// a tree with no git - only the part before the <c>+</c> is compared.
/// </para>
/// <para>
/// <b>What it cannot do.</b> It lives in the assembly it is used to check, so a caller that names this type cannot be compiled when that
/// assembly is missing: the caller answers a missing assembly itself (see <see cref="MissingMessage" />, whose wording it must repeat and whose
/// test pins both) and calls this type from a method of its own, so the loader's failure is raised where the caller can catch it. What this
/// type answers is another version, another commit of one version, and a missing assembly named by a loader the caller supplies.
/// </para>
/// </remarks>
internal static class StudioVersionGuard
{
    /// <summary>One required assembly: loaded, and the same build as the requiring package's own.</summary>
    /// <param name="requiringPackage">The package that requires the assembly, as its message names it.</param>
    /// <param name="requiringAssembly">The requiring package's own assembly, whose version is the one required.</param>
    /// <param name="requiredName">The required package, as its message names it.</param>
    /// <param name="load">Loads the required assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">The assembly is missing, or is another build.</exception>
    internal static void Ensure(string requiringPackage, Assembly requiringAssembly, string requiredName, Func<Assembly> load)
    {
        ArgumentNullException.ThrowIfNull(requiringAssembly);
        ArgumentNullException.ThrowIfNull(load);

        string? requiringVersion = InformationalVersion(requiringAssembly);
        string required = ReleaseVersion(requiringVersion);
        Assembly loaded;

        try
        {
            loaded = load();
        }
        catch (FileNotFoundException e)
        {
            throw new InvalidOperationException(MissingMessage(requiringPackage, required, requiredName), e);
        }

        string? loadedVersion = InformationalVersion(loaded);
        bool bothRelease = IsReleaseBuild(requiringAssembly) && IsReleaseBuild(loaded);

        if (SameBuild(requiringVersion, loadedVersion, bothRelease))
        {
            return;
        }

        // The commits were compared: name them, since the release version may well be the same on both sides.
        bool commits = bothRelease && HasBuildMetadata(requiringVersion) && HasBuildMetadata(loadedVersion);
        string shownRequired = commits ? requiringVersion! : required;
        string shownFound = commits ? loadedVersion! : ReleaseVersion(loadedVersion);

        throw new InvalidOperationException(
            $"{requiringPackage} {shownRequired} needs {requiredName} {shownRequired} exactly, and found " +
            $"{requiredName} {shownFound}. The packages are released together and must be upgraded together: a " +
            $"central PackageVersion or a PackageReference for {requiredName} must say {required}, or be removed " +
            $"and let {requiringPackage} bring it.");
    }

    /// <summary>The refusal for a required assembly the deployment lacks.</summary>
    /// <param name="requiringPackage">The package that requires the assembly, as its message names it.</param>
    /// <param name="required">The release version of the requiring package.</param>
    /// <param name="requiredName">The required package, as its message names it.</param>
    internal static string MissingMessage(string requiringPackage, string required, string requiredName) =>
        $"{requiringPackage} {required} needs {requiredName} {required} exactly, and this application was " +
        $"deployed without {requiredName}. The usual cause is a central PackageVersion for " +
        $"{requiredName} at another version under CentralPackageTransitivePinningEnabled: NuGet then " +
        $"drops {requiredName} from the graph without a warning. The packages are released together: pin " +
        $"{requiredName} to {required}, or remove its PackageVersion row and let {requiringPackage} bring it.";

    /// <summary>
    /// Whether two informational versions name the same build. When both assemblies are Release builds and both carry
    /// build metadata - the <c>+&lt;commit&gt;</c> SourceLink appends - the whole strings must match, so two packed builds of
    /// one version from different commits are told apart. Otherwise the release versions (the part before the <c>+</c>)
    /// must match: a Debug build is a development tree, where an IDE's incremental build after a commit recompiles
    /// one package with the new commit and leaves an unchanged one with the old one, and that is not a skew.
    /// </summary>
    /// <param name="requiringVersion">The requiring package's informational version.</param>
    /// <param name="loadedVersion">The loaded assembly's informational version.</param>
    /// <param name="bothRelease">Whether both assemblies say <c>[AssemblyConfiguration("Release")]</c>, as every pack does.</param>
    internal static bool SameBuild(string? requiringVersion, string? loadedVersion, bool bothRelease) =>
        bothRelease && HasBuildMetadata(requiringVersion) && HasBuildMetadata(loadedVersion)
            ? string.Equals(requiringVersion, loadedVersion, StringComparison.Ordinal)
            : string.Equals(ReleaseVersion(requiringVersion), ReleaseVersion(loadedVersion), StringComparison.Ordinal);

    /// <summary>Whether an assembly was built in the Release configuration, as every pack of the packages is.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static bool IsReleaseBuild(Assembly assembly) =>
        string.Equals(
            assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
            "Release",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>An assembly's informational version up to the <c>+</c>, or its assembly version without one.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static string ReleaseVersion(Assembly assembly) => ReleaseVersion(InformationalVersion(assembly));

    /// <summary>An assembly's informational version as it carries it, or its assembly version when it has none.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static string? InformationalVersion(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? assembly.GetName().Version?.ToString();

    /// <summary>The part of an informational version before the <c>+</c> build metadata, or <c>?</c> for none.</summary>
    /// <param name="informationalVersion">The version as the assembly carries it.</param>
    internal static string ReleaseVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return "?";
        }

        int plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);

        return plus < 0 ? informationalVersion : informationalVersion[..plus];
    }

    private static bool HasBuildMetadata(string? informationalVersion) =>
        informationalVersion?.Contains('+', StringComparison.Ordinal) == true;
}
