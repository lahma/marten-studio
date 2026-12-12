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

    /// <summary>The platform as one short value: <c>self-hosted</c> or the provider's name.</summary>
    internal static string Platform(PostgresPlatform platform) =>
        platform.Kind == PostgresPlatformKind.SelfHosted ? "self-hosted" : platform.Name;

    /// <summary>
    /// What the platform's hint says: for a self-hosted server the platform's own name, which holds the phrase "no provider marker
    /// found"; for a provider the marker that said so, when there is one.
    /// </summary>
    internal static string? PlatformNote(PostgresPlatform platform) =>
        platform.Kind == PostgresPlatformKind.SelfHosted ? platform.Name : platform.Marker;
}
