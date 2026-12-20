using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

using Npgsql;

namespace DataStudio.Postgres.Tests.Connection;

/// <summary>
/// Issue #251: C18 tells an unpooled data source (<c>Pooling=false</c>) from a pool. Npgsql's meter reports the usage of every data
/// source and a ceiling only for a pooling one, so a reading with no ceiling, in a pass where others have one, is not a pool: it is
/// not identified, not compared, not in the sum, and said apart.
/// </summary>
public sealed class UnpooledDataSourceSiblingsTests
{
    private const string Own = "Host=127.0.0.1;Port=1;Database=orders;Username=app;Timeout=1";

    private static readonly string Identity = ConnectionPoolSiblings.IdentityOf(Own)!;

    private static HealthVerdict Verdict(ConnectionPoolSiblings siblings) =>
        new SiblingPoolsCheck().Evaluate(ConnectionCheckFacts.Facts("Host=db.example", siblings: siblings), HealthEvaluation.At(ConnectionCheckFacts.At));

    /// <summary>The host of the issue: four identified pools, and one unpooled data source under an Application Name reporting used 2.</summary>
    private static NpgsqlPoolReading[] IssueHost() =>
    [
        new("web/sql", 1, 1, 100),
        new("web/orm", 0, 0, 100),
        new("worker", 0, 0, 100),
        new(Own, 0, 0, 100),
        new("web/startup", 0, 2, null),
    ];

    private static Dictionary<string, string> IssueHostNames() => new()
    {
        ["web/sql"] = Identity,
        ["web/orm"] = Identity,
        ["worker"] = Identity,
    };

    [Fact]
    public void An_unpooled_data_source_under_an_application_name_is_not_a_named_pool_to_identify()
    {
        ConnectionPoolSiblings.NamedPools(IssueHost()).Should().BeEquivalentTo("web/sql", "web/orm", "worker");
    }

    [Fact]
    public void The_host_of_the_issue_has_four_pools_and_one_unpooled_data_source()
    {
        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(Identity, IssueHost(), IssueHostNames());

        siblings.Should().Be(new ConnectionPoolSiblings(4, 400, 0, Unpooled: 1, UnpooledConnections: 2));

        HealthFinding finding = Verdict(siblings).Findings.Single();

        finding.Title.Should().Be("4 Npgsql pools in this process connect to this database as the same login");
        finding.Evidence.Should().Contain(x => x.Label == "Maximum Pool Size, added up" && x.Value == "400 connections at most from 4 pools");
        finding.Evidence.Should().Contain(x => x.Label == "Unpooled data sources in this process, not counted" && x.Value == "1, 2 connections open now");
        finding.Evidence.Should().NotContain(x => x.Label == "Named pools not identified");
        finding.Caveat.Should().Contain("A data source with Pooling=false reports its connections to Npgsql's meter but no ceiling, and is not a pool, so it is counted apart and is not in the sum");
        (finding.Title + finding.WhyItMatters + finding.Caveat + string.Join(' ', finding.Evidence.Select(x => x.Value)))
            .Should().NotContain("could not be identified").And.NotContain("did not report");
    }

    [Fact]
    public void An_unpooled_data_source_is_left_out_of_every_count_wherever_it_is_named_and_connects()
    {
        NpgsqlPoolReading[] readings =
        [
            new(Own, 0, 1, 100),
            new(Own, 0, 1, 100),
            new("Host=elsewhere;Database=other;Username=x", 0, 1, null),
            new("Application Name=startup", 0, 1, null, Reporters: 2),
            new("a name only a data source could identify", 0, 3, null),
            new("Database=nohost;Username=x", 4, 0, null),
        ];

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(Identity, readings);

        siblings.Should().Be(
            new ConnectionPoolSiblings(2, 200, 0, Unpooled: 5, UnpooledConnections: 1 + 2 + 3 + 4),
            "no unparsed, no host-less, no pool without a ceiling, and a name with two reporters is two data sources");
    }

