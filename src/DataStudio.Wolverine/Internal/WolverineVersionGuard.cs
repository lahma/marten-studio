using System.Reflection;
using System.Runtime.CompilerServices;

using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Internal;

/// <summary>
/// Refuses to start the Wolverine module beside a DataStudio (the shell) that is not its own build, or on a Wolverine below its floor or of another major (D57,
/// D30's discipline, <c>KafkaCoreVersionGuard</c> and <c>DekafClientGuard</c> are its models).
/// </summary>
/// <remarks>
/// <para>
/// <b>The shell.</b> The shell grants this assembly its internals, so one skewed assembly is a <see cref="MissingMethodException" /> on the first internal signature that
/// moved. The nuspec pins the shell exactly, and NuGet enforces that pin everywhere but one place: a central <c>PackageVersion</c> for the shell at another version under
/// <c>CentralPackageTransitivePinningEnabled</c> drops it from the graph without a diagnostic. The informational versions are compared: when both assemblies are Release
/// builds and both carry a commit (SourceLink's <c>+&lt;commit&gt;</c>) the whole strings, otherwise the part before the <c>+</c>.
/// </para>
/// <para>
/// <b>Wolverine.</b> The module runs on the Wolverine the host already loads, so NuGet's floor does not reach it: a host can take an older WolverineFx through a lower pin,
/// and a Wolverine 8 is another program under the same package id. Either would start and fail at an arbitrary call. The loaded assembly's informational version is read, with no
/// Wolverine type named: the method loads the assembly by name. The floor is the build's own, <c>DataStudioWolverineFloor</c> of <c>Directory.Packages.props</c>, written into
/// this assembly's <see cref="AssemblyMetadataAttribute" /> by the project file, never a literal in this file (<c>WolverineVersionGuardTests</c> holds that the two agree). From
/// the floor up to, not including, the next major; a pre-release of a version counts as that version. A Wolverine that is not loaded at all is not this guard's business: the module's
/// startup guard says that a host has none.
/// </para>
/// <para>
/// <b>How it can run at all when one is missing.</b> This type names no type of the shell or of Wolverine, and neither does the public <c>AddWolverine</c> that calls it first:
/// everything that does is behind a <see cref="MethodImplOptions.NoInlining" /> method, so the JIT resolves none of it until this guard has passed. Each assembly is loaded by name,
/// from a method of its own. <c>WolverineVersionGuardTests</c> scans the IL of <c>AddWolverine</c> to keep it that way.
/// </para>
/// </remarks>
internal static class WolverineVersionGuard
{
    /// <summary>The shell's assembly name: a string, never a type, for the reason in the remarks.</summary>
    internal const string ShellAssemblyName = "DataStudio";

    /// <summary>Wolverine's assembly name (the package is WolverineFx): a string, never a type.</summary>
    internal const string WolverineAssemblyName = "Wolverine";

    /// <summary>The key of the assembly metadata the build writes the floor under.</summary>
    internal const string FloorMetadataKey = "DataStudioWolverineFloor";

    /// <summary>The only Wolverine major this build supports.</summary>
    internal const int SupportedMajor = 7;

    /// <summary>Throws unless the shell this process loads is this module's own build and the Wolverine it loads is of a version this build supports.</summary>
    /// <exception cref="InvalidOperationException">The shell is missing or another build, or the Wolverine is below the floor or another major.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure() => Ensure(typeof(WolverineVersionGuard).Assembly, LoadShell, LoadWolverine);

    /// <summary>The whole check, with the loaders supplied - the seam the tests use: the shell first, then Wolverine.</summary>
    /// <param name="self">DataStudio.Wolverine's own assembly, whose version is the one required of the shell and whose metadata holds the floor.</param>
    /// <param name="loadShell">Loads the shell's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <param name="loadWolverine">Loads Wolverine's assembly; may throw <see cref="FileNotFoundException" />.</param>
    /// <exception cref="InvalidOperationException">The shell is missing or another build, or the Wolverine is below the floor or another major.</exception>
    internal static void Ensure(Assembly self, Func<Assembly> loadShell, Func<Assembly> loadWolverine)
    {
        EnsureShell(self, loadShell);

        Assembly wolverine;

        try
        {
            wolverine = loadWolverine();
        }
        catch (FileNotFoundException)
        {
            return;
        }

        Ensure(ParseCore(InformationalVersion(wolverine)), Floor(self), ReleaseVersion(InformationalVersion(self)));
    }

