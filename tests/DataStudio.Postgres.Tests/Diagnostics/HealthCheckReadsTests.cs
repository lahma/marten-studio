using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

namespace DataStudio.Postgres.Tests.Diagnostics;

/// <summary>A check's tier says what it may cost. Where it judges the sessions of the moment, or how the application connects, the page does not call that the catalog.</summary>
public sealed class HealthCheckReadsTests
{
    [Fact]
    public void The_checks_over_the_servers_sessions_say_that_they_read_the_activity() =>
        Reading(HealthCheckAttributeBase.ReadsActivity).Should().Equal("C03", "C04", "C05", "C06", "C12", "C13", "C14", "C15", "T14", "T16");

    [Fact]
    public void The_checks_over_the_connections_settings_say_that_they_read_the_connection() =>
        Reading(HealthCheckAttributeBase.ReadsConnection).Should().Equal("C16", "C17", "C18", "S11", "S12", "S13");

    private static IEnumerable<string> Reading(string word) =>
        HealthRegistry.Discover(typeof(LockWaitCheck).Assembly)
            .Select(static x => HealthCheckRegistry.Describe(x, runtime: null, titleOf: null))
            .Where(x => x.Reads == word)
            .Select(static x => x.Code)
            .Order(StringComparer.Ordinal);
}
