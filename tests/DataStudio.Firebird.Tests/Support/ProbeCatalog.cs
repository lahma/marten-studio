using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>
/// The catalog of the database the Firebird probe ran its statements against, as `RDB$DEPENDENCIES` and its neighbours record it: a sequence `S1`, functions that call
/// it directly and by dynamic SQL, procedures that write, kill and reach another database, views over views, and computed columns.
/// </summary>
internal static class ProbeCatalog
{
    public const int Relation = 0;
    public const int View = 1;
    public const int Computed = 3;
    public const int Validation = 4;
    public const int Procedure = 5;
    public const int Field = 9;
    public const int Sequence = 14;
    public const int Function = 15;
    public const int PackageHeader = 18;
    public const int PackageBody = 19;

    public static FirebirdReachRows Rows { get; } = new(
        [
            new("F_BUMP", Function, "S1", Sequence, null),
            new("P_BUMP", Procedure, "S1", Sequence, null),
            new("P_WRITE", Procedure, "T", Relation, null),
            new("P_AUTON", Procedure, "T", Relation, null),
            new("P_KILL", Procedure, "MON$ATTACHMENTS", Relation, null),
            new("V_BUMP", View, "S1", Sequence, null),
            new("V_NESTED", View, "V_BUMP", View, null),
            new("V_FUNC", View, "F_BUMP", Function, null),
            new("RDB$1", Computed, "S1", Sequence, null),
            new("RDB$2", Computed, "F_BUMP", Function, null),
        ],
        [
            new("T", false, null),
            new("G1", false, null),
            new("C1", false, null),
            new("C2", false, null),
            new("V_BUMP", true, "select gen_id(s1, 1) from rdb$database"),
            new("V_NESTED", true, "select x from v_bump"),
            new("V_FUNC", true, "select f_bump() from rdb$database"),
        ],
        [
            new("T", "ID", "RDB$10"),
            new("T", "NAME", "RDB$11"),
            new("C1", "ID", "RDB$12"),
            new("C1", "N", "RDB$1"),
            new("C2", "ID", "RDB$13"),
            new("C2", "N", "RDB$2"),
            new("V_BUMP", "X", "RDB$14"),
        ],
        [
            new("RDB$1", "(gen_id(s1, 1))"),
            new("RDB$2", "(f_bump())"),
        ],
        [],
        [
            new(FirebirdRoutineKind.Function, "F_BUMP", null, "begin return gen_id(s1, 1); end", false),
            new(FirebirdRoutineKind.Function, "F_DYN", null, "declare x bigint; begin execute statement 'select gen_id(s1, 1) from rdb$database' into x; return x; end", false),
            new(FirebirdRoutineKind.Procedure, "P_BUMP", null, "begin x = next value for s1; suspend; end", false),
            new(FirebirdRoutineKind.Procedure, "P_WRITE", null, "begin insert into t values (1000, 'p_write'); x = 1; suspend; end", false),
            new(FirebirdRoutineKind.Procedure, "P_AUTON", null, "begin in autonomous transaction do insert into t values (2000, 'p_auton'); x = 1; suspend; end", false),
            new(FirebirdRoutineKind.Procedure, "P_KILL", null, "begin delete from mon$attachments where mon$attachment_id = :id; x = 1; suspend; end", false),
            new(FirebirdRoutineKind.Procedure, "P_EXT", null, "begin execute statement 'insert into t values (3000, ''p_ext'')' on external 'localhost:/x.fdb'; x = 1; suspend; end", false),
        ],
        [
            new("RDB$PROFILER", true, null, null),
            new("RDB$TIME_ZONE_UTIL", true, null, null),
            new("RDB$BLOB_UTIL", true, null, null),
        ]);

    public static FirebirdReachMap Map { get; } = FirebirdReach.Close(Rows);
}
