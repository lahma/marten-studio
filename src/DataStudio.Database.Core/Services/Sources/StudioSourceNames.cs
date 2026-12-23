using System.Text.RegularExpressions;

namespace DataStudio.Database.Services.Sources;

/// <summary>The rules a source's key and a host-listed database's name are held to.</summary>
internal static partial class StudioSourceNames
{
    /// <summary>The key of the application's own unkeyed data source, reserved for it.</summary>
    public const string Default = "default";

    /// <summary>
    /// A source key: a letter or digit, then up to 63 letters, digits, dots, underscores or hyphens - what a URL carries
    /// in <c>?store=</c> without escaping, and never a <c>|</c> (a cache key's separator) or a <c>/</c>.
    /// </summary>
    public static bool IsValidKey(string? name) => name is not null && KeyPattern().IsMatch(name);

    /// <summary>A host-listed database's name: as a key, up to 128 characters.</summary>
    public static bool IsValidDatabaseName(string? name) => name is not null && DatabaseNamePattern().IsMatch(name);

    // \A and \z rather than ^ and $: .NET's $ also matches before a final line feed, so "tenant_a\n" would pass as a name
    // of its own - and reach the resource a policy is asked about, the URL, the audit log and the logs.
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseNamePattern();
}