    [Fact]
    public void A_pooled_and_an_unpooled_data_source_under_one_name_are_a_pool()
    {
        // Two data sources reported under one name and one of them a ceiling: they cannot be told apart, and a name with a ceiling is a pool.
        NpgsqlPoolReading[] readings = [new(Own, 0, 1, 100, Reporters: 2), new("other", 0, 0, 100)];

        ConnectionPoolSiblings.Count(Identity, readings).Should().Be(new ConnectionPoolSiblings(2, 200, 1));
    }

    [Fact]
    public void Where_no_reading_has_a_ceiling_nothing_is_unpooled_and_nothing_changes()
    {
        NpgsqlPoolReading[] readings = [new(Own, 0, 1, null), new("web/startup", 0, 2, null)];

        ConnectionPoolSiblings.NamedPools(readings).Should().BeEquivalentTo("web/startup");
        ConnectionPoolSiblings.Count(Identity, readings).Should().Be(new ConnectionPoolSiblings(1, null, 1, PoolsWithoutCeiling: 1));
    }

    [Fact]
    public void A_finding_without_an_unpooled_data_source_says_nothing_of_one()
    {
        HealthFinding finding = Verdict(new ConnectionPoolSiblings(3, 300, 0)).Findings.Single();

        finding.Evidence.Should().NotContain(x => x.Label.Contains("Unpooled", StringComparison.Ordinal));
        finding.Caveat.Should().NotContain("Pooling=false");
    }

    [Theory]
    [InlineData(1, 1, "This process also has 1 data source with Pooling=false and 1 connection open on it, which is not a pool and is not counted.")]
    [InlineData(2, 0, "This process also has 2 data sources with Pooling=false and 0 connections open on them, which are not pools and are not counted.")]
    public void A_quiet_note_closes_with_the_unpooled_data_sources(int unpooled, int connections, string sentence)
    {
        foreach (ConnectionPoolSiblings siblings in new[]
        {
            new ConnectionPoolSiblings(1, 100, 0, Unpooled: unpooled, UnpooledConnections: connections),
            new ConnectionPoolSiblings(0, null, 2, Unpooled: unpooled, UnpooledConnections: connections),
        })
        {
            HealthVerdict verdict = Verdict(siblings);

            verdict.Findings.Should().BeEmpty();
            verdict.Note.Should().EndWith(". " + sentence);
        }
    }

    [Fact]
    public void A_quiet_note_without_an_unpooled_data_source_is_what_it_was()
    {
        Verdict(new ConnectionPoolSiblings(1, 100, 0)).Note.Should().Be("Only one Npgsql pool in this process connects to this database as this login.");
    }

    /// <summary>
    /// The premise, read from the real Npgsql in the process: a pooling data source reports a ceiling, and a data source with
    /// <c>Pooling=false</c> never does (Npgsql 11 reports its usage; the older ones nothing). No connection is opened.
    /// </summary>
    [Fact]
    public void The_loaded_npgsql_never_reports_a_ceiling_for_an_unpooled_data_source()
    {
        using NpgsqlDataSource pooled = new NpgsqlDataSourceBuilder("Host=127.0.0.1;Port=1;Database=unpooled-test;Username=pooled;Application Name=ds-251-pooled").Build();
        using NpgsqlDataSource unpooled = new NpgsqlDataSourceBuilder("Host=127.0.0.1;Port=1;Database=unpooled-test;Username=unpooled;Pooling=false;Application Name=ds-251-unpooled").Build();
        string pooledName = NamedPoolIdentities.NameOf(pooled)!;
        string unpooledName = NamedPoolIdentities.NameOf(unpooled)!;

        using SessionPoolObserver observer = new();
        using SessionPoolLease lease = observer.Lease();
        IReadOnlyList<NpgsqlPoolReading> readings = lease.Read();

        readings.Should().Contain(x => x.PoolName == pooledName && x.Max != null, "a pooling data source reports its ceiling");
        readings.Where(x => x.PoolName == unpooledName).Should().OnlyContain(x => x.Max == null, "an unpooled data source has no ceiling to report");
    }
}
