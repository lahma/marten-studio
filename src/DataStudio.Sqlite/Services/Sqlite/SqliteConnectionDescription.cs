using System.Data.Common;
using System.Globalization;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>One keyword of the application's connection string: what the host set, or that it set nothing and what the default is.</summary>
/// <param name="Keyword">The keyword, as <see cref="SqliteConnectionStringBuilder" /> spells it.</param>
/// <param name="Value">What the host set, as text; <c>set</c> for a password (the page never shows one), <c>withheld</c> for a keyword this module does not know to be harmless, or <c>not set</c>.</param>
/// <param name="IsSet">Whether the host's connection string names the keyword.</param>
/// <param name="Default">What SQLite's provider does when the keyword is not set.</param>
internal sealed record SqliteKeywordRow(string Keyword, string Value, bool IsSet, string Default);

/// <summary>One parameter of a <c>file:</c> URI <c>Data Source</c>.</summary>
/// <param name="Name">The parameter's name.</param>
/// <param name="Value">Its value when SQLite documents it, or <see langword="null" /> for a parameter that is withheld: an encryption extension's <c>key</c>, <c>hexkey</c> or <c>textkey</c> can carry a secret.</param>
internal sealed record SqliteUriParameter(string Name, string? Value);

/// <summary>What the Connection page says of the application's own connection string: settings one by one, never the string.</summary>
/// <param name="Path">The file as the host named it (without a <c>file:</c> URI's scheme and parameters), or the name of a memory database.</param>
/// <param name="IsUri">Whether <c>Data Source</c> is a <c>file:</c> URI.</param>
/// <param name="InMemory">Whether the host named a memory database.</param>
/// <param name="SharedMemory">Whether that memory database is the shared-cache one the studio reads through the application's shared cache.</param>
/// <param name="Mode">The <c>Mode</c> keyword as the host wrote it, or its default.</param>
/// <param name="Keywords">Every keyword the provider knows, in the provider's order.</param>
/// <param name="UriParameters">The parameters of a URI <c>Data Source</c>, in the order the host wrote them; empty for a plain path.</param>
internal sealed record SqliteConnectionDescription(
    string Path,
    bool IsUri,
    bool InMemory,
    bool SharedMemory,
    string Mode,
    IReadOnlyList<SqliteKeywordRow> Keywords,
    IReadOnlyList<SqliteUriParameter> UriParameters)
{
    /// <summary>The URI parameters whose values SQLite documents, shown as they are; every other parameter is listed by name and its value withheld.</summary>
    private static readonly string[] DocumentedParameters = ["vfs", "mode", "cache", "psow", "nolock", "immutable", "modeof"];

    /// <summary>
    /// The keywords whose values are shown, each known to carry no secret (D33 by allowlist: the connection string is never shown, and a keyword this module has not judged is listed by
    /// name and its value withheld, as a URI's undocumented parameters are). <c>SqliteConnectionStringBuilderKeywordsTests</c> pins the provider's own list, so a provider that adds a
    /// keyword fails a test and gets a reviewed decision.
    /// </summary>
    /// <remarks>
    /// <c>Data Source</c> is a path (shown without a URI's query, whose parameters follow the rule above); <c>Mode</c> and <c>Cache</c> are enums; <c>Foreign Keys</c>,
    /// <c>Recursive Triggers</c> and <c>Pooling</c> are booleans; <c>Default Timeout</c> is a number of seconds; <c>Vfs</c> is the name of a VFS module. <c>Password</c> is not here: it is shown
    /// only as set or not set.
    /// </remarks>
    internal static IReadOnlyList<string> ShownKeywords { get; } = ["Data Source", "Mode", "Cache", "Foreign Keys", "Recursive Triggers", "Default Timeout", "Pooling", "Vfs"];

    /// <summary>
    /// Describes <paramref name="settings" />, the host's connection string parsed. Enumerates the provider's own keywords, so a keyword a later provider adds is listed without a change
    /// here - by name, its value withheld until <see cref="ShownKeywords" /> says it is harmless.
    /// </summary>
    /// <param name="settings">The parsed connection string.</param>
    public static SqliteConnectionDescription Describe(SqliteConnectionStringBuilder settings) => Describe(settings, ShownKeywords);

    /// <summary><see cref="Describe(SqliteConnectionStringBuilder)" /> with the keywords whose values are shown named by the caller: what a test uses to stand for a keyword a later provider adds.</summary>
    /// <param name="settings">The parsed connection string.</param>
    /// <param name="shownKeywords">The keywords whose values are shown, each known to carry no secret.</param>
    internal static SqliteConnectionDescription Describe(SqliteConnectionStringBuilder settings, IReadOnlyList<string> shownKeywords)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(shownKeywords);

        string source = settings.DataSource ?? string.Empty;
        bool uri = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        string query = string.Empty;
        string path = source;

        if (uri)
        {
            path = source["file:".Length..];
            int mark = path.IndexOf('?', StringComparison.Ordinal);

            if (mark >= 0)
            {
                query = path[(mark + 1)..];
                path = path[..mark];
            }
        }

        List<SqliteUriParameter> parameters = ParseParameters(query);

        bool memory = settings.Mode == SqliteOpenMode.Memory
            || string.Equals(source, ":memory:", StringComparison.OrdinalIgnoreCase)
            || (uri && (parameters.Any(static x => IsPair(x, "mode", "memory")) || path.StartsWith(":memory:", StringComparison.OrdinalIgnoreCase)));
        bool shared = settings.Cache == SqliteCacheMode.Shared || (uri && parameters.Any(static x => IsPair(x, "cache", "shared")));

        // The set keywords are the ones the builder's own connection string names: read back through a plain builder, whose keys are exactly the stored ones.
        DbConnectionStringBuilder stored = new() { ConnectionString = settings.ConnectionString };
        SqliteConnectionStringBuilder defaults = new();

        List<SqliteKeywordRow> keywords = [];

        foreach (string keyword in settings.Keys.Cast<string>())
        {
            bool isSet = stored.ContainsKey(keyword);
            bool password = string.Equals(keyword, "Password", StringComparison.OrdinalIgnoreCase);
            bool dataSource = string.Equals(keyword, "Data Source", StringComparison.OrdinalIgnoreCase);
            bool shown = shownKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase);

            string value = password
                ? (isSet ? "set" : "not set")
                : !isSet ? "not set" : dataSource ? path : shown ? Display(settings[keyword]) : SqliteWords.Withheld;

            string fallback = password || dataSource ? "not set" : shown ? Display(defaults[keyword]) : SqliteWords.Withheld;
            keywords.Add(new SqliteKeywordRow(keyword, value, isSet, fallback));
        }

        string mode = stored.ContainsKey("Mode") ? settings.Mode.ToString() : SqliteOpenMode.ReadWriteCreate.ToString();

        return new SqliteConnectionDescription(path, uri, memory, memory && shared, mode, keywords, parameters);
    }

    private static List<SqliteUriParameter> ParseParameters(string query)
    {
        List<SqliteUriParameter> parameters = [];

        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            string name = Unescape(equals >= 0 ? pair[..equals] : pair);
            string value = equals >= 0 ? Unescape(pair[(equals + 1)..]) : string.Empty;

            bool documented = DocumentedParameters.Contains(name, StringComparer.OrdinalIgnoreCase);
            parameters.Add(new SqliteUriParameter(name, documented ? value : null));
        }

        return parameters;
    }

    private static bool IsPair(SqliteUriParameter parameter, string name, string value) =>
        string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(parameter.Value, value, StringComparison.OrdinalIgnoreCase);

    private static string Unescape(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text);
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    private static string Display(object? value) => value switch
    {
        null => "not set",
        string { Length: 0 } => "(empty)",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>One notice the Connection page draws above its sections.</summary>
/// <param name="Id">A stable id, for the page's markup and its tests.</param>
/// <param name="Text">The sentence.</param>
internal sealed record SqliteNotice(string Id, string Text);

/// <summary>The notices of the Connection page, as one pure function of what the page knows.</summary>
internal static class SqliteConnectionNotices
{
    /// <summary>The id of the notice about a library older than 3.50.2.</summary>
    internal const string OldLibraryId = "old-library";

    /// <summary>The id of the notice about a shared-cache memory database.</summary>
    internal const string SharedMemoryId = "shared-memory";

    /// <summary>The notices for a database whose library says <paramref name="sqliteVersion" /> (or <see langword="null" /> when it could not be read) and that is, or is not, a shared memory database.</summary>
    /// <param name="sqliteVersion">What <c>sqlite_version()</c> answered, or <see langword="null" />.</param>
    /// <param name="sharedMemory">Whether the database is a shared-cache memory database.</param>
    /// <param name="queryTimeout">The module's <c>QueryTimeout</c>, as seconds' text.</param>
    public static IReadOnlyList<SqliteNotice> For(string? sqliteVersion, bool sharedMemory, string queryTimeout)
    {
        List<SqliteNotice> notices = [];

        if (sqliteVersion is not null && SqliteLibrary.IsBelowCve20256965Fix(sqliteVersion))
        {
            notices.Add(new SqliteNotice(OldLibraryId, SqliteWords.OldLibraryNotice(sqliteVersion)));
        }

        if (sharedMemory)
        {
            notices.Add(new SqliteNotice(SharedMemoryId, SqliteWords.SharedMemoryNotice(queryTimeout)));
        }

        return notices;
    }
}
