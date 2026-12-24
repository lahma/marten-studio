namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>The Firebird sample a scenario drives: <see cref="FirebirdSample" />'s host and its one module.</summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(SampleProcess process) : SampleSiteBase(process)
{
    /// <inheritdoc />
    protected override string Module => "firebird";
}
