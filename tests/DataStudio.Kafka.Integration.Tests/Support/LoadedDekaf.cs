using System.Reflection;

using DataStudio.Kafka.Dekaf;

namespace DataStudio.Kafka.Integration.Tests.Support;

/// <summary>The Dekaf the live suite runs on (the floor, or <c>--dekaf-version latest</c>), read the way the driver's own guard reads it: from the assembly's informational version, which is the release; the assembly version is not.</summary>
internal static class LoadedDekaf
{
    /// <summary>The release of the loaded Dekaf.</summary>
    public static Version Release { get; } =
        DekafClientGuard.ReleaseVersion(typeof(global::Dekaf.Admin.IAdminClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? throw new InvalidOperationException("The loaded Dekaf has no release version.");

    /// <summary>Whether the loaded Dekaf is the given release or a later one.</summary>
    /// <param name="major">The major version.</param>
    /// <param name="minor">The minor version.</param>
    /// <param name="patch">The patch version.</param>
    public static bool IsAtLeast(int major, int minor, int patch) => Release >= new Version(major, minor, patch);
}
