using System.Diagnostics;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The time limit and the caller's cancel on a long query (D58), on each server: what the caller is told, and that no connection of the studio's stays on the server.
/// </summary>
public abstract class LimitTests(FirebirdServer server)
{
    /// <summary>A count the server cannot finish: the fields of an empty database, joined with themselves four times.</summary>
    private const string Forever = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";

    /// <summary>Counts the server's attachments under the studio's application name; the observer's own has none.</summary>
    private const string StudioAttachments = "select count(*) from mon$attachments where mon$remote_process starting with 'Data Studio'";

    [FirebirdFact]
    public Task The_time_limit_ends_a_long_query_of_the_owners() => TheLimitEndsALongQueryAsync(owner: true);

    [FirebirdFact]
    public Task The_time_limit_ends_a_long_query_of_a_login_that_may_only_select() => TheLimitEndsALongQueryAsync(owner: false);

    [FirebirdFact]
    public Task The_callers_cancel_ends_a_long_query_of_the_owners() => TheCancelEndsALongQueryAsync(owner: true);

    [FirebirdFact]
    public Task The_callers_cancel_ends_a_long_query_of_a_login_that_may_only_select() => TheCancelEndsALongQueryAsync(owner: false);

    [FirebirdFact]
    public Task Reads_of_the_owners_cancelled_at_any_moment_return_at_once_and_leave_nothing() => ReadsCancelledAtAnyMomentAsync(owner: true);

    [FirebirdFact]
    public Task Reads_of_a_select_only_login_cancelled_at_any_moment_return_at_once_and_leave_nothing() => ReadsCancelledAtAnyMomentAsync(owner: false);

