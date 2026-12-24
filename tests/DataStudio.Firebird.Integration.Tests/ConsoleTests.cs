using System.Diagnostics;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Services;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>The Query page's service against the server: a run, an explain, the caps, errors and their places, cancel, the console's login and the audit.</summary>
public abstract class ConsoleTests(FirebirdServer server)
{
    /// <summary>A statement that runs for hours and plans at once.</summary>
    private const string Slow = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d, rdb$fields e";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [FirebirdFact]
    public async Task A_run_gives_its_rows_its_plan_beside_them_and_what_it_read_and_is_audited()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "run");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);

        SqlConsoleResult result = await host.RunAsync("select id, name from t order by name", cancellationToken: Token);

        result.Error.Should().BeNull();
        result.Columns.Select(static x => x.Name).Should().Equal("ID", "NAME");
        result.Rows.Select(static x => x[1].Text).Should().Equal("one", "two");
        result.HasPlan.Should().BeFalse();
        result.PlanBesideRows.Should().BeTrue();
        result.PlanTree.Should().Contain(static x => x.Mark == ConsolePlanMark.Sort).And.Contain(static x => x.Mark == ConsolePlanMark.FullScan);

        ConsoleReads reads = result.Reads!;
        reads.Should().NotBeNull("the owner reads the monitoring tables of its own statement");
        ConsoleTableReads table = reads.Tables.Should().ContainSingle("only the visitor's statement is counted").Subject;
        table.Table.Should().Be("T");
        table.Sequential.Should().Be(2);
        table.Indexed.Should().Be(0);

        host.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [FirebirdFact]
    public async Task An_index_read_is_counted_as_one_also_for_a_login_that_only_selects()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "reads");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Reader);

        SqlConsoleResult result = await host.RunAsync("select name from t where id = 2", cancellationToken: Token);

        result.Error.Should().BeNull();
        result.PlanTree.Should().Contain(static x => x.Mark == ConsolePlanMark.Index);
        ConsoleTableReads table = result.Reads!.Tables.Should().ContainSingle().Subject;
        table.Indexed.Should().Be(1);
        table.Sequential.Should().Be(0);
    }

    [FirebirdFact]
    public async Task The_server_writes_the_values_the_provider_cannot_read_or_shortens()
    {
        TestDatabase database = await server.CreateDatabaseAsync("written");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table w (n numeric(18,2), d decimal(9,3), e numeric(9,2), u char(16) character set octets)");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into w values (12.50, 7, null, x'000102030405060708090a0b0c0d0e0f')");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(database.Owner);

        SqlConsoleResult numbers = await host.RunAsync("select n, d, e, u from w", cancellationToken: Token);

        numbers.Error.Should().BeNull();
        numbers.Columns.Select(static x => x.TypeName).Should().Equal("NUMERIC", "DECIMAL", "NUMERIC", "CHAR");
        numbers.Rows[0].Select(static x => x.Kind).Should().Equal(SqlCellKind.Number, SqlCellKind.Number, SqlCellKind.Null, SqlCellKind.Uuid);
        numbers.Rows[0].Select(static x => x.Text).Should().Equal(
            server.Major >= 4 ? "12.50" : "12.5", server.Major >= 4 ? "7.000" : "7", "NULL", "00010203-0405-0607-0809-0a0b0c0d0e0f");
        numbers.PlanTree.Should().Contain(static x => x.Mark == ConsolePlanMark.FullScan);
        numbers.Reads!.Tables.Should().ContainSingle("the statement is prepared again, and counted once").Which.Sequential.Should().Be(1);

        // The provider takes sixteen bytes for a UUID, however few the value has.
        const string Bytes = "select cast(x'41' as varchar(16) character set octets), cast(x'' as varchar(16) character set octets) from rdb$types";
        SqlConsoleResult bytes = await host.RunAsync(Bytes, cancellationToken: Token);

        if (server.Major < 4)
        {
            bytes.Error!.MessageText.Should().Contain("as varchar(17) character set octets", "the rows still to come do not take the reason's place");
            bytes = await host.RunAsync(Bytes.Replace("(16)", "(17)", StringComparison.Ordinal), cancellationToken: Token);
        }

        bytes.Error.Should().BeNull();
        bytes.Rows[0].Select(static x => x.Text).Should().Equal("x'41' (1 bytes)", "x'' (0 bytes)");

        if (server.Major < 4)
        {
            return;
        }

        // Numbers the statement works out, which are of no declared type to the server, beside a plain BIGINT.
        SqlConsoleResult computed = await host.RunAsync(
            "select 1.50, 1.50 * 2, 1234567890123456789012345678901234.5678, cast(1234567890123456789012345678901234567 as int128) * 0.01, count(*) from w",
            cancellationToken: Token);

        computed.Error.Should().BeNull();
        computed.Rows[0].Select(static x => x.Text).Should().Equal(
            "1.50", "3.00", "1234567890123456789012345678901234.5678", "12345678901234567890123456789012345.67", "1");
        computed.Rows[0].Select(static x => x.Kind).Distinct().Should().Equal(SqlCellKind.Number);
        computed.Reads!.Tables.Should().ContainSingle("its counts are text then, and read all the same");

        // Those of a small column are an integer with a scale, or a smallint.
        SqlConsoleResult small = await host.RunAsync(
            "select abs(s), -s, s * 1, extract(second from t), extract(millisecond from t), i from (select cast(1 as numeric(4,1)) s, timestamp '2026-01-01 00:00:01.5' t, 7 i from rdb$database)",
            cancellationToken: Token);

        small.Error.Should().BeNull();
        small.Rows[0].Select(static x => x.Text).Should().Equal("1.0", "-1.0", "1.0", "1.5000", "500.0", "7");
        small.Rows[0].Select(static x => x.Kind).Distinct().Should().Equal(SqlCellKind.Number);

        SqlConsoleResult wide = await host.RunAsync(
            """
            select cast('2026-01-01 10:00 +02:00' as timestamp with time zone), cast('2026-07-01 10:00 Europe/Helsinki' as timestamp with time zone),
                   cast('00:00 +00:00' as time with time zone), cast(-1234567890123456789012345678901234.5678 as numeric(38,4)),
                   cast(-170141183460469231731687303715884105728 as int128), cast('1.50' as decfloat(16)), cast('NaN' as decfloat(34))
            from rdb$database
            """,
            cancellationToken: Token);

        wide.Error.Should().BeNull();
        wide.Rows[0].Select(static x => x.Text).Should().Equal(
            "2026-01-01 10:00:00.0000 +02:00", "2026-07-01 10:00:00.0000 Europe/Helsinki", "00:00:00.0000 +00:00", "-1234567890123456789012345678901234.5678",
            "-170141183460469231731687303715884105728", "1.50", "NaN");
        wide.Columns.Select(static x => x.TypeName).Should().Equal(
            "TIMESTAMP WITH TIME ZONE", "TIMESTAMP WITH TIME ZONE", "TIME WITH TIME ZONE", "NUMERIC", "INT128", "DECFLOAT", "DECFLOAT");
        wide.Rows[0].Select(static x => x.Kind).Distinct().Should().Equal(SqlCellKind.Timestamp, SqlCellKind.Number);
    }

    [FirebirdFact]
    public async Task Text_of_no_character_set_is_read_from_a_blobs_bytes_and_a_cast_reads_the_rest()
    {
        TestDatabase database = await server.CreateDatabaseAsync("none");
        await FirebirdServer.ExecuteAsync(
            database.Owner, "create table n (id int, a varchar(20) character set none, c char(6) character set none, b blob sub_type text character set none)");
        // Stored through a connection of WIN1252, so the bytes are WIN1252's and the server does not know it.
        string win1252 = new FbConnectionStringBuilder(database.Owner) { Charset = "WIN1252" }.ConnectionString;
        string late = new string('x', 2 * ConsoleCellCaps.DefaultMaxCellLength * 4);
        await FirebirdServer.ExecuteAsync(win1252, "insert into n values (1, 'caf\u00e9', 'caf\u00e9', 'caf\u00e9')");
        await FirebirdServer.ExecuteAsync(win1252, "insert into n values (2, 'plain', 'plain', '\u00e9t\u00e9 " + late + "')");

        await using ConsoleHost host = await ConsoleHost.CreateAsync(database.Owner, static x => x.NoneCharacterSet = "WIN1252");
        await using ConsoleHost unnamed = await ConsoleHost.CreateAsync(database.Owner);
        await using ConsoleHost hosts = await ConsoleHost.CreateAsync(win1252);

        foreach (ConsoleHost read in (ConsoleHost[]) [host, hosts])
        {
            SqlConsoleResult blobs = await read.RunAsync("select b from n order by id", cancellationToken: Token);

            blobs.Error.Should().BeNull();
            blobs.Rows[0][0].Text.Should().Be("caf\u00e9");
            blobs.Rows[1][0].Text.Should().StartWith("\u00e9t\u00e9 xxx").And.EndWith("x\u2026");
            blobs.Rows[1][0].IsTruncated.Should().BeTrue();
        }

        // Where nothing names a set the blob's bytes are said as bytes, and never as characters that are not in them.
        SqlConsoleResult bytes = await unnamed.RunAsync("select b from n where id = 1", cancellationToken: Token);
        bytes.Rows[0][0].Text.Should().Be("x'636166e9' (4 bytes) not valid UTF8: FirebirdOptions.NoneCharacterSet names how to read it");

        // The provider gives no bytes of a CHAR or a VARCHAR, which the console's note says, with the way out.
        SqlConsoleResult raw = await host.RunAsync("select a, c from n where id = 1", cancellationToken: Token);
        raw.Rows[0][0].Text.Should().Be("caf\ufffd");
        raw.Rows[0][1].Text.Should().Be("caf\ufffd  ");
        (await host.RunAsync("select id from n where a = 'caf\u00e9'", cancellationToken: Token)).Rows.Should().BeEmpty();

        SqlConsoleResult cast = await host.RunAsync(
            "select cast(a as varchar(20) character set win1252), cast(c as varchar(20) character set win1252) from n where id = 1", cancellationToken: Token);
        cast.Error.Should().BeNull();
        cast.Rows[0][0].Text.Should().Be("caf\u00e9");
        cast.Rows[0][1].Text.Should().Be("caf\u00e9  ");

        foreach (string column in (string[]) ["a", "c"])
        {
            SqlConsoleResult found = await host.RunAsync(
                "select id from n where cast(" + column + " as varchar(20) character set win1252) = 'caf\u00e9'", cancellationToken: Token);

            found.Error.Should().BeNull();
            found.Rows.Should().ContainSingle(column).Which[0].Text.Should().Be("1");
        }
    }

    [FirebirdFact]
    public async Task Explain_gives_the_plan_and_runs_nothing()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "explain");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);
        Stopwatch watch = Stopwatch.StartNew();

        SqlConsoleResult result = await host.RunAsync(Slow, SqlExplain.Plan, Token);

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), "running it would take far longer than the time limit");
        result.Error.Should().BeNull();
        result.Rows.Should().BeEmpty();
        result.Reads.Should().BeNull();
        result.HasPlan.Should().BeTrue();
        result.PlanTree.Should().HaveCountGreaterThan(5);
        host.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [FirebirdFact]
    public async Task A_plan_the_provider_cuts_is_read_whole_from_the_monitoring_tables()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "plan");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Reader);

        // Each arm is three plan lines, so a hundred of them are far past what the provider gives; one more or less moves the place it is cut at.
        foreach (int arms in (int[]) [98, 99, 100, 101])
        {
            string statement = string.Join(" union all ", Enumerable.Repeat("select id from t where name = 'x'", arms));

            foreach (SqlExplain explain in new[] { SqlExplain.Plan, SqlExplain.None })
            {
                SqlConsoleResult result = await host.RunAsync(statement, explain, Token);

                result.Error.Should().BeNull();
                result.PlanCut.Should().BeFalse();
                result.PlanTree!.Count(static x => x.Mark == ConsolePlanMark.FullScan).Should().Be(arms);
            }
        }
    }

    [FirebirdFact]
    public async Task The_row_cap_stops_the_reader_and_says_so()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "rows");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner, static x => x.MaxSqlConsoleRows = 3);

        SqlConsoleResult result = await host.RunAsync("select rdb$relation_id from rdb$relations", cancellationToken: Token);

        result.Rows.Should().HaveCount(3);
        result.Truncated.Should().BeTrue();
        result.RowLimit.Should().Be(3);
    }

    [FirebirdFact]
    public async Task Values_are_formatted_and_a_long_one_is_cut_at_its_cap()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "values");
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "create table v (t blob sub_type 1, b blob, d date, n numeric(10,2), s varchar(4000), e blob sub_type 1)");
        await FirebirdServer.ExecuteAsync(
            probe.Database.Owner,
            "insert into v values (lpad('', 8000, 'é'), x'0001ff', date '2026-03-04', 12.30, lpad('', 4000, 'y'), 'short é')");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);

        SqlConsoleResult result = await host.RunAsync("select t, b, d, n, s, e, cast(null as int) from v", cancellationToken: Token);

        result.Error.Should().BeNull();
        IReadOnlyList<SqlCell> row = result.Rows.Single();
        ConsoleCellCaps caps = ConsoleCellCaps.Default;
        row[0].IsTruncated.Should().BeTrue();
        row[0].Text.Should().Be(new string('é', caps.MaxCellLength) + "…");
        row[1].Kind.Should().Be(SqlCellKind.Binary);
        row[1].Text.Should().Be("x'0001ff' (3 bytes)");
        row[2].Text.Should().Be("2026-03-04");
        row[3].Text.Should().Be(server.Major >= 4 ? "12.30" : "12.3", "the provider drops the zeros, and a 3.0 server cannot be asked to write the number itself");
        row[4].IsTruncated.Should().BeTrue();
        row[4].Text.Length.Should().Be(caps.MaxCellLength + 1);
        row[5].Text.Should().Be("short é");
        row[6].Kind.Should().Be(SqlCellKind.Null);
    }

    [FirebirdFact]
    public async Task An_error_of_the_server_points_where_the_server_says()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "errors");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);

        foreach ((string statement, string at) in new[]
                 {
                     ("select id\nfrom t\nwhere where id = 1", "where id"),
                     ("select 'é€😊', nocolumn from t", "nocolumn"),
                     ("select id,\r\n   nocolumn from t", "nocolumn"),
                 })
        {
            SqlConsoleResult result = await host.RunAsync(statement, cancellationToken: Token);

            result.Error.Should().NotBeNull(statement);
            result.Error!.SqlState.Should().HaveLength(5);
            result.Error.Detail.Should().StartWith("SQL error code -");
            host.Caret(result, statement).Should().Be(statement.IndexOf(at, StringComparison.Ordinal), statement);
        }

        const string Unfinished = "select * from t where";
        SqlConsoleResult end = await host.RunAsync(Unfinished, cancellationToken: Token);
        host.Caret(end, Unfinished).Should().BeInRange(Unfinished.Length - 5, Unfinished.Length);

        SqlConsoleResult divided = await host.RunAsync("select 1/0 from t", cancellationToken: Token);
        divided.Error.Should().NotBeNull("a failure while the rows are read is the statement's too");
        divided.Error!.Position.Should().Be(0);
        divided.Rows.Should().BeEmpty();

        host.Audit.Should().HaveCount(5).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Failed);
    }

    [FirebirdFact]
    public async Task A_cancel_by_the_page_stops_the_statement_and_is_audited()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "cancel");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.CancelAfter(TimeSpan.FromSeconds(2));
        Stopwatch watch = Stopwatch.StartNew();

        Func<Task> run = () => host.RunAsync(Slow, cancellationToken: cancel.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        StudioActionLogEntry entry = host.Audit.Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Be("cancelled");
    }

    [FirebirdFact]
    public async Task The_time_limit_stops_a_statement_and_names_its_option()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "timeout");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner, static x => x.QueryTimeout = TimeSpan.FromSeconds(2));

        SqlConsoleResult result = await host.RunAsync(Slow, cancellationToken: Token);

        result.Error.Should().NotBeNull();
        result.Error!.MessageText.Should().Contain("QueryTimeout");
        host.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
    }

    [FirebirdFact]
    public async Task The_console_runs_as_its_own_login_when_the_host_gave_one()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "login");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(
            probe.Database.Owner,
            x => x.ConsoleDataSource = _ => FirebirdSql.Data.FirebirdClient.FirebirdClientFactory.Instance.CreateDataSource(probe.Database.Reader));

        SqlConsoleResult who = await host.RunAsync("select current_user from rdb$database", cancellationToken: Token);
        who.Rows.Single()[0].Text.Should().Be(FirebirdServer.Reader);

        // What the catalog cannot judge is left to that login, which may not run it.
        SqlConsoleResult external = await host.RunAsync("select * from p_ext", cancellationToken: Token);
        external.Rejection.Should().BeNull();
        external.Error.Should().NotBeNull();

        SqlConsoleResult plan = await host.RunAsync("select * from t", SqlExplain.Plan, Token);
        plan.HasPlan.Should().BeTrue();
        host.Audit.Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Succeeded, StudioActionOutcome.Failed, StudioActionOutcome.Succeeded);
    }

    [FirebirdFact]
    public async Task A_booleans_value_and_a_text_blobs_type_are_said_as_the_row_browser_says_them()
    {
        TestDatabase database = await server.CreateDatabaseAsync("words");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(database.Owner);

        SqlConsoleResult result = await host.RunAsync("select true, false, cast('a' as blob sub_type text) from rdb$database", cancellationToken: Token);

        result.Error.Should().BeNull();
        result.Rows.Should().ContainSingle().Which.Select(static x => x.Text).Should().Equal("TRUE", "FALSE", "a");
        result.Columns[2].TypeName.Should().Be("BLOB SUB_TYPE TEXT");
    }

    [FirebirdFact]
    public async Task Every_statement_the_check_refuses_is_refused_through_the_pages_service_and_audited_and_never_runs()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateAsync(server, "refused");
        await using ConsoleHost host = await ConsoleHost.CreateAsync(probe.Database.Owner);
        List<string> failures = [];

        foreach ((string template, FirebirdRefusal expected) in GuardMatrixTests.Statements(probe.Major))
        {
            if (expected == FirebirdRefusal.None)
            {
                continue;
            }

            await using ProbeDatabase.Victim victim = await probe.OpenVictimAsync();
            string statement = template.Replace("{victim}", victim.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            string before = await probe.StateAsync();

            foreach (SqlExplain explain in new[] { SqlExplain.None, SqlExplain.Plan })
            {
                int audited = host.Audit.Count;
                SqlConsoleResult result = await host.RunAsync(statement, explain, Token);

                if (result.Rejection is null || result.Rows.Count != 0 || result.PlanTree is not null)
                {
                    failures.Add(template + " (" + explain + "): not refused");
                }

                if (host.Audit.Count != audited + 1 || host.Audit[0].Outcome != StudioActionOutcome.Refused)
                {
                    failures.Add(template + " (" + explain + "): not audited as a refusal");
                }
            }

            if (await probe.StateAsync() != before || !await victim.IsAliveAsync())
            {
                failures.Add(template + ": it changed something");
            }
        }

        failures.Should().BeEmpty(string.Join("\n", failures));
    }
}

/// <summary>The console on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultConsoleTests(DefaultFirebird server) : ConsoleTests(server);

/// <summary>The console on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4ConsoleTests(Firebird4 server) : ConsoleTests(server);

/// <summary>The console on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3ConsoleTests(Firebird3 server) : ConsoleTests(server);