    /// <summary>The Wolverine check with the loaded version, the build's floor and the module's own version supplied - the seam the tests use.</summary>
    /// <param name="loaded">The loaded Wolverine's version; <see langword="null" /> when it cannot be read, which passes.</param>
    /// <param name="floor">The lowest Wolverine this build supports.</param>
    /// <param name="ownVersion">The module's own release version, as the message names it.</param>
    /// <exception cref="InvalidOperationException">The Wolverine is below the floor, or another major.</exception>
    internal static void Ensure(Version? loaded, Version floor, string ownVersion)
    {
        ArgumentNullException.ThrowIfNull(floor);

        if (loaded is null || (loaded >= floor && loaded.Major == SupportedMajor))
        {
            return;
        }

        string next = (SupportedMajor + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".0.0";

        throw new InvalidOperationException(WolverineText.WolverineRefusal(
            ownVersion,
            Show(loaded),
            "[" + Show(floor) + ", " + next + ")",
            Show(floor),
            SupportedMajor.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>The shell: loaded, and the same build as this module's own.</summary>
    private static void EnsureShell(Assembly self, Func<Assembly> loadShell)
    {
        string? own = InformationalVersion(self);
        string required = ReleaseVersion(own);
        Assembly loaded;

        try
        {
            loaded = loadShell();
        }
        catch (FileNotFoundException e)
        {
            throw new InvalidOperationException(WolverineText.ShellNotDeployed(required, required), e);
        }

        string? loadedVersion = InformationalVersion(loaded);
        bool bothRelease = IsReleaseBuild(self) && IsReleaseBuild(loaded);

        if (SameBuild(own, loadedVersion, bothRelease))
        {
            return;
        }

        // The commits were compared: name them, since the release version may well be the same on both sides.
        bool commits = bothRelease && HasBuildMetadata(own) && HasBuildMetadata(loadedVersion);
        string shownRequired = commits ? own! : required;
        string shownFound = commits ? loadedVersion! : ReleaseVersion(loadedVersion);

        throw new InvalidOperationException(WolverineText.ShellVersionMismatch(shownRequired, shownRequired, shownFound, required));
    }

    /// <summary>The floor this assembly was built with.</summary>
    /// <param name="assembly">This assembly.</param>
    /// <exception cref="InvalidOperationException">The build wrote no floor: a defect of this package, not of the host.</exception>
    internal static Version Floor(Assembly assembly)
    {
        string? value = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(static x => x.Key == FloorMetadataKey)?.Value;

        // Shown outside the interpolation: the source scanners of the convention tests cannot follow a quoted literal inside a hole.
        string shown = value is null ? "missing" : '"' + value + '"';

        return ParseCore(value)
            ?? throw new InvalidOperationException(WolverineText.FloorMissing(FloorMetadataKey, shown));
    }

    /// <summary>Whether two informational versions name the same build (the rule in the remarks).</summary>
    /// <param name="self">This module's informational version.</param>
    /// <param name="other">The other assembly's informational version.</param>
    /// <param name="bothRelease">Whether both assemblies say <c>[AssemblyConfiguration("Release")]</c>, as every pack does.</param>
    internal static bool SameBuild(string? self, string? other, bool bothRelease) =>
        bothRelease && HasBuildMetadata(self) && HasBuildMetadata(other)
            ? string.Equals(self, other, StringComparison.Ordinal)
            : string.Equals(ReleaseVersion(self), ReleaseVersion(other), StringComparison.Ordinal);

    /// <summary>Whether an assembly was built in the Release configuration, as every pack is.</summary>
    /// <param name="assembly">The assembly.</param>
    internal static bool IsReleaseBuild(Assembly assembly) =>
        string.Equals(
            assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
            "Release",
            StringComparison.OrdinalIgnoreCase);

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

    /// <summary>The numeric part of a version string (<c>7.0.0</c> of <c>7.0.0-rc.1+abc</c>), or <see langword="null" /> when there is none.</summary>
    /// <param name="text">The text.</param>
    internal static Version? ParseCore(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        int end = text.AsSpan().IndexOfAny('+', '-');
        string core = end < 0 ? text : text[..end];

        return Version.TryParse(core, out Version? version) ? version : null;
    }

    private static string Show(Version version) =>
        version.Revision >= 0 ? version.ToString() : version.Build >= 0 ? version.ToString(3) : version.ToString(2);

    private static bool HasBuildMetadata(string? informationalVersion) =>
        informationalVersion?.Contains('+', StringComparison.Ordinal) == true;

    /// <summary>Loads the shell by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadShell() => Assembly.Load(new AssemblyName(ShellAssemblyName));

    /// <summary>Loads Wolverine by name, for the same reason and from a method of its own.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadWolverine() => Assembly.Load(new AssemblyName(WolverineAssemblyName));
}
