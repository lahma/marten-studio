using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Guard;

/// <summary>
/// The statement check of the SQL console (D58) over the probe's statements and the plan's rules: what is refused, by which rule, and what runs. A false refusal is
/// acceptable; a false pass is not.
/// </summary>
public class FirebirdStatementCheckTests
{
    private static FirebirdRefusal Check(string statement, bool hasConsoleLogin = false) =>
        FirebirdStatementCheck.Check(statement, ProbeCatalog.Map, hasConsoleLogin).Refusal;

    [Theory]
    // The probe's statements, in its order.
    [InlineData("select gen_id(s1, 1) from rdb$database", nameof(FirebirdRefusal.GenId))]
    [InlineData("select next value for s1 from rdb$database", nameof(FirebirdRefusal.NextValue))]
    [InlineData("select /* x */ GEN_ID/**/(\"S1\", 1) from rdb$database", nameof(FirebirdRefusal.GenId))]
    [InlineData("select \"GEN_ID\"(s1, 1) from rdb$database", nameof(FirebirdRefusal.GenId))]
    [InlineData("select f_bump() from rdb$database", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select f_dyn() from rdb$database", nameof(FirebirdRefusal.CannotJudge))]
    [InlineData("select * from p_bump", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from v_bump", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from v_nested", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from v_func", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from c1", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select id from c1", nameof(FirebirdRefusal.None))]
    [InlineData("select id, n from c1", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from c2", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select count(*) from v_bump", nameof(FirebirdRefusal.Reaches))]
    // P_WRITE and P_AUTON write: the read-only transaction refuses these writes, and not one to a temporary table, so no source that writes is judged.
    [InlineData("select * from p_write", nameof(FirebirdRefusal.CannotJudge))]
    [InlineData("select * from p_auton", nameof(FirebirdRefusal.CannotJudge))]
    [InlineData("select * from p_ext", nameof(FirebirdRefusal.CannotJudge))]
    [InlineData("select * from p_kill(5)", nameof(FirebirdRefusal.Reaches))]
    [InlineData("delete from mon$attachments where mon$attachment_id = 5", nameof(FirebirdRefusal.NotARead))]
    [InlineData("execute block as begin delete from mon$attachments where mon$attachment_id = 5; end", nameof(FirebirdRefusal.MoreThanOne))]
    [InlineData("execute block returns (x bigint) as begin x = gen_id(s1, 1); suspend; end", nameof(FirebirdRefusal.MoreThanOne))]
    [InlineData("insert into g1 values (1)", nameof(FirebirdRefusal.NotARead))]
    [InlineData("insert into t values (9, 'x')", nameof(FirebirdRefusal.NotARead))]
    [InlineData("update t set name = 'x' where id = 1", nameof(FirebirdRefusal.NotARead))]
    [InlineData("delete from t where id = 2", nameof(FirebirdRefusal.NotARead))]
    [InlineData("merge into t using rdb$database on (t.id = 1) when matched then update set name = 'm'", nameof(FirebirdRefusal.NotARead))]
    [InlineData("select * from t with lock", nameof(FirebirdRefusal.WithLock))]
    [InlineData("select * from t for update with lock", nameof(FirebirdRefusal.WithLock))]
    [InlineData("create table zz (id int)", nameof(FirebirdRefusal.NotARead))]
    [InlineData("alter sequence s1 restart with 100", nameof(FirebirdRefusal.NotARead))]
    [InlineData("set generator s1 to 100", nameof(FirebirdRefusal.NotARead))]
    [InlineData("comment on table t is 'x'", nameof(FirebirdRefusal.NotARead))]
    [InlineData("execute procedure p_write", nameof(FirebirdRefusal.NotARead))]
    [InlineData("select rdb$set_context('USER_SESSION', 'x', '1') from rdb$database", nameof(FirebirdRefusal.SetContext))]
    [InlineData("alter session reset", nameof(FirebirdRefusal.NotARead))]
    [InlineData("set role none", nameof(FirebirdRefusal.NotARead))]
    [InlineData("set bind of decfloat to char", nameof(FirebirdRefusal.NotARead))]
    [InlineData("set statement timeout 5", nameof(FirebirdRefusal.NotARead))]
    [InlineData("select rdb$profiler.start_session('x') from rdb$database", nameof(FirebirdRefusal.Profiler))]
    [InlineData("select * from t with lock skip locked", nameof(FirebirdRefusal.WithLock))]
    [InlineData("select rdb$blob_util.new_blob(false, true) from rdb$database", nameof(FirebirdRefusal.None))]
    public void The_probes_statements(string statement, string expected) => Check(statement).ToString().Should().Be(expected, statement);

    [Theory]
    [InlineData("select 1 from rdb$database", nameof(FirebirdRefusal.None))]
    [InlineData("SELECT * FROM T;", nameof(FirebirdRefusal.None))]
    [InlineData("with x as (select id from t) select * from x", nameof(FirebirdRefusal.None))]
    [InlineData("-- a comment\n select * from t", nameof(FirebirdRefusal.None))]
    [InlineData("select 'gen_id(s1,1); delete' from t", nameof(FirebirdRefusal.None))]
    [InlineData("select rdb$time_zone_util.database_version() from rdb$database", nameof(FirebirdRefusal.None))]
    [InlineData("select \"f_bump\" from t", nameof(FirebirdRefusal.None))]
    [InlineData("select * from t where id = ?", nameof(FirebirdRefusal.Parameter))]
    [InlineData("select '?' as \"?\" from t -- ?", nameof(FirebirdRefusal.None))]
    [InlineData("", nameof(FirebirdRefusal.Empty))]
    [InlineData("  -- only a comment", nameof(FirebirdRefusal.Empty))]
    [InlineData("select 1 from t; select 2 from t", nameof(FirebirdRefusal.MoreThanOne))]
    [InlineData("select 1 from t;;", nameof(FirebirdRefusal.MoreThanOne))]
    [InlineData("(select 1 from t)", nameof(FirebirdRefusal.NotARead))]
    [InlineData("\"SELECT\" * from t", nameof(FirebirdRefusal.NotARead))]
    [InlineData("select 'open", nameof(FirebirdRefusal.Unreadable))]
    [InlineData("select 1 from t\0; delete from t", nameof(FirebirdRefusal.Unreadable))]
    [InlineData("select 1 from t union select next value for s1 from t", nameof(FirebirdRefusal.NextValue))]
    [InlineData("select 1 -- x\r, gen_id(s1,1) from rdb$database", nameof(FirebirdRefusal.GenId))]
    [InlineData("select * from \"V_BUMP  \"", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from \"V_BUMP\"", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from mon$statements", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select * from \"MON$DATABASE\"", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select c.* from c1 c", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select N from c1", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select rdb$profiler from rdb$database", nameof(FirebirdRefusal.Profiler))]
    public void The_rules(string statement, string expected) => Check(statement).ToString().Should().Be(expected, statement);

    [Fact]
    public void What_cannot_be_judged_runs_only_on_the_consoles_own_login()
    {
        Check("select f_dyn() from rdb$database", hasConsoleLogin: true).Should().Be(FirebirdRefusal.None);
        Check("select * from p_ext", hasConsoleLogin: true).Should().Be(FirebirdRefusal.None);
        Check("select f_bump() from rdb$database", hasConsoleLogin: true).Should().Be(FirebirdRefusal.Reaches, "a login excuses nothing that is known to reach");
        Check("select gen_id(s1, 1) from rdb$database", hasConsoleLogin: true).Should().Be(FirebirdRefusal.GenId);
    }

    [Theory]
    // A natural join computes the columns both sides have, without naming one.
    [InlineData("select 1 from c1 natural join t", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select 1 from c1 NaTuRaL left join t", nameof(FirebirdRefusal.Reaches))]
    [InlineData("select 1 from c1 join t on c1.id = t.id", nameof(FirebirdRefusal.None))]
    [InlineData("select \"NATURAL\" from c1", nameof(FirebirdRefusal.None))]
    public void A_natural_join_counts_as_naming_every_column(string statement, string expected) => Check(statement).ToString().Should().Be(expected, statement);

    [Fact]
    public void A_name_that_is_a_domain_with_a_reaching_check_is_refused_and_says_so()
    {
        FirebirdReachMap map = FirebirdReach.Close(ProbeCatalog.Rows with { DomainChecks = [new("D_SEQ", "check (gen_id(s1, 1) > 0)")] });

        FirebirdCheckResult result = FirebirdStatementCheck.Check("select cast(5 as d_seq) from rdb$database", map, true);

        result.Refusal.Should().Be(FirebirdRefusal.Reaches);
        result.Message.Should().Be(
            "D_SEQ at character 18 runs the check of the domain D_SEQ, which can change the database even in a read-only transaction. Nothing ran.");
    }

    [Fact]
    public void A_refusal_says_what_was_found_why_and_where()
    {
        FirebirdCheckResult result = FirebirdStatementCheck.Check("select f_bump() from rdb$database", ProbeCatalog.Map, false);

        result.Allowed.Should().BeFalse();
        result.Token.Should().Be("F_BUMP");
        result.Position.Should().Be(7);
        result.Message.Should().Be("F_BUMP at character 8 reads the sequence S1, which can change the database even in a read-only transaction. Nothing ran.");
    }
}
