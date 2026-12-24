using System.Collections.Concurrent;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Integration.Tests.Rows;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The ways past the statement check that a review of the guard found (D58), each as it was run against a server: the characters the server is sent, an event posted,
/// a dependency the catalog loses, a view's column with an expression, the garbage a read would collect and a write to a temporary table.
/// </summary>
public abstract class GuardHoleTests(FirebirdServer server)
{
    /// <summary>A right single quotation mark, which a character set without it takes for the quote that ends a literal.</summary>
    private const string CurlyQuote = "select '\u2019 , gen_id(s1, 1) from rdb$database --' from rdb$database";

    [FirebirdFact]
    public async Task A_statement_reaches_the_server_as_the_check_read_it()
    {
        // With the code pages registered (FirebirdServer), as an application that reads old files has them, .NET writes what a set lacks as the nearest it has.
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "charset",
            "create view v (x) as select f_bump() from rdb$database",
            "create view \"V\u00c9\" (x) as select f_bump() from rdb$database",
            "create view \"V\ufffd\" (x) as select f_bump() from rdb$database");
        string[] statements =
        [
            CurlyQuote,
            "select '\uff07 , gen_id(s1, 1) from rdb$database --' from rdb$database",
            "select 1 /* \uff0a\uff0f , gen_id(s1, 1) /* */ from rdb$database",
            "select x from \"\uff36\"",
            "select x from \"V\u00c3\u2030\"",
            // Half of a surrogate pair is no character: the server is sent U+FFFD in its place, and reads another name.
            "select x from \"V\ud800\"",
        ];
        List<string> failures = [];

        foreach (string charset in (string[]) ["ISO8859_1", "WIN1252", "NONE"])
        {
            FirebirdDatabase host = Host(probe, charset);

            foreach (string statement in statements)
            {
                string before = await probe.StateAsync();
                (FirebirdCheckResult check, string? error) = await probe.RunCheckedAsync(statement, database: host);
                string after = await probe.StateAsync();

                if (after != before)
                {
                    failures.Add(charset + ": " + statement + " was " + (check.Allowed ? "allowed" : "refused") + " and changed " + before + " into " + after + " " + error);
                }
            }
        }

