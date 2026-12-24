using System.Diagnostics;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>The monitoring page's reads against a real server: who holds cleanup back, who sees whom, what grows between two reads, and that reading changes nothing.</summary>
public abstract class ActivityTests(FirebirdServer server)
{
    // Long enough to outlive the test: it is ended from another connection.
    private const string Forever = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";

    private const FbTransactionBehavior ReadCommitted = FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion;

    [FirebirdFact]
    public async Task A_held_snapshot_transaction_is_named_as_the_holder_with_its_age()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "holder");

        await using Held holding = await Held.BeginAsync(probe.Database.Owner, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write | FbTransactionBehavior.Wait);

        for (int i = 0; i < 3; i++)
        {
            await FirebirdServer.ExecuteAsync(probe.Database.Owner, "update t set name = name");
        }

        FirebirdActivitySnapshot snapshot = await UntilAsync(
            probe.Source,
            read => read.Transactions.Any(x => x.Id == holding.Id && x.Age >= TimeSpan.FromSeconds(1)));

        FirebirdActivityTransaction holder = FirebirdActivityAnalysis.Holder(snapshot.Transactions, snapshot.Gap, snapshot.SeesEveryConnection)!;
        holder.Id.Should().Be(holding.Id);
        holder.ConnectionId.Should().Be(holding.ConnectionId);
        holder.ReadOnly.Should().BeFalse();
        holder.Isolation.Should().Be(1);
        holder.Age.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1)).And.BeLessThan(TimeSpan.FromMinutes(1));

        snapshot.Gap.OldestSnapshot.Should().BeLessThanOrEqualTo(holding.Id);
        snapshot.Gap.Waiting.Should().BeGreaterThanOrEqualTo(3);
        snapshot.Connections.Should().Contain(x => x.Id == holding.ConnectionId && x.User == FirebirdServer.Owner);
        snapshot.Connections.Where(x => x.Own).Should().ContainSingle().Which.Studio.Should().BeTrue();
        snapshot.Transactions.Should().NotContain(x => x.ConnectionId == snapshot.Connections.Single(c => c.Own).Id);
    }

    [FirebirdFact]
    public async Task What_a_transaction_of_each_mode_is_said_to_hold_back_is_what_the_server_does()
    {
        const int Rows = 100;
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "modes");
        string owner = probe.Database.Owner;

        // A connection that stays open keeps the database open, and with it the counters.
        await using ProbeDatabase.Victim keptOpen = await probe.OpenVictimAsync();
        await FirebirdServer.ExecuteAsync(owner, "create table gc (id int)");

        // The mode the server says it gave: with its default ReadConsistency = 1, Firebird 4.0 and later make every read committed transaction one of mode 4.
        int recordVersion = probe.Major >= 4 ? 4 : 2;
        int noRecordVersion = probe.Major >= 4 ? 4 : 3;
        const FbTransactionBehavior NoRecordVersion = FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.NoRecVersion;

        (string Name, FbTransactionBehavior Behavior, int Mode)[] modes =
        [
            ("consistency, read-only", FbTransactionBehavior.Consistency | FbTransactionBehavior.Read, 0),
            ("consistency", FbTransactionBehavior.Consistency | FbTransactionBehavior.Write, 0),
            ("snapshot, read-only", FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read, 1),
            ("snapshot", FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write, 1),
            ("read committed, record versions, read-only", ReadCommitted | FbTransactionBehavior.Read, recordVersion),
            ("read committed, record versions", ReadCommitted | FbTransactionBehavior.Write, recordVersion),
            ("read committed, no record version, read-only", NoRecordVersion | FbTransactionBehavior.Read, noRecordVersion),
            ("read committed, no record version", NoRecordVersion | FbTransactionBehavior.Write, noRecordVersion),
        ];

        long removedBefore = 0;

        foreach ((string name, FbTransactionBehavior behavior, int mode) in modes)
        {
            // Alone, and begun while an older transaction runs that commits afterwards: what a transaction waits behind is its own number or that older one.
            foreach (bool olderWriter in (bool[]) [false, true])
            {
                string which = name + (olderWriter ? ", behind an older writer" : ", alone");
                await FirebirdServer.ExecuteAsync(
                    owner,
                    "execute block as declare i int = 0; begin while (i < 100) do begin insert into gc values (:i); i = i + 1; end end");

                await using Held? writer = olderWriter ? await Held.BeginAsync(owner, ReadCommitted | FbTransactionBehavior.Write) : null;
                long deleter = olderWriter ? await DeleteAllAsync(owner) : 0;

                await using (Held held = await Held.BeginAsync(owner, behavior))
                {
                    if (writer is not null)
                    {
                        await writer.CommitAsync();
                    }
                    else
                    {
                        deleter = await DeleteAllAsync(owner);
                    }

                    await FirebirdServer.ScalarAsync(owner, "select count(*) from gc");
                    FirebirdActivitySnapshot snapshot = await ReadAsync(probe.Source);
                    FirebirdActivityTransaction transaction = snapshot.Transactions.Single(x => x.Id == held.Id);

                    // The server's answer: the oldest snapshot has not passed the transaction that deleted, so what it deleted stays.
                    bool serverHolds = snapshot.Gap.OldestSnapshot < deleter;

                    transaction.Isolation.Should().Be(mode, which);
                    (transaction.CanHoldCleanup && transaction.Pin < deleter).Should().Be(serverHolds, which);

                    if (serverHolds)
                    {
                        transaction.Pin.Should().Be(snapshot.Gap.OldestSnapshot, which);
                    }

                    // Firebird 3 does not count the removals reliably.
                    if (probe.Major >= 4 && serverHolds)
                    {
                        await FirebirdServer.ScalarAsync(owner, "select count(*) from gc");
                        (await RemovedAsync(owner) - removedBefore).Should().Be(0, which);
                    }
                }

                // With the holder gone the rows are removed, which shows that the count counts and leaves nothing to the next case.
                if (probe.Major >= 4)
                {
                    removedBefore += Rows;
                    await UntilAsync(async () =>
                    {
                        await FirebirdServer.ScalarAsync(owner, "select count(*) from gc");
                        return await RemovedAsync(owner) >= removedBefore;
                    });
                }
            }
        }
    }

    [FirebirdFact]
    public async Task A_login_without_the_right_sees_only_its_own_connections_and_the_page_is_told()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "restricted");
        FirebirdDatabase restricted = new("probe", probe.Database.Reader, null);

        await using Held other = await Held.BeginAsync(probe.Database.Owner, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write);
        await using Held mine = await Held.BeginAsync(probe.Database.Reader, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read);

        FirebirdActivitySnapshot snapshot = await ReadAsync(restricted);

        snapshot.SeesEveryConnection.Should().BeFalse();
        snapshot.Connections.Should().OnlyContain(x => x.User == FirebirdServer.Reader);
        snapshot.Connections.Should().Contain(x => x.Id == mine.ConnectionId);
        snapshot.Transactions.Select(x => x.Id).Should().Equal(mine.Id);

        foreach (string login in (string[]) [probe.Database.Owner, probe.Database.Sysdba])
        {
            FirebirdActivitySnapshot all = await ReadAsync(new FirebirdDatabase("probe", login, null));

            all.SeesEveryConnection.Should().BeTrue();
            all.Connections.Select(x => x.Id).Should().Contain([other.ConnectionId, mine.ConnectionId]);
            all.Transactions.Select(x => x.Id).Should().Contain([other.Id, mine.Id]);
        }
    }

    [FirebirdFact]
    public async Task A_login_that_sees_only_its_own_is_not_told_that_its_young_transaction_holds_what_an_older_one_holds()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "young");
        FirebirdDatabase restricted = new("probe", probe.Database.Reader, null);

        await using Held older = await Held.BeginAsync(probe.Database.Owner, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write);
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "update t set name = name");
        await using Held young = await Held.BeginAsync(probe.Database.Reader, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read);

        FirebirdActivitySnapshot own = await ReadAsync(restricted);

        own.Transactions.Select(x => x.Id).Should().Equal(young.Id);
        own.Gap.OldestSnapshot.Should().BeLessThan(young.Id);
        FirebirdActivityAnalysis.Holder(own.Transactions, own.Gap, own.SeesEveryConnection).Should().BeNull();

        FirebirdActivitySnapshot all = await ReadAsync(probe.Source);
        FirebirdActivityAnalysis.Holder(all.Transactions, all.Gap, all.SeesEveryConnection)!.Id.Should().Be(older.Id);
    }

    [FirebirdFact]
    public async Task A_login_that_sees_only_its_own_is_told_of_its_transaction_that_is_as_old_as_the_oldest_snapshot()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "oldest");

        await using Held mine = await Held.BeginAsync(probe.Database.Reader, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read);
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "update t set name = name");

        FirebirdActivitySnapshot own = await ReadAsync(new FirebirdDatabase("probe", probe.Database.Reader, null));

        FirebirdActivityAnalysis.Holder(own.Transactions, own.Gap, own.SeesEveryConnection)!.Id.Should().Be(mine.Id);
    }

    [FirebirdFact]
    public async Task An_ordinary_login_may_end_no_connection_not_even_one_of_its_own()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "noend");

        await using Held first = await Held.BeginAsync(probe.Database.Reader, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Read);

        await FluentActions
            .Awaiting(() => FirebirdServer.ExecuteAsync(probe.Database.Reader, FirebirdSessionHandOver.End(first.ConnectionId)))
            .Should().ThrowAsync<FbException>();

        (await ReadAsync(probe.Source)).Connections.Should().Contain(x => x.Id == first.ConnectionId);
    }

    [FirebirdFact]
    public async Task An_idle_database_waits_behind_nothing()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "idle");

        FirebirdActivitySnapshot snapshot = await ReadAsync(probe.Source);

        snapshot.Transactions.Should().BeEmpty();
        snapshot.Gap.Waiting.Should().Be(0);
    }

    [FirebirdFact]
    public async Task The_servers_own_transactions_are_not_listed()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "system");

        // A connection that stays open keeps the database open, and with it the garbage collector.
        await using ProbeDatabase.Victim keptOpen = await probe.OpenVictimAsync();
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "delete from t");
        await FirebirdServer.ScalarAsync(probe.Database.Owner, "select count(*) from t");

        const string Own = "select count(*) from mon$transactions t join mon$attachments a on a.mon$attachment_id = t.mon$attachment_id where a.mon$system_flag <> 0";
        await UntilAsync(async () => Convert.ToInt64(await FirebirdServer.ScalarAsync(probe.Database.Observer, Own), CultureInfo.InvariantCulture) > 0);

        FirebirdActivitySnapshot snapshot = await ReadAsync(probe.Source);

        snapshot.Transactions.Should().OnlyContain(x => snapshot.Connections.Any(c => c.Id == x.ConnectionId));
    }

    [FirebirdFact]
    public async Task The_list_of_connections_says_that_it_is_cut_when_there_are_more_than_it_holds()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "many");
        List<FbConnection> open = [];

        try
        {
            // With the read's own, as many as the list holds.
            await OpenAsync(probe.Database.Owner, FirebirdActivityQueries.Listed - 1, open);

            FirebirdActivitySnapshot full = await ReadAsync(probe.Source);
            full.Connections.Should().HaveCount(FirebirdActivityQueries.Listed);
            full.MoreConnections.Should().BeFalse();

            await OpenAsync(probe.Database.Owner, 1, open);

            FirebirdActivitySnapshot over = await ReadAsync(probe.Source);
            over.Connections.Should().HaveCount(FirebirdActivityQueries.Listed);
            over.MoreConnections.Should().BeTrue();
        }
        finally
        {
            foreach (FbConnection connection in open)
            {
                await connection.DisposeAsync();
            }
        }
    }

    [FirebirdFact]
    public async Task A_login_with_the_monitoring_privilege_is_known_to_see_everyone()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "monitor");

        // RDB$ADMIN on every version, and from 4.0 a role that holds nothing but the system privilege.
        List<string> roles = ["RDB$ADMIN"];
        await FirebirdServer.ExecuteAsync(probe.Database.Sysdba, "grant rdb$admin to user " + FirebirdServer.Reader);

        if (probe.Major >= 4)
        {
            await FirebirdServer.ExecuteAsync(probe.Database.Sysdba, "create role studio_monitor set system privileges to monitor_any_attachment");
            await FirebirdServer.ExecuteAsync(probe.Database.Sysdba, "grant studio_monitor to user " + FirebirdServer.Reader);
            roles.Add("STUDIO_MONITOR");
        }

        await using Held other = await Held.BeginAsync(probe.Database.Owner, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write);

        foreach (string role in roles)
        {
            string withRole = new FbConnectionStringBuilder(probe.Database.Reader) { Role = role }.ConnectionString;
            FirebirdActivitySnapshot snapshot = await ReadAsync(new FirebirdDatabase("probe", withRole, null));

            snapshot.SeesEveryConnection.Should().BeTrue(role);
            snapshot.Connections.Should().Contain(x => x.Id == other.ConnectionId && x.User == FirebirdServer.Owner, role);
        }
    }

    [FirebirdFact]
    public async Task Two_reads_give_what_was_read_in_between_and_reading_changes_nothing()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "growth");

        // A connection that stays open keeps the database open, and with it the counters.
        await using ProbeDatabase.Victim victim = await probe.OpenVictimAsync();
        await FirebirdServer.ScalarAsync(probe.Database.Owner, "select count(*) from t");
        string state = await probe.StateAsync();

        FirebirdActivitySnapshot first = await ReadAsync(probe.Source);
        await FirebirdServer.ScalarAsync(probe.Database.Owner, "select count(*) from t");
        FirebirdActivitySnapshot second = await ReadAsync(probe.Source);

        second.KeptDatabaseWide.Should().BeTrue();
        second.RecordReads.Should().BeGreaterThan(first.RecordReads);
        first.ServerStarted.Should().NotBeNull().And.Be(second.ServerStarted);
        first.Tables.Should().Contain(x => x.Name == "T");
        second.Tables.Should().NotContain(x => x.Name.StartsWith("RDB$", StringComparison.Ordinal) || x.Name.StartsWith("MON$", StringComparison.Ordinal));
        FirebirdActivityAnalysis.Growth(first, second)!["T"].Sequential.Should().BeGreaterThanOrEqualTo(2);

        (await probe.StateAsync()).Should().Be(state);
        (await victim.IsAliveAsync()).Should().BeTrue();
    }

    [FirebirdFact]
    public async Task A_reading_is_not_shown_again_when_the_pages_interval_has_passed()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "tick");
        Clock clock = new();
        FirebirdActivitySnapshots snapshots = new(ProbeDatabase.Reader(), clock);

        FirebirdActivitySnapshot first = await snapshots.GetAsync("probe", probe.Source, TestContext.Current.CancellationToken);

        // A tick comes a little less than an interval after the read it follows began.
        clock.Advance(FirebirdActivitySnapshots.RefreshFloor - TimeSpan.FromMilliseconds(500));
        FirebirdActivitySnapshot next = await snapshots.GetAsync("probe", probe.Source, TestContext.Current.CancellationToken);

        next.ReadAt.Should().BeAfter(first.ReadAt);
    }

    [FirebirdFact]
    public async Task A_running_statement_is_listed_with_its_text_and_its_plan_is_read_while_it_runs()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "running");

        // A client of another character set, with a letter outside ASCII in its statement, may not break the read.
        foreach (string charset in (string[]) ["UTF8", "ISO8859_1", "NONE"])
        {
            string login = new FbConnectionStringBuilder(probe.Database.Owner) { Charset = charset }.ConnectionString;

            await using Running running = await Running.StartAsync(login, Forever + " /* caf\u00e9 " + charset + " */", probe.Database.Observer);

            FirebirdActivitySnapshot snapshot = await UntilAsync(
                probe.Source,
                read => read.Statements.Any(x => x.ConnectionId == running.ConnectionId && x.Text.Contains("rdb$fields a", StringComparison.Ordinal)));

            FirebirdActivityStatement statement = snapshot.Statements.Single(x => x.ConnectionId == running.ConnectionId);
            statement.Text.Should().Contain("*/").And.Contain(charset);
            statement.Note.Should().BeNull();
            snapshot.Connections.Should().Contain(x => x.Id == running.ConnectionId && x.Active);

            FirebirdRunningPlan? plan = await PlanAsync(probe.Source, statement.Id);
            plan!.ConnectionId.Should().Be(running.ConnectionId);
            plan.Plan.Should().Contain("Select Expression");

            await running.StopAsync();
            (await PlanAsync(probe.Source, statement.Id)).Should().BeNull();
        }
    }

    [FirebirdFact]
    public async Task A_statement_cut_in_a_run_of_blanks_says_that_it_is_cut()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "blanks");

        // The first 2,001 characters end in blanks, and what is left of them is shorter than the cap.
        await using Running running = await Running.StartAsync(probe.Database.Owner, Forever + new string(' ', 3000) + "/* the end */", probe.Database.Observer);

        FirebirdActivitySnapshot snapshot = await UntilAsync(probe.Source, read => read.Statements.Any(x => x.ConnectionId == running.ConnectionId));

        FirebirdActivityStatement statement = snapshot.Statements.Single(x => x.ConnectionId == running.ConnectionId);
        statement.Note.Should().NotBeNull();
        statement.Text.Should().StartWith(Forever).And.NotContain("the end");
    }

    [FirebirdFact]
    public async Task A_connection_says_its_protocol_and_from_Firebird_4_whether_the_wire_is_encrypted()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "wire");

        await using Held other = await Held.BeginAsync(probe.Database.Owner, FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write);

        FirebirdActivityConnection connection = (await ReadAsync(probe.Source)).Connections.Single(x => x.Id == other.ConnectionId);

        connection.Protocol.Should().StartWith("TCP");
        connection.Address.Should().NotBeNullOrEmpty();
        connection.Role.Should().BeNull();
        connection.Age.Should().NotBeNull();
        connection.Encrypted.HasValue.Should().Be(probe.Major >= 4);
    }

    private static Task<FirebirdActivitySnapshot> ReadAsync(FirebirdDatabase database) =>
        ProbeDatabase.Reader().ReadAsync(
            database,
            static (session, token) => FirebirdActivityQueries.ReadAsync(session, DateTimeOffset.UtcNow, token),
            CancellationToken.None);

    private static Task<FirebirdRunningPlan?> PlanAsync(FirebirdDatabase database, long statementId) =>
        ProbeDatabase.Reader().ReadAsync(
            database,
            (session, token) => FirebirdActivityQueries.PlanAsync(session, statementId, token),
            CancellationToken.None);

    /// <summary>Reads until <paramref name="condition" /> holds; fails after thirty seconds.</summary>
    private static async Task<FirebirdActivitySnapshot> UntilAsync(FirebirdDatabase database, Func<FirebirdActivitySnapshot, bool> condition)
    {
        FirebirdActivitySnapshot? snapshot = null;
        await UntilAsync(async () => condition(snapshot = await ReadAsync(database)));
        return snapshot!;
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100));

        while (!await condition())
        {
            waited.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30), "the condition must come about");
            await timer.WaitForNextTickAsync();
        }
    }

    /// <summary>Deletes every row of <c>gc</c> in a transaction of its own, and answers that transaction's number.</summary>
    private static async Task<long> DeleteAllAsync(string connectionString)
    {
        await using Held deleter = await Held.BeginAsync(connectionString, ReadCommitted | FbTransactionBehavior.Write);
        await deleter.ExecuteAsync("delete from gc");
        await deleter.CommitAsync();
        return deleter.Id;
    }

    /// <summary>How many deleted rows of <c>gc</c> the server has removed since it opened the database.</summary>
    private static async Task<long> RemovedAsync(string connectionString) =>
        Convert.ToInt64(
            await FirebirdServer.ScalarAsync(
                connectionString,
                "select cast(coalesce(sum(r.mon$record_expunges), 0) as bigint) from mon$table_stats s "
                + "join mon$record_stats r on r.mon$stat_id = s.mon$record_stat_id where s.mon$table_name = 'GC' and s.mon$stat_group = 0"),
            CultureInfo.InvariantCulture);

    private static async Task OpenAsync(string connectionString, int count, List<FbConnection> into)
    {
        foreach (int batch in Enumerable.Range(0, count).Chunk(25).Select(static x => x.Length))
        {
            FbConnection[] connections = [.. Enumerable.Range(0, batch).Select(_ => new FbConnection(connectionString))];
            into.AddRange(connections);
            await Task.WhenAll(connections.Select(static x => x.OpenAsync()));
        }
    }

    /// <summary>A clock a test moves.</summary>
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>A statement of an application's that runs until it is ended from another connection.</summary>
    private sealed class Running(FbConnection connection, FbCommand command, Task<object?> read, long connectionId, string observer) : IAsyncDisposable
    {
        private bool stopped;

        public long ConnectionId => connectionId;

        public static async Task<Running> StartAsync(string connectionString, string statement, string observer)
        {
            FbConnection connection = new(connectionString);
            await connection.OpenAsync();
            long id;

            // Its own block: a command disposed while the next one runs ends the transaction under it.
            await using (FbCommand identify = new("select cast(current_connection as bigint) from rdb$database", connection))
            {
                id = Convert.ToInt64(await identify.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            }

            FbCommand command = new(statement, connection);

            return new Running(connection, command, Task.Run(command.ExecuteScalarAsync), id, observer);
        }

        public async Task StopAsync()
        {
            stopped = true;
            await FirebirdServer.ExecuteAsync(observer, "delete from mon$statements where mon$attachment_id = " + connectionId.ToString(CultureInfo.InvariantCulture));
            await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();
        }

        public async ValueTask DisposeAsync()
        {
            if (!stopped)
            {
                await StopAsync();
            }

            await command.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>A connection of an application's that holds a transaction open.</summary>
    private sealed class Held(FbConnection connection, FbTransaction transaction, long connectionId, long id) : IAsyncDisposable
    {
        public long ConnectionId => connectionId;

        public long Id => id;

        public static async Task<Held> BeginAsync(string connectionString, FbTransactionBehavior behavior)
        {
            FbConnection connection = new(connectionString);
            await connection.OpenAsync();
            FbTransaction transaction = await connection.BeginTransactionAsync(new FbTransactionOptions { TransactionBehavior = behavior });
            await using FbCommand command = new(
                "select cast(current_connection as bigint), cast(current_transaction as bigint) from rdb$database",
                connection,
                transaction);
            await using FbDataReader reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();

            return new Held(connection, transaction, reader.GetInt64(0), reader.GetInt64(1));
        }

        public async Task ExecuteAsync(string sql)
        {
            await using FbCommand command = new(sql, connection, transaction);
            await command.ExecuteNonQueryAsync();
        }

        public Task CommitAsync() => transaction.CommitAsync();

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}

/// <summary>Monitoring on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultActivityTests(DefaultFirebird server) : ActivityTests(server);

/// <summary>Monitoring on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4ActivityTests(Firebird4 server) : ActivityTests(server);

/// <summary>Monitoring on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3ActivityTests(Firebird3 server) : ActivityTests(server);
