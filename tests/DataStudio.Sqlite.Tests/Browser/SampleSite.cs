using DataStudio.Sqlite.Tests.Sample;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>The SQLite sample a scenario drives: <see cref="SqliteSample" />'s host, which the Sample/ tests start too, and its one module.</summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(SampleProcess process) : SampleSiteBase(process)
{
    /// <summary>The module's own segment under the mount.</summary>
    protected override string Module => "sqlite";

    /// <summary>The throwaway folder the sample made, which holds every database file it reads.</summary>
    public string Folder => Process.Folder ?? throw new InvalidOperationException("The sample made no throwaway folder. Log: " + Process.Log);
}
