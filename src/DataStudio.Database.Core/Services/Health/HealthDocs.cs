using System.Reflection;

namespace DataStudio.Database.Services.Health;

/// <summary>
/// Where the published description of a health check is for this build: one rule for every module's areas, so that no
/// module sends a host to another release's text.
/// </summary>
internal static class HealthDocs
{
    /// <summary>The project's address, which the build writes into this assembly from the one place it is set.</summary>
    private static readonly string Project = typeof(HealthDocs).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(static x => x.Key == "DataStudioProjectUrl").Value!;

    /// <summary>The docs root of the build <paramref name="type" /> belongs to; an area's file and anchor are appended.</summary>
    /// <param name="type">A type of the assembly whose version names the release.</param>
    public static string RootOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return RootFor(type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    /// <summary>
    /// The docs root for an informational version: its release tag when it names a release (<c>0.4.0+abc</c>),
    /// <c>main</c> for a prerelease (<c>0.4.0-rc.1</c>) or anything that is not a version.
    /// </summary>
    /// <remarks>
    /// Pinned to the release's own tag (<c>blob/v0.4.0</c>), so a host running one release is sent to that release's
    /// description of its checks - a later release may reword, renumber or drop one.
    /// </remarks>
    /// <param name="informationalVersion">The version.</param>
    public static string RootFor(string? informationalVersion)
    {
        string reference = "main";

        if (informationalVersion is { Length: > 0 })
        {
            string core = informationalVersion.Split('+')[0].Trim();

            if (!core.Contains('-', StringComparison.Ordinal) && Version.TryParse(core, out Version? version) && version.Build >= 0)
            {
                reference = "v" + version.ToString(3);
            }
        }

        return Project + "/blob/" + reference + "/docs/health/";
    }
}
