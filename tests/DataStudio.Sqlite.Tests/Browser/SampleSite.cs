using DataStudio.Sqlite.Tests.Sample;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The SQLite sample a scenario drives: the addresses of <see cref="SqliteSampleProcess" /> (the host the Sample/ tests start, from its own build output on real Kestrel, with no
/// Docker), and the log a failing scenario shows.
/// </summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(SqliteSampleProcess process)
{
    /// <summary>Where the sample mounts the studio.</summary>
    public const string StudioPath = "/studio";

    /// <summary>The module's own segment under the mount.</summary>
    public const string Module = "sqlite";

    /// <summary>The sample host.</summary>
    public SqliteSampleProcess Process { get; } = process;

    /// <summary>Where the host is listening, as an absolute URI with a trailing slash.</summary>
    public Uri BaseAddress => Process.BaseAddress;

    /// <summary>The throwaway folder the sample made, which holds every database file it reads.</summary>
    public string Folder => Process.Folder ?? throw new InvalidOperationException("The sample made no throwaway folder. Log: " + Process.Log);

    /// <summary>An absolute URL under this host.</summary>
    /// <param name="relative">A root-relative path, with or without a leading slash.</param>
    public string Url(string relative) => new Uri(BaseAddress, relative.TrimStart('/')).AbsoluteUri;

    /// <summary>An absolute URL under the SQLite module: <c>studio/sqlite/</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>database</c> or <c>query?sql=select%201</c>; empty for the module's overview.</param>
    public string ModuleUrl(string relative = "") =>
        Url(StudioPath + "/" + Module + (relative.Length == 0 ? string.Empty : "/" + relative.TrimStart('/')));

    /// <summary>The tail of the host's log, which is the part a failure is about.</summary>
    /// <param name="lines">How many lines to keep.</param>
    public string LogTail(int lines = 60)
    {
        string[] all = Process.Log.Split('\n');
        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }
}
