using DataStudio.Marten.Internal.Sql;

using Npgsql;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>
/// The liveness column of the projections screen's own read: <c>last_updated</c> is read whatever
/// <c>EnableExtendedProgressionTracking</c> says, when the table has it, beside the server's own read time - so "last progress
/// 12 s ago" is server time minus server time.
/// </summary>
public class ProjectionProgressLivenessColumnsTests
{
    private static readonly string[] Migrated =
    [
        "name", "last_seq_id", "last_updated", "heartbeat", "agent_status", "warning_behind_threshold", "critical_behind_threshold",
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Last_updated_is_read_whatever_the_flag_says_and_a_rows_own_thresholds_never(bool extended)
    {
        using NpgsqlCommand command = ProjectionProgressQueries.BuildProgressionRows("studio_events", Migrated, extended);

        command.CommandText.Should().StartWith("select \"name\", \"last_seq_id\", transaction_timestamp() as \"read_at\", \"last_updated\"");
        command.CommandText.Should().NotContain("behind_threshold");

        ProjectionProgressQueries.SelectedColumns(Migrated, extended).Should().StartWith("last_updated");
    }

    [Fact]
    public void A_table_without_it_reads_none_and_still_carries_the_read_time()
    {
        using NpgsqlCommand command = ProjectionProgressQueries.BuildProgressionRows("studio_events", ["name", "last_seq_id"], false);

        command.CommandText.Should().StartWith("select \"name\", \"last_seq_id\", transaction_timestamp() as \"read_at\"\n");
        ProjectionProgressQueries.SelectedColumns(["name", "last_seq_id"], false).Should().BeEmpty();
    }
}
