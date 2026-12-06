using DataStudio.Fisher.Tests.Sample;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The Fisher sample a scenario drives: the addresses of <see cref="FisherSampleProcess" /> (the host the Sample/ tests start, from its own build output on real Kestrel, with no
/// Docker), and the log a failing scenario shows.
/// </summary>
/// <param name="process">The running sample host.</param>
/// <param name="folder">The folder its stores are in when the host was configured with one (the sample then makes none and its banner names none), or <see langword="null" /> for the throwaway folder it made.</param>
internal sealed class SampleSite(FisherSampleProcess process, string? folder = null)
{
    /// <summary>Where the sample mounts the studio.</summary>
    public const string StudioPath = "/studio";

    /// <summary>The Fisher module's own segment under the mount: the store kit's pages are served here.</summary>
    public const string Module = "fisher";

    /// <summary>The SQLite module's segment under the mount: the database pages the Fisher module brings.</summary>
    public const string SqliteModule = "sqlite";

    /// <summary>The sample host.</summary>
    public FisherSampleProcess Process { get; } = process;

    /// <summary>Where the host is listening, as an absolute URI with a trailing slash.</summary>
    public Uri BaseAddress => Process.BaseAddress;

    /// <summary>The folder that holds the stores' files.</summary>
    public string Folder => folder ?? Process.Folder ?? throw new InvalidOperationException("The sample made no throwaway folder. Log: " + Process.Log);

    /// <summary>An absolute URL under this host.</summary>
    /// <param name="relative">A root-relative path, with or without a leading slash.</param>
    public string Url(string relative) => new Uri(BaseAddress, relative.TrimStart('/')).AbsoluteUri;

    /// <summary>An absolute URL under the Fisher module: <c>studio/fisher/</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>documents/customer</c>; empty for the module's overview.</param>
    public string ModuleUrl(string relative = "") => Under(Module, relative);

    /// <summary>An absolute URL under the SQLite module: <c>studio/sqlite/</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>database</c> or <c>query</c>; empty for the module's overview.</param>
    public string SqliteUrl(string relative = "") => Under(SqliteModule, relative);

    /// <summary>The tail of the host's log, which is the part a failure is about.</summary>
    /// <param name="lines">How many lines to keep.</param>
    public string LogTail(int lines = 60)
    {
        string[] all = Process.Log.Split('\n');
        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }

    private string Under(string module, string relative) =>
        Url(StudioPath + "/" + module + (relative.Length == 0 ? string.Empty : "/" + relative.TrimStart('/')));
}
