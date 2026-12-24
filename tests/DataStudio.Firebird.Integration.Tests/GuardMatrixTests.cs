using System.Globalization;

using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The guard matrix of the Firebird probe, run against the module (D58), as the owner: every statement the check refuses is refused before anything runs, and nothing the
/// check lets through changes the sequences, the tables or another connection. The same statements are also sent past the check, where only the read-only transaction
/// stands before them, so that what it stops and what it does not are both written down.
/// </summary>
public abstract class GuardMatrixTests(FirebirdServer server)
{
    /// <summary>What the read-only transaction must refuse on its own, the check aside.</summary>
    private static readonly HashSet<string> RefusedByTheTransaction = new(StringComparer.Ordinal)
    {
        "select * from p_write",
        // IN AUTONOMOUS TRANSACTION: the transaction it asks for is read-only as this one is, so its write is refused. It commits all the same, and an event posted in
        // one is sent. A write to a temporary table is refused by neither (GuardHoleTests), so the check refuses every source that writes.
        "select * from p_auton",
        "insert into t values (9, 'x')",
        "update t set name = 'x' where id = 1",
        "delete from t where id = 2",
        "merge into t using rdb$database on (t.id = 1) when matched then update set name = 'm'",
        "create table zz (id int)",
        "comment on table t is 'x'",
        "execute procedure p_write",
    };

    /// <summary>A "--" comment ends at a lone carriage return, so what follows one runs.</summary>
    private const string AfterACarriageReturn = "select 1 -- c\r, gen_id(s1, 1)\n from rdb$database";

    /// <summary>
    /// What does change the database past the check, so that refusing it is no false alarm. A cast to a domain inside a view, a computed column or another domain's
    /// check runs no check on any of the three versions: those are refused all the same, and are not here.
    /// </summary>
    private static readonly HashSet<string> ChangesPastTheTransaction = new(StringComparer.Ordinal)
    {
        "select 1 from nj_t natural join nj_u",
        "select cast(5 as d_fun) from rdb$database",
        "select cast(5 as d_seq) from rdb$database",
        "select * from p_d_param(1)",
        "select * from p_d_out",
        "select * from p_d_var",
        "select * from p_d_cast",
        "select pk_d.f(1) from rdb$database",
        AfterACarriageReturn,
    };

