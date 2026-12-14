using DataStudio.Postgres.Services.Health;

namespace DataStudio.Postgres.Components.Shared;

/// <summary>
/// What the Server and Replication pages' fact lines say of a server: short values, because a fact never wraps and the long form
/// ("17.6 (Debian 17.6-1.pgdg13+1)", "self-hosted (no provider marker found)") would be cut at a phone's width.
/// </summary>
internal static class ServerFactText
{
    /// <summary>The version number alone ("17.6"): <c>server_version</c> up to its first space; the full string is the fact's title.</summary>
    internal static string VersionNumber(string? version) =>
        string.IsNullOrWhiteSpace(version) ? "not read" : version.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];

    /// <summary>
    /// The platform as one short value, short enough for a fact that never wraps in a phone's column: <c>self-hosted</c> or the provider's
    /// short name. The full name is <see cref="PlatformNote" />.
    /// </summary>
    internal static string Platform(PostgresPlatform platform) => platform.Kind switch
    {
        PostgresPlatformKind.AmazonRds => "RDS",
        PostgresPlatformKind.AmazonAurora => "Aurora",
        PostgresPlatformKind.Azure => "Azure",
        PostgresPlatformKind.CloudSql => "Cloud SQL",
        PostgresPlatformKind.Neon => "Neon",
        PostgresPlatformKind.Supabase => "Supabase",
        _ => "self-hosted",
    };

    /// <summary>
    /// What the platform's hint says: for a self-hosted server the platform's own name, which holds the phrase "no provider marker found"; for a
    /// provider its full name, and the marker that said so in brackets when there is one.
    /// </summary>
    internal static string PlatformNote(PostgresPlatform platform) =>
        platform.Kind == PostgresPlatformKind.SelfHosted || string.IsNullOrEmpty(platform.Marker)
            ? platform.Name
            : platform.Name + " (" + platform.Marker + ")";
}
