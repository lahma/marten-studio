using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// Refuses to start the Dekaf driver on a Dekaf it was not built for, with one sentence that names the version found and the range accepted (#109 2), as <c>ConfluentClientGuard</c> does for Confluent.Kafka.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The driver runs on the Dekaf the host already loads (a Wolverine 7 host's own), so NuGet's floor does not reach it: a host can take an older Dekaf through a lower pin, and a Dekaf 2 is another
/// client under the same package id. Either would start and fail at an arbitrary call with a <see cref="MissingMethodException" />, a <see cref="MissingMemberException" /> or a changed answer.
/// </para>
/// <para>
/// <b>What it reads.</b> The loaded Dekaf assembly's informational version (its assembly version is always 1.0.0.0, so it says nothing), with no connection and no Dekaf type named: the method loads the assembly by name, because
/// a Dekaf that lacks the members this driver uses cannot be asked to describe itself. The floor is the build's own: <c>DataStudioDekafFloor</c> of <c>Directory.Packages.props</c>, written into this assembly's
/// <see cref="AssemblyMetadataAttribute" /> by the project file, never a literal in this file (<c>DekafClientGuardTests</c> holds that the two agree). A Dekaf that is not loaded at all is not this guard's business.
/// </para>
/// <para>
/// <b>Which versions.</b> From the floor up to, not including, the next major: the driver is built and tested against Dekaf 1.x, and a newer minor is one the host chose. A pre-release of a version counts as that version.
/// </para>
/// </remarks>
internal static class DekafClientGuard
{
    /// <summary>The Dekaf assembly's name: a string, never a type, for the reason in the remarks.</summary>
    internal const string DekafAssemblyName = "Dekaf";

    /// <summary>The key of the assembly metadata the build writes the floor under.</summary>
    internal const string FloorMetadataKey = "DataStudioDekafFloor";

    /// <summary>The only Dekaf major this build supports.</summary>
    internal const int SupportedMajor = 1;

    /// <summary>Throws when the Dekaf this process loads is below the driver's floor or is not of major 1.</summary>
    /// <exception cref="InvalidOperationException">The Dekaf is below the floor, or another major.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Ensure()
    {
        Assembly dekaf;

        try
        {
            dekaf = LoadDekaf();
        }
        catch (FileNotFoundException)
        {
            return;
        }

        Assembly self = typeof(DekafClientGuard).Assembly;
        Ensure(ReleaseVersion(dekaf.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion), Floor(self), OwnVersion(self));
    }

    /// <summary>The check with the loaded version, the build's floor and the driver's own version supplied - the seam the tests use.</summary>
    /// <param name="loaded">The loaded Dekaf's version; <see langword="null" /> when it cannot be read, which passes.</param>
    /// <param name="floor">The lowest Dekaf this build supports.</param>
    /// <param name="ownVersion">The driver's own release version, as the message names it.</param>
    /// <exception cref="InvalidOperationException">The Dekaf is below the floor, or another major.</exception>
    internal static void Ensure(Version? loaded, Version floor, string ownVersion)
    {
        ArgumentNullException.ThrowIfNull(floor);

        if (loaded is null || (loaded >= floor && loaded.Major == SupportedMajor))
        {
            return;
        }

        throw new InvalidOperationException(Refusal(loaded, floor, ownVersion));
    }

    /// <summary>The sentence the refusal says: the version found and the range accepted.</summary>
    /// <param name="loaded">The loaded Dekaf version.</param>
    /// <param name="floor">The build's floor.</param>
    /// <param name="ownVersion">The driver's own release version.</param>
    internal static string Refusal(Version loaded, Version floor, string ownVersion) =>
        $"Data Studio {ownVersion} reads Kafka with Dekaf {Show(floor)} up to, but not including, {SupportedMajor + 1}.0.0, and this application uses Dekaf {Show(loaded)}. " +
        $"Use a Dekaf {Show(floor)} or later of major version {SupportedMajor} for this Data Studio.";

    /// <summary>The floor this assembly was built with.</summary>
    /// <param name="assembly">This assembly.</param>
    /// <exception cref="InvalidOperationException">The build wrote no floor: a defect of this package, not of the host.</exception>
    internal static Version Floor(Assembly assembly)
    {
        string? value = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(static x => x.Key == FloorMetadataKey)?.Value;

        // Shown outside the interpolation: the source scanners of the convention tests cannot follow a quoted literal inside a hole.
        string shown = value is null ? "missing" : '"' + value + '"';

        return ParseCore(value)
            ?? throw new InvalidOperationException($"DataStudio.Kafka.Dekaf was built without its Dekaf floor ({FloorMetadataKey} is {shown}); this is a defect of the package.");
    }

    /// <summary>The numeric part of a version string (<c>1.25.0</c> of <c>1.25.0-rc.1+abc</c>), or <see langword="null" /> when there is none.</summary>
    /// <param name="text">The text.</param>
    internal static Version? ReleaseVersion(string? text) => ParseCore(text);

    private static Version? ParseCore(string? text)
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
        string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");

    /// <summary>The part of this assembly's informational version before the <c>+</c> build metadata, or its assembly version without one.</summary>
    private static string OwnVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString();

        if (string.IsNullOrWhiteSpace(version))
        {
            return "?";
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);

        return plus < 0 ? version : version[..plus];
    }

    /// <summary>Loads Dekaf by name - the one place its name meets the loader.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly LoadDekaf() => Assembly.Load(new AssemblyName(DekafAssemblyName));
}
