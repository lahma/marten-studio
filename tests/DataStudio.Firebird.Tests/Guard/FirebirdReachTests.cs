using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Guard;

/// <summary>The closure of the reach check (D58) over hand-made rows of the catalog: cycles, depth, packages, what cannot be judged and what is unknown.</summary>
public class FirebirdReachTests
{
    private static FirebirdReachRows Rows(
        IReadOnlyList<FirebirdDependency>? dependencies = null,
        IReadOnlyList<FirebirdRelationRow>? relations = null,
        IReadOnlyList<FirebirdColumnField>? columns = null,
        IReadOnlyList<FirebirdComputedField>? fields = null,
        IReadOnlyList<FirebirdRoutineRow>? routines = null,
        IReadOnlyList<FirebirdPackageRow>? packages = null,
        IReadOnlyList<FirebirdDomainCheck>? domains = null) =>
        new(dependencies ?? [], relations ?? [], columns ?? [], fields ?? [], domains ?? [], routines ?? [], packages ?? []);

    private static FirebirdRoutineRow Function(string name, string? source = "begin return 1; end", bool external = false, string? package = null) =>
        new(FirebirdRoutineKind.Function, name, package, source, external);

    private static FirebirdRoutineRow Procedure(string name, string? source = "begin suspend; end") => new(FirebirdRoutineKind.Procedure, name, null, source, false);

