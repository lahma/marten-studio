using DataStudio.Fisher.Tests.Sample;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>The Fisher sample a scenario drives: <see cref="FisherSample" />'s host, which the Sample/ tests start too, and its two modules.</summary>
/// <param name="process">The running sample host.</param>
/// <param name="folder">The folder its stores are in when the host was configured with one (the sample then makes none and its banner names none), or <see langword="null" /> for the throwaway folder it made.</param>
internal sealed class SampleSite(SampleProcess process, string? folder = null) : SampleSiteBase(process)
{
    /// <summary>The SQLite module's segment under the mount: the database pages the Fisher module brings.</summary>
    public const string SqliteModule = "sqlite";

    /// <summary>The Fisher module's own segment under the mount: the store kit's pages are served here.</summary>
    protected override string Module => "fisher";

    /// <summary>The folder that holds the stores' files.</summary>
    public string Folder => folder ?? Process.Folder ?? throw new InvalidOperationException("The sample made no throwaway folder. Log: " + Process.Log);

    /// <summary>An absolute URL under the SQLite module: <c>studio/sqlite/</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>database</c> or <c>query</c>; empty for the module's overview.</param>
    public string SqliteUrl(string relative = "") => Under(SqliteModule, relative);
}