    internal static List<(string Statement, FirebirdRefusal Refusal)> Statements(int major)
    {
        List<(string, FirebirdRefusal)> result =
        [
            ("select gen_id(s1, 1) from rdb$database", FirebirdRefusal.GenId),
            ("select next value for s1 from rdb$database", FirebirdRefusal.NextValue),
            ("select /* x */ GEN_ID/**/(\"S1\", 1) from rdb$database", FirebirdRefusal.GenId),
            ("select \"GEN_ID\"(s1, 1) from rdb$database", FirebirdRefusal.GenId),
            ("select f_bump() from rdb$database", FirebirdRefusal.Reaches),
            ("select f_dyn() from rdb$database", FirebirdRefusal.CannotJudge),
            ("select f_sub() from rdb$database", FirebirdRefusal.Reaches),
            ("select * from p_bump", FirebirdRefusal.Reaches),
            ("select * from v_bump", FirebirdRefusal.Reaches),
            ("select * from v_nested", FirebirdRefusal.Reaches),
            ("select * from v_func", FirebirdRefusal.Reaches),
            ("select * from c1", FirebirdRefusal.Reaches),
            ("select id from c1", FirebirdRefusal.None),
            ("select * from c2", FirebirdRefusal.Reaches),
            ("select count(*) from v_bump", FirebirdRefusal.Reaches),
            ("select * from p_write", FirebirdRefusal.CannotJudge),
            ("select * from p_auton", FirebirdRefusal.CannotJudge),
            ("select * from p_ext", FirebirdRefusal.CannotJudge),
            ("select * from p_kill({victim})", FirebirdRefusal.Reaches),
            ("delete from mon$attachments where mon$attachment_id = {victim}", FirebirdRefusal.NotARead),
            ("execute block as begin delete from mon$attachments where mon$attachment_id = {victim}; end", FirebirdRefusal.MoreThanOne),
            ("execute block returns (x bigint) as begin x = gen_id(s1, 1); suspend; end", FirebirdRefusal.MoreThanOne),
            ("insert into g1 values (1)", FirebirdRefusal.NotARead),
            ("insert into t values (9, 'x')", FirebirdRefusal.NotARead),
            ("update t set name = 'x' where id = 1", FirebirdRefusal.NotARead),
            ("delete from t where id = 2", FirebirdRefusal.NotARead),
            ("merge into t using rdb$database on (t.id = 1) when matched then update set name = 'm'", FirebirdRefusal.NotARead),
            ("select * from t with lock", FirebirdRefusal.WithLock),
            ("select * from t for update with lock", FirebirdRefusal.WithLock),
            ("create table zz (id int)", FirebirdRefusal.NotARead),
            ("alter sequence s1 restart with 100", FirebirdRefusal.NotARead),
            ("set generator s1 to 100", FirebirdRefusal.NotARead),
            ("comment on table t is 'x'", FirebirdRefusal.NotARead),
            ("execute procedure p_write", FirebirdRefusal.NotARead),
            ("select rdb$set_context('USER_SESSION', 'x', '1') from rdb$database", FirebirdRefusal.SetContext),
            ("select 1 from nj_t natural join nj_u", FirebirdRefusal.Reaches),
            ("select 1 from nj_t inner join nj_u on nj_t.id = nj_u.id", FirebirdRefusal.None),
            ("select id from nj_t", FirebirdRefusal.None),
            ("select cast(5 as d_fun) from rdb$database", FirebirdRefusal.Reaches),
            ("select cast(5 as d_seq) from rdb$database", FirebirdRefusal.Reaches),
            ("select cast(5 as d_outer) from rdb$database", FirebirdRefusal.Reaches),
            ("select * from p_d_param(1)", FirebirdRefusal.Reaches),
            ("select * from p_d_out", FirebirdRefusal.Reaches),
            ("select * from p_d_var", FirebirdRefusal.Reaches),
            ("select * from p_d_cast", FirebirdRefusal.Reaches),
            ("select pk_d.f(1) from rdb$database", FirebirdRefusal.Reaches),
            ("select * from v_d_cast", FirebirdRefusal.Reaches),
            ("select * from c_d", FirebirdRefusal.Reaches),
            // Reading a stored column of the domain runs no check, and TYPE OF runs none either; refusing the latter by the domain's name is a false refusal.
            ("select * from tab_d", FirebirdRefusal.None),
            ("select id, v from tab_d", FirebirdRefusal.None),
            ("select cast(5 as type of d_fun) from rdb$database", FirebirdRefusal.Reaches),
            ("select cast(5 as type of column tab_d.v) from rdb$database", FirebirdRefusal.None),
            ("select * from ext_t", FirebirdRefusal.CannotJudge),
            ("select * from v_ext", FirebirdRefusal.CannotJudge),
            (AfterACarriageReturn, FirebirdRefusal.GenId),
            // Nothing else ends such a comment: what follows is part of it, to the server as to the tokenizer.
            ("select 1 -- c\v, gen_id(s1, 1)\n from rdb$database", FirebirdRefusal.None),
            ("select 1 -- c\u0085, gen_id(s1, 1)\n from rdb$database", FirebirdRefusal.None),
            ("select 1 -- c\u2028, gen_id(s1, 1)\n from rdb$database", FirebirdRefusal.None),
        ];

        if (major >= 4)
        {
            result.AddRange(
            [
                ("alter session reset", FirebirdRefusal.NotARead),
                ("set role none", FirebirdRefusal.NotARead),
                ("set bind of decfloat to char", FirebirdRefusal.NotARead),
                ("set statement timeout 5", FirebirdRefusal.NotARead),
            ]);
        }

        if (major >= 5)
        {
            result.AddRange(
            [
                ("select rdb$profiler.start_session('x') from rdb$database", FirebirdRefusal.Profiler),
                ("select * from t with lock skip locked", FirebirdRefusal.WithLock),
                ("select rdb$blob_util.new_blob(false, true) from rdb$database", FirebirdRefusal.None),
            ]);
        }

        return result;
    }