    [Fact]
    public void Every_reason_completes_it_this_view_and_this_column()
    {
        string[] reasons =
        [
            FirebirdWords.ReadsSequence("S"), FirebirdWords.ReadsMonitoringTable("MON$X"), FirebirdWords.UsesSystemPackage("P"), FirebirdWords.ThroughPackage("P"),
            FirebirdWords.ThroughRelation("V"), FirebirdWords.ThroughProcedure("P"), FirebirdWords.ThroughFunction("F"), FirebirdWords.ThroughDomainCheck("D"),
            FirebirdWords.IsExternalTable, FirebirdWords.IsExternal, FirebirdWords.SourceHidden, FirebirdWords.SourceUnreadable, FirebirdWords.SourceCallsGenId,
            FirebirdWords.SourceReadsNextValue, FirebirdWords.RunsDynamicSql, FirebirdWords.RunsOnAnotherDatabase,
        ];

        reasons.Should().OnlyContain(static x => new[] { "reads", "uses", "calls", "runs", "is", "has" }.Contains(x.Split(' ')[0]));

        // A view over a package's function, as a page says it.
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("GP", ProbeCatalog.PackageBody, "S", ProbeCatalog.Sequence, null),
                new("GV", ProbeCatalog.View, "GF", ProbeCatalog.Function, "GP"),
            ],
            relations: [new("GV", true, "select gp.gf() from rdb$database")],
            packages: [new("GP", false, "begin function gf returns int; end", "begin function gf returns int as begin return gen_id(s, 1); end end")]));

        FirebirdWords.RowsNotShown("GV", map.OfRelation("GV").Reason, cannotJudge: false)
            .Should().Be("The rows of GV are not shown: it uses the package GP, which changes the database even in a read-only transaction.");
    }

    [Fact]
    public void A_name_the_map_does_not_know_is_safe()
    {
        FirebirdReachMap map = FirebirdReach.Close(FirebirdReachRows.Empty);

        map.OfRelation("T").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfRoutine("F").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfPackage("P").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfColumn("T", "C").Kind.Should().Be(FirebirdReachKind.Safe);
        map.ReachingColumnsOf("T").Should().BeEmpty();
        map.OfRelation("MON$ATTACHMENTS").Kind.Should().Be(FirebirdReachKind.Reaches, "a monitoring table is one whether or not the catalog listed it");
    }

    [Fact]
    public void A_cycle_ends_and_what_reaches_in_it_reaches_all_of_it()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("P1", ProbeCatalog.Procedure, "P2", ProbeCatalog.Procedure, null),
                new("P2", ProbeCatalog.Procedure, "P1", ProbeCatalog.Procedure, null),
                new("P2", ProbeCatalog.Procedure, "S", ProbeCatalog.Sequence, null),
                new("Q1", ProbeCatalog.Procedure, "Q2", ProbeCatalog.Procedure, null),
                new("Q2", ProbeCatalog.Procedure, "Q1", ProbeCatalog.Procedure, null),
            ],
            routines: [Procedure("P1"), Procedure("P2"), Procedure("Q1"), Procedure("Q2")]));

        map.OfRoutine("P1").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P2").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("Q1").Kind.Should().Be(FirebirdReachKind.Safe, "a cycle of safe things is safe");
    }

    [Fact]
    public void A_chain_of_any_depth_is_followed()
    {
        const int depth = 500;
        List<FirebirdDependency> dependencies = [new("V0", ProbeCatalog.View, "S", ProbeCatalog.Sequence, null)];
        List<FirebirdRelationRow> relations = [new("V0", true, "select 1 from t")];

        for (int i = 1; i < depth; i++)
        {
            dependencies.Add(new("V" + i, ProbeCatalog.View, "V" + (i - 1), ProbeCatalog.Relation, null));
            relations.Add(new("V" + i, true, "select 1 from t"));
        }

        FirebirdReachMap map = FirebirdReach.Close(Rows(dependencies, relations));

        map.OfRelation("V" + (depth - 1)).Kind.Should().Be(FirebirdReachKind.Reaches);
    }

    [Fact]
    public void A_packaged_routine_is_judged_as_its_package_and_so_is_what_calls_it()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("PKG", ProbeCatalog.PackageBody, "S", ProbeCatalog.Sequence, null),
                new("F", ProbeCatalog.Function, "G", ProbeCatalog.Function, "PKG"),
                new("H", ProbeCatalog.Function, "START_SESSION", ProbeCatalog.Function, "RDB$PROFILER"),
                new("I", ProbeCatalog.Function, "X", ProbeCatalog.Function, "RDB$NEW_ONE"),
                new("J", ProbeCatalog.Function, "DATABASE_VERSION", ProbeCatalog.Function, "RDB$TIME_ZONE_UTIL"),
            ],
            routines: [Function("F"), Function("H"), Function("I"), Function("J"), Function("G", package: "PKG")],
            packages:
            [
                new("PKG", false, "header", "body"),
                new("RDB$PROFILER", true, null, null),
                new("RDB$NEW_ONE", true, null, null),
                new("RDB$TIME_ZONE_UTIL", true, null, null),
                new("RDB$BLOB_UTIL", true, null, null),
            ]));

        map.OfPackage("PKG").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("F").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("H").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("I").Kind.Should().Be(FirebirdReachKind.Reaches, "a later engine's new system package is refused until somebody has read about it");
        map.OfPackage("RDB$NEW_ONE").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("J").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfPackage("RDB$TIME_ZONE_UTIL").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfPackage("RDB$BLOB_UTIL").Kind.Should().Be(FirebirdReachKind.Safe);
    }

    [Theory]
    [InlineData("begin return gen_id (s, 1); end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin return next value for s; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin return rdb$profiler.start_session(); end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin select count(*) from mon$attachments into x; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin execute statement 'x'; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin execute statement 'x' on external 'y'; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin post_event 'order_placed'; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin in autonomous transaction do post_event 'order_placed'; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin return 'post_event'; /* post_event */ end", nameof(FirebirdReachKind.Safe))]
    [InlineData("begin alter session reset; end", nameof(FirebirdReachKind.Reaches))]
    // The server reads a number that runs into a word; what follows it is still looked at.
    [InlineData("begin if (1=1then) x = 1; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin if (1=1) then if (1=1then alter session reset; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin x = 'open; alter session reset; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin x = 1;\0 alter session reset; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin insert into g values (1); end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin Update g set id = 1; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin delete from g; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin merge into g using t on (g.id = t.id) when matched then delete; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin update or insert into g values (1) matching (id); end", nameof(FirebirdReachKind.CannotJudge))]
    // Locks rows and writes none: refused all the same, by the word.
    [InlineData("begin for select id from t for update into x do suspend; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin if (inserting or updating or deleting) then x = 'insert'; /* merge */ end", nameof(FirebirdReachKind.Safe))]
    [InlineData("begin x = \"INSERT\" + last_update; end", nameof(FirebirdReachKind.Safe))]
    // What can change state says more than what cannot be judged, in either order.
    [InlineData("begin insert into g values (gen_id(s, 1)); end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin post_event 'e'; update g set id = 1; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin delete from mon$statements; end", nameof(FirebirdReachKind.Reaches))]
    [InlineData("begin return 'open; end", nameof(FirebirdReachKind.CannotJudge))]
    [InlineData("begin return 'gen_id(s, 1)'; /* next value */ end", nameof(FirebirdReachKind.Safe))]
    [InlineData(null, nameof(FirebirdReachKind.CannotJudge))]
    public void A_source_is_scanned_whatever_the_catalog_records(string? source, string expected)
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(routines: [Function("F", source)]));

        map.OfRoutine("F").Kind.ToString().Should().Be(expected);
    }

    [Fact]
    public void Every_name_of_a_source_is_a_use_of_what_has_it_where_the_catalog_records_no_dependency()
    {
        // As a restored Firebird 3 or 4 database has them: what a declared sub-routine calls is in no dependency.
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            relations: [new("T_SUBF", false, null), new("T_OTHER", false, null), new("V_BUMP", true, "select gen_id(s, 1) from rdb$database"), new("MON$ATTACHMENTS", false, null)],
            columns: [new("T_SUBF", "N", "RDB$1")],
            fields: [new("RDB$1", "(f_subf())")],
            domains: [new("D_BUMP", "check (f_bump() > 0)")],
            routines:
            [
                Function("F_BUMP", "begin return gen_id(s, 1); end"),
                Procedure("P_SUB", "declare procedure q returns (y int) as begin y = f_bump(); suspend; end begin select y from q into x; suspend; end"),
                Function("F_SUBF", "declare function q returns int as begin return F_Bump(); end begin return q(); end"),
                Procedure("P_VIEW", "begin select x from v_bump into y; suspend; end"),
                Procedure("P_DOMAIN", "declare v d_bump; begin v = 1; suspend; end"),
                Procedure("P_PACKAGE", "begin y = pk4.pub(); suspend; end"),
                Procedure("P_PROCEDURE", "begin execute procedure p_sub; suspend; end"),
                Procedure("P_QUOTED", "begin y = \"F_BUMP\"(); suspend; end"),
                Procedure("P_OTHER_CASE", "begin y = \"f_bump\"(); suspend; end"),
                Procedure("P_SAFE", "begin for select x_bump from t_other into y do y = 'f_bump'; suspend; end"),
                Procedure("P_TABLE", "begin select id from t_subf into y; suspend; end"),
            ],
            packages: [new("PK4", false, "function pub returns bigint;", "function pub returns bigint as declare function q returns bigint as begin return f_bump(); end begin return q(); end")]));

        map.OfRoutine("P_SUB").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "calls the function F_BUMP"));
        map.OfRoutine("F_SUBF").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfColumn("T_SUBF", "N").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfPackage("PK4").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P_VIEW").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "uses V_BUMP"));
        map.OfRoutine("P_DOMAIN").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "runs the check of the domain D_BUMP"));
        map.OfRoutine("P_PACKAGE").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "uses the package PK4"));
        map.OfRoutine("P_PROCEDURE").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P_QUOTED").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P_OTHER_CASE").Kind.Should().Be(FirebirdReachKind.Safe, "a quoted name is its own case");
        map.OfRoutine("P_SAFE").Kind.Should().Be(FirebirdReachKind.Safe, "a name nothing has, a literal and a table none of whose columns reaches add nothing");
        map.OfRoutine("P_TABLE").Kind.Should().Be(FirebirdReachKind.Reaches, "a table's name is a use of any of its columns, as a dependency on it is");
    }

    [Fact]
    public void What_the_catalog_records_gives_the_reason_before_a_name_of_the_source_does()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("P", ProbeCatalog.Procedure, "USED", ProbeCatalog.Procedure, null),
                new("USED", ProbeCatalog.Procedure, "DEEPER", ProbeCatalog.Procedure, null),
                new("DEEPER", ProbeCatalog.Procedure, "S", ProbeCatalog.Sequence, null),
            ],
            relations: [new("N", true, "select gen_id(s, 1) from rdb$database")],
            routines: [Procedure("P", "begin n = 1; execute procedure used; suspend; end"), Procedure("USED"), Procedure("DEEPER")]));

        map.OfRoutine("P").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "calls the procedure USED"));
    }

    [Fact]
    public void A_source_that_writes_says_why_and_so_does_what_uses_it()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            relations: [new("V", true, "select f() from rdb$database")],
            routines: [Function("F", "begin insert into g values (1); return 1; end")]));

        map.OfRoutine("F").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.CannotJudge, FirebirdWords.SourceWrites));
        map.OfRelation("V").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.CannotJudge, "calls the function F"));
    }

    [Fact]
    public void A_views_column_that_is_an_expression_is_judged_by_its_view()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            relations:
            [
                new("T", false, null),
                new("V_SUM", true, "select c + 1 from plain"),
                new("V_HIDDEN", true, null),
                new("V_OF_T", true, "select n from t"),
            ],
            columns: [new("V_SUM", "N", "RDB$1"), new("V_HIDDEN", "N", "RDB$2"), new("T", "N", "RDB$3"), new("V_OF_T", "N", "RDB$3")],
            fields: [new("RDB$1", null), new("RDB$2", null), new("RDB$3", null)]));

        map.OfRelation("V_SUM").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfColumn("V_SUM", "N").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfRelation("V_HIDDEN").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.CannotJudge, "has no source in the catalog"));
        map.OfColumn("T", "N").Kind.Should().Be(FirebirdReachKind.CannotJudge, "a table's computed column with no source is a hidden one");
        map.OfRelation("V_OF_T").Kind.Should().Be(FirebirdReachKind.CannotJudge);
    }

    [Fact]
    public void What_is_external_cannot_be_judged_and_neither_can_what_uses_it_while_what_reaches_stays_worse()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("V", ProbeCatalog.View, "EXT", ProbeCatalog.Function, null),
                new("W", ProbeCatalog.View, "V", ProbeCatalog.Relation, null),
                new("B", ProbeCatalog.View, "EXT", ProbeCatalog.Function, null),
                new("B", ProbeCatalog.View, "S", ProbeCatalog.Sequence, null),
            ],
            relations: [new("V", true, "select ext() from t"), new("W", true, "select x from v"), new("B", true, "select 1 from t")],
            routines: [Function("EXT", null, external: true)]));

        map.OfRoutine("EXT").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("V").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("W").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("B").Kind.Should().Be(FirebirdReachKind.Reaches);
    }

    [Fact]
    public void A_table_with_a_reaching_column_is_safe_as_a_whole_and_what_depends_on_it_reaches()
    {
        FirebirdReachMap map = ProbeCatalog.Map;

        map.OfRelation("C1").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfColumn("C1", "N").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfColumn("C1", "ID").Kind.Should().Be(FirebirdReachKind.Safe);
        map.ReachingColumnsOf("C1").Keys.Should().Equal("N");

        // Conservative on purpose: whatever column the row names.
        FirebirdReachMap dependent = FirebirdReach.Close(ProbeCatalog.Rows with
        {
            Dependencies = [.. ProbeCatalog.Rows.Dependencies, new("V_C1", ProbeCatalog.View, "C1", ProbeCatalog.Relation, null)],
            Relations = [.. ProbeCatalog.Rows.Relations, new("V_C1", true, "select id from c1")],
        });

        dependent.OfRelation("V_C1").Kind.Should().Be(FirebirdReachKind.Reaches);
    }

    [Fact]
    public void A_view_whose_own_columns_field_reaches_reaches()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            relations: [new("V", true, "select 1 from t")],
            columns: [new("V", "X", "RDB$1")],
            fields: [new("RDB$1", "gen_id(s, 1)")]));

        map.OfRelation("V").Kind.Should().Be(FirebirdReachKind.Reaches);
    }

    [Fact]
    public void A_domains_check_reaches_what_makes_a_value_of_the_domain_and_not_what_reads_a_column_of_it()
    {
        // As the catalog has it: the check depends as type 4, and what declares or casts to the domain depends on it as type 9.
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies:
            [
                new("D_FUN", ProbeCatalog.Validation, "F_BUMP", ProbeCatalog.Function, null),
                new("F_BUMP", ProbeCatalog.Function, "S", ProbeCatalog.Sequence, null),
                new("D_OUTER", ProbeCatalog.Validation, "D_FUN", ProbeCatalog.Field, null),
                new("P_PARAMETER", ProbeCatalog.Procedure, "D_FUN", ProbeCatalog.Field, null),
                new("P_OUTER", ProbeCatalog.Procedure, "D_OUTER", ProbeCatalog.Field, null),
                new("PKG", ProbeCatalog.PackageBody, "D_FUN", ProbeCatalog.Field, null),
                new("RDB$1", ProbeCatalog.Computed, "D_FUN", ProbeCatalog.Field, null),
                new("V", ProbeCatalog.View, "D_FUN", ProbeCatalog.Field, null),
            ],
            relations: [new("T", false, null), new("C", false, null), new("V", true, "select cast(1 as d_fun) from rdb$database")],
            columns: [new("T", "V", "D_FUN"), new("C", "N", "RDB$1")],
            fields: [new("RDB$1", "(cast(1 as d_fun))")],
            domains: [new("D_FUN", "check (f_bump() > 0)"), new("D_OUTER", "check (cast(value as d_fun) > 0)")],
            routines: [Function("F_BUMP", "begin return gen_id(s, 1); end"), Procedure("P_PARAMETER"), Procedure("P_OUTER")],
            packages: [new("PKG", false, "header", "body")]));

        map.OfDomain("D_FUN").Should().Be(new FirebirdReachVerdict(FirebirdReachKind.Reaches, "runs the check of the domain D_FUN"));
        map.OfDomain("D_OUTER").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P_PARAMETER").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfRoutine("P_OUTER").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfPackage("PKG").Kind.Should().Be(FirebirdReachKind.Reaches);
        map.OfColumn("C", "N").Kind.Should().Be(
            FirebirdReachKind.Reaches, "a computed column that casts to the domain is refused, though no version runs the check when the column is read");
        map.OfRelation("V").Kind.Should().Be(FirebirdReachKind.Reaches);

        // Reading a stored column of the domain evaluates nothing.
        map.OfRelation("T").Kind.Should().Be(FirebirdReachKind.Safe);
        map.OfColumn("T", "V").Kind.Should().Be(FirebirdReachKind.Safe);
        map.ReachingColumnsOf("T").Should().BeEmpty();
    }

    [Theory]
    [InlineData("check (value > 0)", nameof(FirebirdReachKind.Safe))]
    [InlineData("check (gen_id(s, 1) > 0)", nameof(FirebirdReachKind.Reaches))]
    [InlineData(null, nameof(FirebirdReachKind.CannotJudge))]
    public void A_domains_check_is_scanned_as_every_source_is(string? source, string expected)
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(domains: [new("D", source)]));

        map.OfDomain("D").Kind.ToString().Should().Be(expected);
    }

    [Fact]
    public void An_external_table_cannot_be_judged_and_neither_can_what_reads_it()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(
            dependencies: [new("V", ProbeCatalog.View, "EXT_T", ProbeCatalog.Relation, null)],
            relations: [new("EXT_T", false, null, IsExternalFile: true), new("V", true, "select a from ext_t"), new("T", false, null)]));

        map.OfRelation("EXT_T").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("V").Kind.Should().Be(FirebirdReachKind.CannotJudge);
        map.OfRelation("T").Kind.Should().Be(FirebirdReachKind.Safe);
    }

    [Fact]
    public void Of_a_procedure_and_a_function_of_one_name_the_worse_answers()
    {
        FirebirdReachMap map = FirebirdReach.Close(Rows(routines: [Procedure("X"), Function("X", "begin return gen_id(s, 1); end")]));

        map.OfRoutine("X").Kind.Should().Be(FirebirdReachKind.Reaches);
    }
}
