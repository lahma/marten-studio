using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

using Npgsql;

namespace DataStudio.Postgres.Tests.Connection;

/// <summary>
/// Issue #251: C18 tells an unpooled data source (<c>Pooling=false</c>) from a pool. From Npgsql 10 the meter reports the usage of
/// every data source and a ceiling only for a pooling one, so a reading under those instruments with no ceiling is not a pool: it is
/// not identified, not compared, not in the sum, and said apart.
/// </summary>
public sealed class UnpooledDataSourceSiblingsTests
{
    private const string Own = "Host=127.0.0.1;Port=1;Database=orders;Username=app;Timeout=1";

    private static readonly string Identity = ConnectionPoolSiblings.IdentityOf(Own)!;

    private static HealthVerdict Verdict(ConnectionPoolSiblings siblings) =>
        new SiblingPoolsCheck().Evaluate(ConnectionCheckFacts.Facts("Host=db.example", siblings: siblings), HealthEvaluation.At(ConnectionCheckFacts.At));

    /// <summary>A reading under Npgsql 10's instruments, which publish the usage of every data source and a ceiling only for a pooling one.</summary>
    private static NpgsqlPoolReading Ten(string name, int idle, int used, int? max, int reporters = 1, bool disagree = false) =>
        new(name, idle, used, max, reporters, disagree) { Instruments = NpgsqlPoolInstruments.FromNpgsql10 };

    /// <summary>The host of the issue: four identified pools, and one unpooled data source under an Application Name reporting used 2.</summary>
    private static NpgsqlPoolReading[] IssueHost() =>
    [
        Ten("web/sql", 1, 1, 100),
        Ten("web/orm", 0, 0, 100),
        Ten("worker", 0, 0, 100),
        Ten(Own, 0, 0, 100),
        Ten("web/startup", 0, 2, null),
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
            Ten(Own, 0, 1, 100),
            Ten(Own, 0, 1, 100),
            Ten("Host=elsewhere;Database=other;Username=x", 0, 1, null),
            Ten("Application Name=startup", 0, 1, null, reporters: 2),
            Ten("a name only a data source could identify", 0, 3, null),
            Ten("Database=nohost;Username=x", 4, 0, null),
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
        NpgsqlPoolReading[] readings = [Ten(Own, 0, 1, 100, reporters: 2), Ten("other", 0, 0, 100)];

        ConnectionPoolSiblings.Count(Identity, readings).Should().Be(new ConnectionPoolSiblings(2, 200, 1));
    }

    [Fact]
    public void Under_the_older_instruments_a_reading_without_a_ceiling_is_a_pool_without_one_beside_any_reading()
    {
        // Npgsql 8 and 9 read no unpooled data source: a reading without a ceiling is a pool whose ceiling was not read in its pass.
        NpgsqlPoolReading[] readings = [new(Own, 0, 1, null), new("web/startup", 0, 2, null)];

        ConnectionPoolSiblings.NamedPools(readings).Should().BeEquivalentTo("web/startup");
        ConnectionPoolSiblings.Count(Identity, readings).Should().Be(new ConnectionPoolSiblings(1, null, 1, PoolsWithoutCeiling: 1));

        NpgsqlPoolReading[] mixed = [new(Own, 0, 1, 100), new(Own, 0, 1, null), Ten("elsewhere", 0, 1, null)];

        ConnectionPoolSiblings.Count(Identity, mixed).Should().Be(
            new ConnectionPoolSiblings(2, 100, 0, PoolsWithoutCeiling: 1, Unpooled: 1, UnpooledConnections: 1),
            "decided reading by reading: the older reading is a pool without a ceiling, the Npgsql 10 one is unpooled");
    }

    [Fact]
    public void A_host_whose_every_data_source_is_unpooled_on_npgsql_10_has_no_pool_and_is_quiet()
    {
        // Behind a pooler, as C17 advises: Pooling=false everywhere, so no reading has a ceiling, and none is a pool.
        NpgsqlPoolReading[] readings = [Ten(Own, 0, 1, null), Ten("web/sql", 1, 1, null), Ten("worker", 0, 0, null)];

        ConnectionPoolSiblings.NamedPools(readings).Should().BeEmpty();

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(Identity, readings);

        siblings.Should().Be(new ConnectionPoolSiblings(0, null, 0, Unpooled: 3, UnpooledConnections: 3));

        HealthVerdict verdict = Verdict(siblings);

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().EndWith("This process also has 3 data sources with Pooling=false, which are not pools and are not counted; 3 connections are open on them.")
            .And.NotContain("did not report").And.NotContain("could not");
    }

    [Fact]
    public void Reporters_that_disagree_leave_the_connections_unknown_and_the_words_leave_them_out()
    {
        NpgsqlPoolReading[] readings =
        [
            Ten("web/startup", 0, 2, null, reporters: 2, disagree: true),
            Ten("worker", 0, 1, null),
            Ten(Own, 0, 0, 100),
            Ten("web/sql", 0, 0, 100),
        ];

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(Identity, readings, new Dictionary<string, string> { ["web/sql"] = Identity });

        siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0, Unpooled: 3, UnpooledConnections: null), "no number was reported, so none is made up, whatever order the readings come in");

        ConnectionPoolSiblings.Count(Identity, [readings[1], readings[0]]).UnpooledConnections.Should().BeNull();

        Verdict(siblings).Findings.Single().Evidence
            .Should().Contain(x => x.Label == "Unpooled data sources in this process, not counted" && x.Value == "3");

        Verdict(siblings with { Pools = 1 }).Note.Should().EndWith(" This process also has 3 data sources with Pooling=false, which are not pools and are not counted.");
    }

    [Fact]
    public void A_finding_without_an_unpooled_data_source_says_nothing_of_one()
    {
        HealthFinding finding = Verdict(new ConnectionPoolSiblings(3, 300, 0)).Findings.Single();

        finding.Evidence.Should().NotContain(x => x.Label.Contains("Unpooled", StringComparison.Ordinal));
        finding.Caveat.Should().NotContain("Pooling=false");
    }

    [Theory]
    [InlineData(1, 1, "This process also has 1 data source with Pooling=false, which is not a pool and is not counted; 1 connection is open on it.")]
    [InlineData(1, 2, "This process also has 1 data source with Pooling=false, which is not a pool and is not counted; 2 connections are open on it.")]
    [InlineData(2, 0, "This process also has 2 data sources with Pooling=false, which are not pools and are not counted; 0 connections are open on them.")]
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

        NpgsqlPoolReading pooledReading = readings.Should().ContainSingle(x => x.PoolName == pooledName, "a pooling data source reports its ceiling").Subject;

        pooledReading.Max.Should().NotBeNull();

        if (pooledReading.Instruments == NpgsqlPoolInstruments.FromNpgsql10)
        {
            // From Npgsql 10 every data source reports its usage, and only a pooling one a ceiling.
            readings.Should().ContainSingle(x => x.PoolName == unpooledName, "Npgsql 10 reports the usage of an unpooled data source")
                .Which.Max.Should().BeNull("an unpooled data source has no ceiling to report");
        }
        else
        {
            // Npgsql 8 and 9 do not read an unpooled data source at all.
            readings.Should().NotContain(x => x.PoolName == unpooledName);
        }
    }
}