    [FirebirdFact]
    public async Task Stopping_a_read_touches_no_other_connections_statement()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "others");

        // A connection of somebody else's, under the same login as the studio's, running the same statement.
        await using FbConnection other = new(probe.Database.Owner);
        await other.OpenAsync();
        await using FbCommand identify = new("select cast(current_connection as bigint) from rdb$database", other);
        long otherId = Convert.ToInt64(await identify.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        await using FbCommand running = new(Forever, other);
        Task<object?> otherRead = Task.Run(running.ExecuteScalarAsync);
        string othersActive = "select count(*) from mon$statements where mon$state = 1 and mon$attachment_id = " + otherId.ToString(CultureInfo.InvariantCulture);

        foreach (bool owner in (bool[]) [true, false])
        {
            using CancellationTokenSource caller = new();
            Task<long> read = CountAsync(ProbeDatabase.Reader(TimeSpan.FromSeconds(5)), Login(probe, owner), caller.Token);
            await UntilAsync(async () => await StudioStatementsAsync(probe) > 0, read);
            await caller.CancelAsync();
            await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();
            await NothingLeftAsync(probe, LeftByTheProvidersCancel(owner));
        }

        (await CountOfAsync(probe, othersActive)).Should().Be(1);
        otherRead.IsCompleted.Should().BeFalse();

        // Ended from outside, so that the database is left quiet.
        await FirebirdServer.ExecuteAsync(probe.Database.Observer, "delete from mon$statements where mon$attachment_id = " + otherId.ToString(CultureInfo.InvariantCulture));
        await FluentActions.Awaiting(() => otherRead).Should().ThrowAsync<OperationCanceledException>();
    }

    [FirebirdFact]
    public async Task A_statement_an_administrator_stops_is_said_to_be_the_servers_stop()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "stopped");

        Task<long> read = CountAsync(ProbeDatabase.Reader(TimeSpan.FromSeconds(60)), probe.Source, CancellationToken.None);
        await UntilAsync(async () => await StudioStatementsAsync(probe) > 0, read);
        await FirebirdServer.ExecuteAsync(
            probe.Database.Observer,
            "delete from mon$statements where mon$attachment_id in (select mon$attachment_id from mon$attachments where mon$remote_process starting with 'Data Studio')");

        await FluentActions.Awaiting(() => read).Should().ThrowAsync<InvalidOperationException>().WithMessage(FirebirdWords.ReadStoppedByServer);
    }

    [FirebirdFact]
    public async Task A_cancel_that_blocks_holds_the_caller_no_longer_than_the_grace()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "blocks");
        using ManualResetEventSlim released = new();
        TaskCompletionSource<long> never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource caller = new();

        // Work that does not end, and whose cancel does not return: as a send to a server that takes nothing would not.
        Task<long> Stuck(TimeSpan limit, CancellationToken cancellationToken) =>
            ProbeDatabase.Reader(limit).ReadAsync(
                probe.Source,
                async (_, token) =>
                {
                    token.Register(() => released.Wait(TimeSpan.FromSeconds(60)));
                    return await never.Task;
                },
                cancellationToken);

        try
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            await FluentActions.Awaiting(() => Stuck(TimeSpan.FromSeconds(1), CancellationToken.None)).Should().ThrowAsync<StudioSourceTimeoutException>();
            elapsed.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1 + 1 + 5 + 8));

            Task<long> read = Stuck(TimeSpan.FromSeconds(60), caller.Token);
            await UntilAsync(async () => await StudioAttachmentsAsync(probe) > 0, read);
            elapsed.Restart();
            await caller.CancelAsync();
            await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();
            elapsed.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        }
        finally
        {
            released.Set();
            never.TrySetResult(0);
        }
    }

    private async Task TheLimitEndsALongQueryAsync(bool owner)
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "limit");
        TimeSpan limit = TimeSpan.FromSeconds(4);
        Stopwatch elapsed = Stopwatch.StartNew();

        Task<long> read = CountAsync(ProbeDatabase.Reader(limit), Login(probe, owner), CancellationToken.None);
        await UntilAsync(async () => await StudioStatementsAsync(probe) > 0, read);

        await FluentActions.Awaiting(() => read).Should().ThrowAsync<StudioSourceTimeoutException>();
        elapsed.Elapsed.Should().BeGreaterThan(limit - TimeSpan.FromSeconds(1));
        await UntilAsync(async () => await StudioStatementsAsync(probe) == 0);
        elapsed.Elapsed.Should().BeLessThan(limit + TimeSpan.FromSeconds(owner ? 2 : 3), "the statement is gone from the server");
        await NothingLeftAsync(probe, LeftByTheProvidersCancel(owner));
    }

    private async Task TheCancelEndsALongQueryAsync(bool owner)
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "cancel");
        TimeSpan limit = TimeSpan.FromSeconds(8);
        using CancellationTokenSource caller = new();
        Stopwatch sinceStart = Stopwatch.StartNew();

        Task<long> read = CountAsync(ProbeDatabase.Reader(limit), Login(probe, owner), caller.Token);
        await UntilAsync(async () => await StudioStatementsAsync(probe) > 0, read);
        Stopwatch sinceCancel = Stopwatch.StartNew();
        await caller.CancelAsync();

        await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();
        sinceCancel.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1), "a caller that cancels does not wait for the server");
        await UntilAsync(async () => await StudioStatementsAsync(probe) == 0);

        if (owner)
        {
            sinceCancel.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        }
        else
        {
            sinceStart.Elapsed.Should().BeLessThan(limit + TimeSpan.FromSeconds(2));
        }

        await NothingLeftAsync(probe, LeftByTheProvidersCancel(owner));
    }

    private async Task ReadsCancelledAtAnyMomentAsync(bool owner)
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "random");
        FirebirdDatabase database = Login(probe, owner);
        FirebirdReader reader = ProbeDatabase.Reader(TimeSpan.FromSeconds(30));
        Random random = new(20261223);

        // The second read is the one timed: the first pays for the first connection of its kind, and a span that long would let most reads end before their cancel.
        await RowsAsync(reader, database, CancellationToken.None);
        Stopwatch warm = Stopwatch.StartNew();
        await RowsAsync(reader, database, CancellationToken.None);

        // Anywhere from before the open to after the close of one read.
        int span = (int) Math.Max(20, warm.ElapsedMilliseconds);
        int completed = 0;
        int cancelled = 0;
        TimeSpan longest = TimeSpan.Zero;

        for (int i = 0; i < 300; i++)
        {
            using CancellationTokenSource caller = new();
            caller.CancelAfter(random.Next(0, span));
            Stopwatch elapsed = Stopwatch.StartNew();

            try
            {
                await RowsAsync(reader, database, caller.Token);
                completed++;
            }
            catch (OperationCanceledException)
            {
                cancelled++;
            }

            longest = elapsed.Elapsed > longest ? elapsed.Elapsed : longest;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{cancelled} cancelled, {completed} completed, the longest call {longest.TotalMilliseconds:0} ms of a span of {span} ms");
        cancelled.Should().BeGreaterThan(30, "the cancels must land in the reads");
        longest.Should().BeLessThan(FirebirdReader.CancelGrace);

        await NothingLeftAsync(probe);
    }

    /// <summary>
    /// Waits until the studio runs nothing on the server and has no attachment left, but for the <paramref name="allowed" /> ones.
    /// </summary>
    private static Task NothingLeftAsync(ProbeDatabase probe, int allowed = 0) =>
        UntilAsync(
            async () => await StudioStatementsAsync(probe) == 0 && await StudioAttachmentsAsync(probe) <= allowed,
            describe: async () =>
                $"{await StudioStatementsAsync(probe)} statements run, {await StudioAttachmentsAsync(probe)} attachments are left, of {allowed} allowed, and {await CountOfAsync(probe, StudioAttachments + " and mon$state = 1")} of them active");

    /// <summary>
    /// How many attachments a stopped endless query may leave. On 3.0 a login that may not delete from <c>MON$STATEMENTS</c> has only the provider's cancel, which can hang the
    /// call it cancels (upstream #1316): that read does not return, and its attachment stays on the server (D58, what stays open).
    /// </summary>
    private int LeftByTheProvidersCancel(bool owner) => !owner && server.Major < 4 ? 1 : 0;

    private static Task<long> RowsAsync(FirebirdReader reader, FirebirdDatabase database, CancellationToken cancellationToken) =>
        reader.ReadAsync(
            database,
            static async (session, token) =>
            {
                FirebirdRows rows = await session.CreateCommand("select first 2000 a.rdb$field_name from rdb$fields a, rdb$fields b").ExecuteReaderAsync(token);
                long count = 0;

                while (await rows.ReadAsync(token))
                {
                    count++;
                }

                return count;
            },
            cancellationToken);

    private static FirebirdDatabase Login(ProbeDatabase probe, bool owner) => owner ? probe.Source : new FirebirdDatabase("probe-reader", probe.Database.Reader, null);

    private static Task<long> CountAsync(FirebirdReader reader, FirebirdDatabase database, CancellationToken cancellationToken) =>
        reader.ReadAsync(
            database,
            static async (session, token) => Convert.ToInt64(await session.CreateCommand(Forever).ExecuteScalarAsync(token), CultureInfo.InvariantCulture),
            cancellationToken);

    /// <summary>The studio's statements the server is running, the one that stops them apart.</summary>
    private static Task<long> StudioStatementsAsync(ProbeDatabase probe) =>
        CountOfAsync(
            probe,
            "select count(*) from mon$statements s join mon$attachments a on a.mon$attachment_id = s.mon$attachment_id "
            + "where a.mon$remote_process starting with 'Data Studio' and s.mon$state = 1 and s.mon$sql_text containing 'rdb$fields a, rdb$fields b'");

    private static async Task<long> CountOfAsync(ProbeDatabase probe, string sql) =>
        Convert.ToInt64(await FirebirdServer.ScalarAsync(probe.Database.Observer, sql), CultureInfo.InvariantCulture);

    private static Task<long> StudioAttachmentsAsync(ProbeDatabase probe) => CountOfAsync(probe, StudioAttachments);

    /// <summary>Waits for <paramref name="condition" />; fails after thirty seconds, with what <paramref name="describe" /> says, or when <paramref name="stillRunning" /> ended first.</summary>
    private static async Task UntilAsync(Func<Task<bool>> condition, Task? stillRunning = null, Func<Task<string>>? describe = null)
    {
        Stopwatch waited = Stopwatch.StartNew();
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100));

        while (!await condition())
        {
            if (waited.Elapsed >= TimeSpan.FromSeconds(30))
            {
                Assert.Fail("The condition did not come about in thirty seconds" + (describe is null ? "." : ": " + await describe() + "."));
            }

            (stillRunning?.IsCompleted ?? false).Should().BeFalse("the read must still be running");
            await timer.WaitForNextTickAsync();
        }
    }
}

/// <summary>The limits on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultLimitTests(DefaultFirebird server) : LimitTests(server);

/// <summary>The limits on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4LimitTests(Firebird4 server) : LimitTests(server);

/// <summary>The limits on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3LimitTests(Firebird3 server) : LimitTests(server);
