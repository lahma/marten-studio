using DataStudio.Sqlite.Tests.Sample;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The SQLite sample a scenario drives: the addresses of <see cref="SqliteSampleProcess" /> (the host the Sample/ tests start, from its own build output on real Kestrel, with no
/// Docker), and the log a failing scenario shows.
/// </summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(SqliteSampleProcess process) : SampleSiteBase
{
    /// <summary>The module's own segment under the mount.</summary>
    protected override string Module => "sqlite";

    /// <summary>The sample host.</summary>
    public SqliteSampleProcess Process { get; } = process;

    /// <inheritdoc />
    public override Uri BaseAddress => Process.BaseAddress;

    /// <inheritdoc />
    public override string Log => Process.Log;

    /// <summary>The throwaway folder the sample made, which holds every database file it reads.</summary>
    public string Folder => Process.Folder ?? throw new InvalidOperationException("The sample made no throwaway folder. Log: " + Process.Log);
}
