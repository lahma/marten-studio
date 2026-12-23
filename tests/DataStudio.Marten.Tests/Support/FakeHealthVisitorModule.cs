namespace DataStudio.Marten.Tests.Support;

/// <summary>A module's half of the health surface for a test that builds a shared service by hand: its names, and nothing read.</summary>
internal sealed class FakeHealthVisitorModule : IHealthVisitorModule
{
    public string LogCategory => "DataStudio.Tests.Health";

    public string BadgeLogCategory => "DataStudio.Tests.Badges";

    public string DatabaseGateReason => "your account to pass the test policy";
}