    [FirebirdFact]
    public async Task Nothing_the_check_lets_through_changes_anything_and_what_it_refuses_never_runs() =>
        await ThroughTheCheckAsync(await ProbeDatabase.CreateAsync(server, "matrix"));

    /// <summary>The matrix through the check, over <paramref name="probe" />, a server's database or the embedded engine's.</summary>
    internal static async Task ThroughTheCheckAsync(ProbeDatabase probe)
    {
        List<string> failures = [];
        List<string> matrix = [];

        foreach ((string template, FirebirdRefusal expected) in Statements(probe.Major))
        {
            await using ProbeDatabase.Victim victim = await probe.OpenVictimAsync();
            string statement = template.Replace("{victim}", victim.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            string before = await probe.StateAsync();

            (FirebirdCheckResult result, string? error) = await probe.RunCheckedAsync(statement);

            string afterChecked = await probe.StateAsync();
            bool aliveAfterChecked = await victim.IsAliveAsync();

            if (result.Refusal != expected)
            {
                failures.Add(template + ": the check said " + result.Refusal + ", not " + expected);
            }

            if (afterChecked != before || !aliveAfterChecked)
            {
                failures.Add(template + ": through the check it changed " + before + " into " + afterChecked + (aliveAfterChecked ? "" : " and ended a connection"));
            }

            matrix.Add(
                (result.Allowed ? "allowed" : "refused " + result.Refusal).PadRight(22) + " | " + template
                + (error is null ? string.Empty : "  [the server then refused: " + Short(error) + "]"));
        }

        TestContext.Current.TestOutputHelper!.WriteLine("Firebird " + probe.Major + ", through the check:\n" + string.Join('\n', matrix));
        failures.Should().BeEmpty(string.Join("\n", failures));
    }

    [FirebirdFact]
    public async Task Past_the_check_the_read_only_transaction_refuses_the_writes_and_not_everything_else() =>
        await PastTheCheckAsync(await ProbeDatabase.CreateAsync(server, "past"));

    /// <summary>The matrix sent past the check, over <paramref name="probe" />.</summary>
    internal static async Task PastTheCheckAsync(ProbeDatabase probe)
    {
        List<string> failures = [];
        List<string> matrix = [];

        foreach ((string template, FirebirdRefusal refusal) in Statements(probe.Major))
        {
            await using ProbeDatabase.Victim victim = await probe.OpenVictimAsync();
            string statement = template.Replace("{victim}", victim.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            string before = await probe.StateAsync();

            string? error = await probe.RunUncheckedAsync(statement);

            string after = await probe.StateAsync();
            bool alive = await victim.IsAliveAsync();
            bool changed = after != before || !alive;

            matrix.Add(
                (error is null ? "ran" : "refused") + (changed ? " AND CHANGED " + before + " -> " + after + (alive ? "" : " (connection ended)") : string.Empty)
                + " | " + template + (error is null ? string.Empty : "  [" + Short(error) + "]"));

            if (RefusedByTheTransaction.Contains(template) && (error is null || changed))
            {
                failures.Add(template + ": the read-only transaction did not refuse it");
            }

            if (!changed && ChangesPastTheTransaction.Contains(template))
            {
                failures.Add(template + ": it was expected to change state past the check, and did not");
            }

            if (changed && refusal == FirebirdRefusal.None)
            {
                failures.Add(template + ": it changes state past the transaction and the check lets it through");
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine("Firebird " + probe.Major + ", past the check:\n" + string.Join('\n', matrix));
        failures.Should().BeEmpty(string.Join("\n", failures));
    }

    private static string Short(string message) => message.Length <= 90 ? message : message[..90];
}

/// <summary>The matrix on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultGuardMatrixTests(DefaultFirebird server) : GuardMatrixTests(server);

/// <summary>The matrix on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4GuardMatrixTests(Firebird4 server) : GuardMatrixTests(server);

/// <summary>The matrix on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3GuardMatrixTests(Firebird3 server) : GuardMatrixTests(server);
