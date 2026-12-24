using System.Diagnostics;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The studio's own connections against the server (D58): the mark a stop knows its own by, a stop that reaches another server, and an attach slower than the limit.
/// </summary>
public abstract class ReadConnectionTests(FirebirdServer server)
{
    /// <summary>A count the server cannot finish.</summary>
    private const string Forever = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";

    private const string CurrentAttachment = "select cast(current_connection as bigint) from rdb$database";

    private const string StudioAttachments = "select count(*) from mon$attachments where mon$remote_process starting with 'Data Studio'";

    [FirebirdFact]
    public async Task Every_connection_of_a_read_carries_a_mark_of_its_own_and_the_server_keeps_it_whole()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(server, "mark");

        string first = await MarkAsync(probe);
        string second = await MarkAsync(probe);

        first.Should().MatchRegex("^Data Studio [0-9a-f]{16}$");
        second.Should().MatchRegex("^Data Studio [0-9a-f]{16}$").And.NotBe(first);
    }

    [FirebirdFact]
    public async Task A_stop_whose_second_connection_reaches_another_server_ends_nothing_there()
    {
        await using OwnFirebird other = new(server.ImageName);
        await other.InitializeAsync();
        TestDatabase here = await server.CreateDatabaseAsync("relayed");
        TestDatabase there = await other.CreateDatabaseAtAsync(here.Path);

        // The first connection, the read's, goes to one server, and every later one, the stop's, to the other: as a name that two servers answer to can.
        await using TcpRelay relay = new(connection => connection == 1 ? server.Address : other.Address);

        // The numbers of this database's attachments run ahead, so that the other one can be brought to the read's.
        for (int i = 0; i < 20; i++)
        {
            await FirebirdServer.ScalarAsync(here.Observer, "select 1 from rdb$database");
        }

        using CancellationTokenSource caller = new();
        TaskCompletionSource<long> attached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<long> read = ProbeDatabase.Reader(TimeSpan.FromSeconds(60)).ReadAsync(
            Through(here, relay),
            async (session, token) =>
            {
                attached.TrySetResult(Convert.ToInt64(await session.CreateCommand(CurrentAttachment).ExecuteScalarAsync(token), CultureInfo.InvariantCulture));
                await go.Task.WaitAsync(token);
                return Convert.ToInt64(await session.CreateCommand(Forever).ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
            },
            caller.Token);

        if (await Task.WhenAny(attached.Task, read) == read)
        {
            // It failed before it was attached, and says why.
            await read;
        }

        long id = await attached.Task;

        // Somebody else's connection, on the other server, under the same number, with a statement of its own running.
        await using FbConnection bystander = await NumberedAsync(there, id);
        await using FbCommand running = new(Forever, bystander);
        Task<object?> others = Task.Run(running.ExecuteScalarAsync);
        go.SetResult();

        await UntilAsync(async () => await ActiveAsync(here, id) == 1 && await ActiveAsync(there, id) == 1);
        await caller.CancelAsync();
        await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();

        // Both stops are sent and done: the second a second after the first, and only the read's own connection stays.
        await UntilAsync(() => Task.FromResult(relay.Accepted == 3 && relay.Open == 1));

        long stillRunning = await ActiveAsync(there, id);
        bool completed = others.IsCompleted;

        // Both statements are ended from outside, so that neither server is left working.
        await FirebirdServer.ExecuteAsync(here.Observer, "delete from mon$statements where mon$attachment_id = " + id.ToString(CultureInfo.InvariantCulture));
        await FirebirdServer.ExecuteAsync(there.Observer, "delete from mon$statements where mon$attachment_id = " + id.ToString(CultureInfo.InvariantCulture));

        // The provider breaks when a command is disposed while its call is still on its way out.
        await FluentActions.Awaiting(() => others.WaitAsync(TimeSpan.FromSeconds(30))).Should().ThrowAsync<OperationCanceledException>();

        stillRunning.Should().Be(1, "the statement on the other server is not the studio's");
        completed.Should().BeFalse();
    }

    [FirebirdFact]
    public async Task An_attach_slower_than_the_limit_leaves_no_attachment_behind()
    {
        TestDatabase database = await server.CreateDatabaseAsync("slow");
        await using TcpRelay relay = new(_ => server.Address, held: true);
        TimeSpan limit = TimeSpan.FromSeconds(1);
        Stopwatch elapsed = Stopwatch.StartNew();

        Task<long> read = ProbeDatabase.Reader(limit).ReadAsync(
            Through(database, relay),
            static async (session, token) => Convert.ToInt64(await session.CreateCommand(CurrentAttachment).ExecuteScalarAsync(token), CultureInfo.InvariantCulture),
            CancellationToken.None);

        await FluentActions.Awaiting(() => read).Should().ThrowAsync<StudioSourceTimeoutException>();

        // The server hears of the connection only now, long after the read was given up on.
        await UntilAsync(() => Task.FromResult(elapsed.Elapsed > limit + FirebirdReader.CancelGrace + TimeSpan.FromSeconds(2)));
        relay.Accepted.Should().Be(1);
        relay.Release();

        await UntilAsync(() => Task.FromResult(relay.Answered > 0 && relay.Open == 0));
        await UntilAsync(async () => Convert.ToInt64(await FirebirdServer.ScalarAsync(database.Observer, StudioAttachments), CultureInfo.InvariantCulture) == 0);
    }

    private static Task<string> MarkAsync(ProbeDatabase probe) =>
        ProbeDatabase.Reader().ReadAsync(
            probe.Source,
            static async (session, token) => Convert.ToString(
                await session.CreateCommand(
                    "select trim(trailing from mon$remote_process) from mon$attachments where mon$attachment_id = current_connection").ExecuteScalarAsync(token),
                CultureInfo.InvariantCulture)!,
            CancellationToken.None);

    /// <summary>The database's owner, through the relay.</summary>
    private static FirebirdDatabase Through(TestDatabase database, TcpRelay relay) =>
        new("relayed", new FbConnectionStringBuilder(database.Owner) { DataSource = "127.0.0.1", Port = relay.Port }.ConnectionString, null);

    /// <summary>A connection to <paramref name="database" /> whose attachment has the number <paramref name="id" />.</summary>
    private static async Task<FbConnection> NumberedAsync(TestDatabase database, long id)
    {
        while (true)
        {
            FbConnection connection = new(database.Owner);
            await connection.OpenAsync();
            await using FbCommand identify = new(CurrentAttachment, connection);
            long got = Convert.ToInt64(await identify.ExecuteScalarAsync(), CultureInfo.InvariantCulture);

            if (got == id)
            {
                return connection;
            }

            await connection.DisposeAsync();
            got.Should().BeLessThan(id, "the other database's numbers must start behind");
        }
    }

    private static async Task<long> ActiveAsync(TestDatabase database, long attachment) =>
        Convert.ToInt64(
            await FirebirdServer.ScalarAsync(
                database.Observer,
                "select count(*) from mon$statements where mon$state = 1 and mon$sql_text containing 'rdb$fields a, rdb$fields b' and mon$attachment_id = "
                + attachment.ToString(CultureInfo.InvariantCulture)),
            CultureInfo.InvariantCulture);

    /// <summary>Waits for <paramref name="condition" />; fails after thirty seconds.</summary>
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
}

/// <summary>The studio's connections on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultReadConnectionTests(DefaultFirebird server) : ReadConnectionTests(server);

/// <summary>The studio's connections on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4ReadConnectionTests(Firebird4 server) : ReadConnectionTests(server);

/// <summary>The studio's connections on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3ReadConnectionTests(Firebird3 server) : ReadConnectionTests(server);
