
using DataStudio.Postgres.Internal.Sql;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>
/// B, live: from Marten 9.52 a replay from a projection's start begins at its start floor (JasperFx.Events 2.93's
/// <c>DetermineRebuildFloorAsync</c>), so describing one - which the dead letters' rewind dialog reads - reads the floor
/// stored for it in <c>mt_event_projection_floors</c> - with the studio's own SQL, never Marten's seam, which ensures the
/// event storage first - and takes it off the events to replay. Below 9.52 nothing is read and nothing changes.
/// </summary>
public class ProjectionFloorsLiveTests(PostgresFixture postgres)
{
    private const string DailySales = "DailySales";

    private const string FloorsTable = "mt_event_projection_floors";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task A_stored_floor_is_taken_off_the_events_a_replay_reaches()
    {
        await using ProjectionsFixture fixture = await ProjectionsFixture.StartAsync(
            postgres, "projections_floors", withDaemon: false, cancellationToken: Token);

        RebuildScope before = await fixture.UseAsync(service => service.DescribeRebuildAsync(fixture.Scope, DailySales, Token));
        long highWater = before.EventsToReplay;
        highWater.Should().BeGreaterThan(10, "the premise: the seeded events are there to replay, and no floor is stored yet");

        // What SubscribeFromFirstRun or an operator's SetProjectionFloorAsync would store - written here by hand, so the
        // test stands on the table's shape rather than on a member the floor's Marten does not have.
        await StoreFloorAsync(fixture.EventSchema, DailySales, string.Empty, 10);
        await StoreFloorAsync(fixture.EventSchema, "SomeoneElse", string.Empty, 3);

        RebuildScope after = await fixture.UseAsync(service => service.DescribeRebuildAsync(fixture.Scope, DailySales, Token));

        after.EventsToReplay.Should().Be(highWater - 10, "the replay starts after the floor, and another projection's floor is not this one's");
    }

    /// <summary>
    /// A store migrated below 9.52 has no floors table: no floor is taken off, and reading it created nothing - where
    /// Marten's own floor read would have created the table to answer (hard rule 14).
    /// </summary>
    [PostgresFact]
    public async Task A_database_without_the_floors_table_takes_nothing_off_and_describing_a_replay_creates_nothing()
    {
        await using ProjectionsFixture fixture = await ProjectionsFixture.StartAsync(
            postgres, "projections_floors_missing", withDaemon: false, cancellationToken: Token);

        // Dropped before the first description, as on a store migrated below 9.52: the studio's column catalog caches a table's
        // shape once it has read it, and a table that disappears between two reads is not a state a database is in.
        await DropTableAsync(fixture.EventSchema);
        long highWater = await HighWaterMarkAsync(fixture.EventSchema);
        highWater.Should().BeGreaterThan(10, "the premise: the seeded events are there to replay");

        RebuildScope scope = await fixture.UseAsync(service => service.DescribeRebuildAsync(fixture.Scope, DailySales, Token));

        scope.EventsToReplay.Should().Be(highWater, "no table is no floor: every event up to the mark is replayed");
        (await TableExistsAsync(fixture.EventSchema)).Should().BeFalse("a read path creates nothing");
    }

    private async Task StoreFloorAsync(string schema, string projection, string tenant, long floor)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Token);

        await using var command = new NpgsqlCommand(
            "insert into " + SqlIdentifier.Qualify(schema, FloorsTable) + " (name, tenant_id, floor) values (@name, @tenant, @floor)",
            connection);
        command.Parameters.AddWithValue("name", projection);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("floor", floor);

        await command.ExecuteNonQueryAsync(Token);
    }

    private async Task<bool> TableExistsAsync(string schema)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Token);

        await using var command = new NpgsqlCommand(
            "select exists (select 1 from pg_catalog.pg_tables where schemaname = @schema and tablename = @table)",
            connection);
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", FloorsTable);

        return (bool) (await command.ExecuteScalarAsync(Token))!;
    }

    private async Task<long> HighWaterMarkAsync(string schema)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Token);

        // With no daemon there is no HighWaterMark row: the mark a replay runs to is the events sequence's.
        await using var command = new NpgsqlCommand(
            "select case when is_called then last_value else 0 end from " + SqlIdentifier.Qualify(schema, "mt_events_sequence"),
            connection);

        return await command.ExecuteScalarAsync(Token) is long value ? value : 0;
    }

    private async Task DropTableAsync(string schema)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Token);

        await using var command = new NpgsqlCommand("drop table if exists " + SqlIdentifier.Qualify(schema, FloorsTable), connection);
        await command.ExecuteNonQueryAsync(Token);
    }
}
