using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Replication;

using Npgsql;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>How T05 learns that another server may count an index's scans: the order, each answer, and each cautious one.</summary>
public class ScansElsewhereDecisionTests
{
    private static readonly Observed<ServerShape> Primary = Observed<ServerShape>.Answer(new ServerShape(Aurora: false, InRecovery: false));

    private static readonly Observed<ServerShape> Standby = Observed<ServerShape>.Answer(new ServerShape(Aurora: false, InRecovery: true));

    private static readonly Observed<ServerShape> Aurora = Observed<ServerShape>.Answer(new ServerShape(Aurora: true, InRecovery: false));

    private static Observed<int> Count(int count) => Observed<int>.Answer(count);

    [Fact]
    public void A_multi_host_source_wins_over_everything_else()
    {
        UnusedIndexCheck.DecideElsewhere(true, Aurora, Count(3), Count(2)).Should().Be((ScansElsewhere.MultiHostSource, null));
        UnusedIndexCheck.DecideElsewhere(true, Observed<ServerShape>.Refused, default, default).Should().Be((ScansElsewhere.MultiHostSource, null));
    }

    [Fact]
    public void Server_facts_that_could_not_be_read_are_undetermined()
    {
        UnusedIndexCheck.DecideElsewhere(false, Observed<ServerShape>.Refused, default, default).Should().Be((ScansElsewhere.Undetermined, null));
    }

    [Fact]
    public void On_Aurora_the_readers_decide_and_the_replication_connections_are_never_asked()
    {
        UnusedIndexCheck.DecideElsewhere(false, Aurora, Count(2), Count(5)).Should().Be((ScansElsewhere.AuroraReaders, 2L));
        UnusedIndexCheck.DecideElsewhere(false, Aurora, Count(0), Count(5)).Should().Be((ScansElsewhere.None, null), "a writer alone has nothing counting elsewhere");
        UnusedIndexCheck.DecideElsewhere(false, Aurora, Observed<int>.Refused, Count(0)).Should().Be((ScansElsewhere.AuroraReaders, null), "the cautious answer, with no number");
    }

    [Fact]
    public void A_server_in_recovery_is_none()
    {
        UnusedIndexCheck.DecideElsewhere(false, Standby, Count(1), Count(4)).Should().Be((ScansElsewhere.None, null));
    }

    [Fact]
    public void A_primary_is_judged_by_its_replication_connections()
    {
        UnusedIndexCheck.DecideElsewhere(false, Primary, Count(9), Count(3)).Should().Be((ScansElsewhere.StreamingStandbys, 3L));
        UnusedIndexCheck.DecideElsewhere(false, Primary, Count(9), Count(0)).Should().Be((ScansElsewhere.None, null));
        UnusedIndexCheck.DecideElsewhere(false, Primary, default, Observed<int>.Refused).Should().Be((ScansElsewhere.StreamingStandbys, null), "the cautious answer, with no number");
    }

    [Fact]
    public void A_running_base_backup_is_no_standby_and_an_unreadable_connection_still_counts()
    {
        StandbyRow Row(string? state) => new(null, null, null, state, null, null, null, null, null, null);

        UnusedIndexCheck.CountStreams([Row("streaming"), Row("backup"), Row("catchup"), Row(null)]).Should().Be(3);
        UnusedIndexCheck.CountStreams([Row("backup")]).Should().Be(0, "a pg_basebackup's backup connection is not counted (its WAL-streaming connection is, and still makes T05 Info)");
        UnusedIndexCheck.CountStreams([]).Should().Be(0);
    }

    [Theory]
    [InlineData(PostgresErrorCodes.UndefinedTable)]
    [InlineData(PostgresErrorCodes.UndefinedFunction)]
    [InlineData(PostgresErrorCodes.InsufficientPrivilege)]
    [InlineData(PostgresErrorCodes.QueryCanceled)]
    public void A_read_the_role_may_not_make_or_the_server_cut_short_is_cautious_directly_or_as_an_inner_exception(string sqlState)
    {
        PostgresException refused = new("denied", "ERROR", "ERROR", sqlState);

        UnusedIndexCheck.IsCautiousFailure(refused).Should().BeTrue();
        UnusedIndexCheck.IsCautiousFailure(new InvalidOperationException("wrapped", refused)).Should().BeTrue();
    }

    [Fact]
    public void An_unavailable_read_is_cautious_and_anything_else_propagates()
    {
        UnusedIndexCheck.IsCautiousFailure(new HealthCheckUnavailableException("no function schema")).Should().BeTrue();
        UnusedIndexCheck.IsCautiousFailure(new PostgresException("broken", "ERROR", "ERROR", PostgresErrorCodes.SyntaxError)).Should().BeFalse();
        UnusedIndexCheck.IsCautiousFailure(new InvalidOperationException("a bug")).Should().BeFalse();
        UnusedIndexCheck.IsCautiousFailure(new OperationCanceledException()).Should().BeFalse();
    }
}