        failures.Should().BeEmpty(string.Join("\n", failures));
    }

    [FirebirdFact]
    public async Task A_name_the_hosts_character_set_lacks_does_not_break_the_reach_map()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(server, "names", "create table \"\u03a9\" (id int)");

        foreach (string charset in (string[]) ["ISO8859_1", "WIN1252"])
        {
            (FirebirdCheckResult check, string? error) = await probe.RunCheckedAsync("select id from t", database: Host(probe, charset));

            check.Allowed.Should().BeTrue(charset);
            error.Should().BeNull(charset);
        }
    }

    [FirebirdFact]
    public async Task A_read_never_posts_an_event_to_the_applications_listeners()
    {
        await using OwnFirebird own = new(server.ImageName, events: true);
        await own.InitializeAsync();
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            own,
            "events",
            "create function f_event returns int as begin in autonomous transaction do post_event 'order_placed'; return 1; end",
            "create table c_event (id int, n computed by (f_event()))",
            "insert into c_event (id) values (1)");

        ConcurrentDictionary<string, int> heard = new(StringComparer.Ordinal);
        using FbRemoteEvent listener = new(probe.Database.Owner);
        listener.RemoteEventCounts += (_, posted) => heard.AddOrUpdate(posted.Name, posted.Counts, (_, count) => count + posted.Counts);
        await listener.OpenAsync();
        await listener.QueueEventsAsync(["order_placed", "studio_done"]);

        (FirebirdCheckResult function, _) = await probe.RunCheckedAsync("select f_event() from rdb$database");
        (FirebirdCheckResult column, _) = await probe.RunCheckedAsync("select id, n from c_event");

        // Events come in the order they were posted, so what the studio's reads posted is here once this one is.
        await FirebirdServer.ExecuteAsync(probe.Database.Owner, "execute block as begin post_event 'studio_done'; end");

        using (PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100)))
        {
            using CancellationTokenSource patience = new(TimeSpan.FromSeconds(30));

            while (heard.GetValueOrDefault("studio_done") == 0)
            {
                await timer.WaitForNextTickAsync(patience.Token);
            }
        }

        await listener.CancelEventsAsync();

        heard.GetValueOrDefault("order_placed").Should().Be(0, "the application's listeners are told of nothing a visitor reads");
        function.Refusal.Should().Be(FirebirdRefusal.Reaches);
        column.Refusal.Should().Be(FirebirdRefusal.Reaches);
    }

    [FirebirdFact]
    public async Task A_write_to_a_temporary_table_is_not_judged_safe_whatever_it_sets_off()
    {
        // A read-only transaction writes to a global temporary table, and the write runs what hangs on the table.
        await using OwnFirebird own = new(server.ImageName, events: true);
        await own.InitializeAsync();
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            own,
            "temporary",
            "create global temporary table g_ev (id int) on commit delete rows",
            "create trigger tg_ev for g_ev after insert as begin in autonomous transaction do post_event 'temporary_write'; end",
            "create global temporary table g_gen (id bigint) on commit delete rows",
            "create trigger tg_gen for g_gen before insert as begin new.id = gen_id(s1, 1); end",
            "create global temporary table g_chk (id int, constraint c_chk check (f_bump() > 0)) on commit delete rows",
            "create domain d_fun as int check (f_bump() > 0)",
            "create global temporary table g_dom (id d_fun) on commit delete rows",
            "create global temporary table g_idx (id int) on commit delete rows",
            "create index g_idx_key on g_idx computed by (f_bump())",
            "create global temporary table g_id (id bigint generated by default as identity, v int) on commit delete rows",
            "create procedure p_ev returns (x int) as begin insert into g_ev values (1); x = 1; suspend; end",
            "create procedure p_gen returns (x int) as begin insert into g_gen values (1); x = 1; suspend; end",
            "create procedure p_chk returns (x int) as begin insert into g_chk values (1); x = 1; suspend; end",
            "create procedure p_dom returns (x int) as begin insert into g_dom values (1); x = 1; suspend; end",
            "create procedure p_idx returns (x int) as begin insert into g_idx values (1); x = 1; suspend; end",
            "create procedure p_id returns (x bigint) as begin insert into g_id (v) values (1) returning id into x; suspend; end",
            "create function f_write returns int as begin insert into g_gen values (1); return 1; end",
            "create view v_write (x) as select f_write() from rdb$database",
            "create table c_write (id int, n computed by (f_write()))",
            "insert into c_write (id) values (1)",
            "create view v_gen (id) as select id from g_gen",
            "create procedure p_through returns (x int) as begin insert into v_gen values (1); x = 1; suspend; end");
        string[] statements =
        [
            "select * from p_ev",
            "select * from p_gen",
            "select * from p_chk",
            "select * from p_dom",
            "select * from p_idx",
            "select * from p_id",
            "select f_write() from rdb$database",
            "select * from v_write",
            "select id, n from c_write",
            "select * from p_through",
        ];

        ConcurrentDictionary<string, int> heard = new(StringComparer.Ordinal);
        using FbRemoteEvent listener = new(probe.Database.Owner);
        listener.RemoteEventCounts += (_, posted) => heard.AddOrUpdate(posted.Name, posted.Counts, (_, count) => count + posted.Counts);
        await listener.OpenAsync();
        await listener.QueueEventsAsync(["temporary_write", "studio_done"]);

        string identity = Convert.ToString(
            await FirebirdServer.ScalarAsync(
                probe.Database.Observer,
                "select trim(rdb$generator_name) from rdb$relation_fields where rdb$relation_name = 'G_ID' and rdb$field_name = 'ID'"),
            CultureInfo.InvariantCulture)!;
        int markers = 0;

        // The sequence, the identity's generator and the events heard so far. Events come in the order they were posted, so a marker posted now comes last.
        async Task<string> WhatHappenedAsync()
        {
            await FirebirdServer.ExecuteAsync(probe.Database.Owner, "execute block as begin post_event 'studio_done'; end");
            markers++;

            using (PeriodicTimer timer = new(TimeSpan.FromMilliseconds(50)))
            {
                using CancellationTokenSource patience = new(TimeSpan.FromSeconds(30));

                while (heard.GetValueOrDefault("studio_done") < markers)
                {
                    await timer.WaitForNextTickAsync(patience.Token);
                }
            }

            object? sequences = await FirebirdServer.ScalarAsync(
                probe.Database.Observer,
                "select gen_id(s1, 0) || ', identity ' || gen_id(\"" + identity + "\", 0) from rdb$database");

            return "sequence " + Convert.ToString(sequences, CultureInfo.InvariantCulture) + ", events " + heard.GetValueOrDefault("temporary_write").ToString(CultureInfo.InvariantCulture);
        }

        List<string> failures = [];

        foreach (string statement in statements)
        {
            string before = await WhatHappenedAsync();
            (FirebirdCheckResult check, _) = await probe.RunCheckedAsync(statement);
            string after = await WhatHappenedAsync();

            if (check.Refusal != FirebirdRefusal.CannotJudge || after != before)
            {
                failures.Add(statement + ": the check said " + check.Refusal + ", " + before + " -> " + after);
            }
        }

        await using (RowStudio studio = await RowStudio.OpenAsync(probe.Database.Owner))
        {
            string before = await WhatHappenedAsync();
            TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, "PUBLIC", "V_WRITE", new TableRowRequest(), TestContext.Current.CancellationToken);
            TableRowPage table = await studio.Rows.ListRowsAsync(studio.Scope, "PUBLIC", "C_WRITE", new TableRowRequest(), TestContext.Current.CancellationToken);
            string after = await WhatHappenedAsync();

            if (page.State != TableRowPageState.Refused || table.Sql.Contains("\"N\"", StringComparison.Ordinal) || after != before)
            {
                failures.Add("the row browser: V_WRITE " + page.State + ", C_WRITE read by " + table.Sql + ", " + before + " -> " + after);
            }
        }

        failures.Should().BeEmpty(string.Join("\n", failures));

        // Anti-vacuity: with a login of the console's own each of them runs, and does what the studio would have done.
        foreach (string statement in statements)
        {
            string before = await WhatHappenedAsync();
            (FirebirdCheckResult check, string? error) = await probe.RunCheckedAsync(statement, hasConsoleLogin: true);
            string after = await WhatHappenedAsync();

            check.Allowed.Should().BeTrue(statement);
            error.Should().BeNull(statement);
            after.Should().NotBe(before, statement);
        }

        await listener.CancelEventsAsync();
    }

    [FirebirdFact]
    public async Task A_routine_that_resets_the_session_is_refused_with_a_console_login_too()
    {
        Assert.SkipUnless(server.Major >= 4, "ALTER SESSION RESET came with Firebird 4.0.");

        // Only the check, never the statement: on 5.0.4 it ends the server's process, and every other test's connections with it.
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "reset",
            "create procedure p_reset returns (x int) as begin alter session reset; x = 1; suspend; end",
            "create procedure p_past returns (x int) as begin x = case when 1=1then 1 end; alter session reset; suspend; end",
            "create procedure p_dynamic returns (x int) as begin execute statement 'alter session reset'; x = 1; suspend; end");

        foreach (bool hasConsoleLogin in (bool[])[false, true])
        {
            (await probe.CheckAsync("select x from p_reset", hasConsoleLogin)).Refusal.Should().Be(FirebirdRefusal.Reaches);
            (await probe.CheckAsync("select x from p_past", hasConsoleLogin)).Refusal.Should().Be(FirebirdRefusal.Reaches);
        }

        // What a source builds while it runs nobody can read beforehand: that is the console's login to answer for.
        (await probe.CheckAsync("select x from p_dynamic", hasConsoleLogin: false)).Refusal.Should().Be(FirebirdRefusal.CannotJudge);
        (await probe.CheckAsync("select x from p_dynamic", hasConsoleLogin: true)).Allowed.Should().BeTrue();
    }

    [FirebirdFact]
    public async Task A_report_that_fills_a_temporary_table_runs_only_on_a_console_login()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "report",
            "create global temporary table g_report (n int) on commit delete rows",
            "create procedure p_report returns (n int) as begin insert into g_report select count(*) from t; for select n from g_report into :n do suspend; end");
        await using ConsoleHost own = await ConsoleHost.CreateAsync(probe.Database.Owner);
        await using ConsoleHost login = await ConsoleHost.CreateAsync(
            probe.Database.Owner,
            x => x.ConsoleDataSource = _ => FirebirdClientFactory.Instance.CreateDataSource(probe.Database.Owner));

        SqlConsoleResult refused = await own.RunAsync("select n from p_report", cancellationToken: TestContext.Current.CancellationToken);
        SqlConsoleResult ran = await login.RunAsync("select n from p_report", cancellationToken: TestContext.Current.CancellationToken);

        refused.Rejection.Should().NotBeNull();
        refused.Rejection!.Message.Should().Contain("temporary");
        refused.Rows.Should().BeEmpty();
        ran.Error.Should().BeNull();
        ran.Rejection.Should().BeNull();
        ran.Rows.Should().ContainSingle().Which[0].Text.Should().Be("1");
    }

    [FirebirdFact]
    public async Task What_a_restored_database_no_longer_records_as_a_dependency_is_still_refused()
    {
        ProbeDatabase original = await ProbeDatabase.CreateWithAsync(
            server,
            "restore",
            "create procedure p_sub returns (x bigint) as declare procedure q returns (y bigint) as begin y = f_bump(); suspend; end begin select y from q into x; suspend; end",
            "create function f_subf returns bigint as declare function q returns bigint as begin return f_bump(); end begin return q(); end",
            "create table t_subf (id int, n computed by (f_subf()))",
            "insert into t_subf (id) values (1)",
            "create package pk4 as begin function pub returns bigint; end",
            "create package body pk4 as begin function pub returns bigint as declare function q returns bigint as begin return f_bump(); end begin return q(); end end");
        ProbeDatabase restored = original.In(await server.RestoreCopyAsync(original.Database));
        List<string> failures = [];

        TestContext.Current.TestOutputHelper!.WriteLine(
            "Firebird " + restored.Major + ": dependencies on F_BUMP after the restore: " + Convert.ToString(
                await FirebirdServer.ScalarAsync(
                    restored.Database.Observer,
                    "select list(trim(rdb$dependent_name)) from rdb$dependencies where rdb$depended_on_name = 'F_BUMP'"),
                CultureInfo.InvariantCulture));

        foreach (string statement in (string[])
                 [
                     "select * from p_sub",
                     "select f_subf() from rdb$database",
                     "select id, n from t_subf",
                     "select pk4.pub() from rdb$database",
                 ])
        {
            string before = await restored.StateAsync();
            (FirebirdCheckResult check, _) = await restored.RunCheckedAsync(statement);
            string after = await restored.StateAsync();

            if (check.Refusal != FirebirdRefusal.Reaches || after != before)
            {
                failures.Add(statement + ": the check said " + check.Refusal + ", state " + before + " -> " + after);
            }
        }

        failures.Should().BeEmpty(string.Join("\n", failures));
    }

    [FirebirdFact]
    public async Task A_view_whose_column_is_an_expression_is_judged_by_the_view()
    {
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "expressions",
            "create view v_sum (n) as select id + 1 from t",
            "create view v_count (n) as select count(*) from t",
            "create view v_upper (s) as select upper('x') from rdb$database",
            "create view v_name (s) as select upper(name) from t",
            "create view v_call (n) as select f_bump() + 1 from rdb$database");
        List<string> failures = [];

        foreach (string statement in (string[]) ["select n from v_sum", "select * from v_count", "select s from v_name"])
        {
            (FirebirdCheckResult check, string? error) = await probe.RunCheckedAsync(statement);

            if (!check.Allowed || error is not null)
            {
                failures.Add(statement + ": " + check.Message + " " + error);
            }
        }

        // Only the check's answer: Firebird 3.0.14 gives a column of upper() of a literal no length, and then cannot read its own view for any client.
        (FirebirdCheckResult literal, _) = await probe.RunCheckedAsync("select s from v_upper");
        (FirebirdCheckResult call, _) = await probe.RunCheckedAsync("select n from v_call");

        failures.Should().BeEmpty(string.Join("\n", failures));
        literal.Allowed.Should().BeTrue();
        call.Refusal.Should().Be(FirebirdRefusal.Reaches);
    }

    [FirebirdFact]
    public async Task Reading_a_table_collects_none_of_its_garbage()
    {
        // Cleaning up an old version of a row works out the keys its indexes had for it, and an expression index runs its expression to do that.
        ProbeDatabase probe = await ProbeDatabase.CreateWithAsync(
            server,
            "garbage",
            "create function f_key (a int) returns int as declare x bigint; begin x = gen_id(s1, 1); return a; end",
            "create table g (id int, a int)",
            "create index g_key on g computed by (f_key(a))",
            "execute block as declare i int = 0; begin while (i < 300) do begin insert into g values (:i, :i); i = i + 1; end end",
            "update g set a = a + 1000");

        const string Sequence = "select gen_id(s1, 0) from rdb$database";
        long before = Convert.ToInt64(await FirebirdServer.ScalarAsync(probe.Database.Observer, Sequence), CultureInfo.InvariantCulture);

        (FirebirdCheckResult check, string? error) = await probe.RunCheckedAsync("select id, a from g");

        check.Allowed.Should().BeTrue();
        error.Should().BeNull();
        long after = Convert.ToInt64(await FirebirdServer.ScalarAsync(probe.Database.Observer, Sequence), CultureInfo.InvariantCulture);
        after.Should().Be(before);

        // Anti-vacuity: the old versions were there, and a connection that collects garbage runs the index's function on them.
        await FirebirdServer.ScalarAsync(probe.Database.Owner, "select count(a) from g");
        long collected = Convert.ToInt64(await FirebirdServer.ScalarAsync(probe.Database.Observer, Sequence), CultureInfo.InvariantCulture);
        collected.Should().BeGreaterThan(before);
    }

    /// <summary>The database under a host's string that names <paramref name="charset" />.</summary>
    private static FirebirdDatabase Host(ProbeDatabase probe, string charset) =>
        new("host-" + charset, new FbConnectionStringBuilder(probe.Database.Owner) { Charset = charset }.ConnectionString, null);
}

/// <summary>The holes on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultGuardHoleTests(DefaultFirebird server) : GuardHoleTests(server);

/// <summary>The holes on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4GuardHoleTests(Firebird4 server) : GuardHoleTests(server);

/// <summary>The holes on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3GuardHoleTests(Firebird3 server) : GuardHoleTests(server);
