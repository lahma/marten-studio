using System.Data.Common;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>One relation of the database's own user: a table of any kind, or a view.</summary>
internal sealed record FirebirdRelationCatalogRow(
    string Name,
    int Type,
    bool IsView,
    string? ExternalFile,
    string? Comment,
    bool HasPrimaryKey,
    bool? SqlSecurityDefiner = null);

/// <summary>
/// The declared type of a field as the catalog keeps it (<c>RDB$FIELDS</c>), with the character set's and the collation's names resolved.
/// </summary>
internal sealed record FirebirdFieldRow(
    int Type,
    int SubType,
    int Length,
    int Precision,
    int Scale,
    int? CharacterLength,
    string? CharacterSet,
    string? Collation,
    string? DefaultCollation,
    int? SegmentLength,
    IReadOnlyList<(int Lower, int Upper)> Dimensions);

/// <summary>One column of a relation.</summary>
/// <param name="Name">The column.</param>
/// <param name="Position">Its position, from zero.</param>
/// <param name="Field">The domain behind it: one the user named, or the <c>RDB$nn</c> Firebird made for it.</param>
/// <param name="Type">The declared type.</param>
/// <param name="NotNull">Whether the column or its domain refuses null.</param>
/// <param name="ColumnNotNull">Whether the column itself says so.</param>
/// <param name="Default">The column's own default, with its keyword (<c>default 0</c>).</param>
/// <param name="DomainDefault">The domain's default, which holds where the column has none.</param>
/// <param name="ComputedSource">The expression of a computed column, in its parentheses.</param>
/// <param name="Identity">0 for <c>ALWAYS</c>, 1 for <c>BY DEFAULT</c>; null for no identity.</param>
/// <param name="IdentityStart">The identity's first value.</param>
/// <param name="IdentityIncrement">The identity's step.</param>
/// <param name="OwnCollation">The collation the column names over its domain's.</param>
/// <param name="Comment">The column's comment.</param>
/// <param name="NotNullConstraint">The constraint the column's own <c>NOT NULL</c> was declared by.</param>
internal sealed record FirebirdColumnRow(
    string Name,
    int Position,
    string Field,
    FirebirdFieldRow Type,
    bool NotNull,
    bool ColumnNotNull,
    string? Default,
    string? DomainDefault,
    string? ComputedSource,
    int? Identity,
    long? IdentityStart,
    long? IdentityIncrement,
    string? OwnCollation,
    string? Comment,
    string? NotNullConstraint = null);

/// <summary>A constraint that is not a foreign key.</summary>
internal sealed record FirebirdConstraintRow(string Relation, string Name, string Type, string? Index, string? CheckSource);

/// <summary>One index.</summary>
internal sealed record FirebirdIndexRow(
    string Name,
    bool Unique,
    bool Inactive,
    bool Descending,
    double? Selectivity,
    bool ForForeignKey,
    string? Expression,
    string? Condition,
    string? Comment);

/// <summary>One segment of an index, in its order.</summary>
internal sealed record FirebirdSegmentRow(string Index, string Column, double? Selectivity);

/// <summary>One column of one foreign key, with the column it refers to.</summary>
internal sealed record FirebirdForeignKeyRow(
    string Name,
    string Table,
    string LinkedTable,
    string UpdateRule,
    string DeleteRule,
    string Column,
    string LinkedColumn,
    string? Index = null);

/// <summary>
/// The catalog of a Firebird database, read from its <c>RDB$</c> tables in the read-only transaction of a <see cref="FirebirdReader" /> (D58).
/// </summary>
/// <remarks>
/// <para>
/// Values are parameters; no name of the database is written into a statement but the one a sequence's value needs (<see cref="ReadSequenceValueAsync" />), which is
/// quoted. What the database keeps for itself - a system flag, or a name starting <c>RDB$</c>, <c>MON$</c> or <c>SEC$</c> - is never listed.
/// </para>
/// <para>
/// A name is a <c>CHAR</c> column, so it comes back padded: <see cref="Name" /> takes the trailing spaces off and nothing else. A column only a newer server has is chosen
/// by the server's version, never tried.
/// </para>
/// </remarks>
internal static partial class FirebirdCatalogQueries
{
    /// <summary>The longest name any supported version keeps (63 characters from Firebird 4.0; 31 before).</summary>
    private const int LongestName = 63;

    /// <summary>Whether <paramref name="name" /> can be the name of anything, so that a longer one is not there rather than an error of the server's.</summary>
    public static bool CanBeName(string? name) => name is { Length: > 0 and <= LongestName };

    /// <summary>A name as the catalog holds it: the padding of its <c>CHAR</c> column off, everything else - case included - kept.</summary>
    public static string Name(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal).TrimEnd(' ');

    private static string? NameOrNull(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : Name(reader, ordinal);

    private static string? Text(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    // The provider's typed getters convert between the catalog's SMALLINT, INTEGER and BIGINT, which differ from one version and one expression to the next.
    private static int? Number(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    private static long? Long(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static double? Real(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);

    private static bool Flag(DbDataReader reader, int ordinal) => Number(reader, ordinal) is > 0;

    /// <summary>How many characters of a comment the module reads.</summary>
    internal const int CommentLimit = 4000;

    /// <summary>
    /// A comment, read as a string so that a list of thousands takes no round trip per blob: its first <see cref="CommentLimit" /> characters and, of a longer one,
    /// one more, by which a script knows that it does not carry it whole.
    /// </summary>
    private static string Comment(string alias) => "cast(substring(" + alias + ".rdb$description from 1 for 4001) as varchar(4001) character set utf8)";

    /// <summary>The user's own objects only: no system flag, and no name in the database's own prefixes.</summary>
    private static string Own(string alias, string name) =>
        "coalesce(" + alias + ".rdb$system_flag, 0) = 0 and " + alias + "." + name + " not starting with 'RDB$' and " + alias + "." + name + " not starting with 'MON$' and "
        + alias + "." + name + " not starting with 'SEC$'";

    /// <summary>A parameter a name column is compared with: typed wide and in UTF-8, so that no name of a visitor's is cut before it is compared.</summary>
    private static string NameParameter(string parameter) => "cast(" + parameter + " as varchar(255) character set utf8)";

    /// <summary>The name filter and the exact name, each only when there is one; the filter is a substring of any case.</summary>
    private static string Matching(string column, string? filter, string? exact)
    {
        string where = string.Empty;

        if (!string.IsNullOrEmpty(filter))
        {
            where += " and trim(trailing from " + column + ") containing " + NameParameter("@filter");
        }

        if (exact is not null)
        {
            where += " and " + column + " = " + NameParameter("@name");
        }

        return where;
    }

    private static FirebirdReadCommand Bind(FirebirdReadCommand command, string? filter, string? exact)
    {
        if (!string.IsNullOrEmpty(filter))
        {
            command.AddParameter("@filter", filter);
        }

        if (exact is not null)
        {
            command.AddParameter("@name", exact);
        }

        return command;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Relations

    /// <summary>The tables and views, in name order: all that match, at most <paramref name="limit" />.</summary>
    public static Task<List<FirebirdRelationCatalogRow>> ReadRelationsAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        int limit,
        CancellationToken cancellationToken)
    {
        string sql =
            "select r.rdb$relation_name, r.rdb$relation_type, case when r.rdb$view_blr is null then 0 else 1 end, r.rdb$external_file, " + Comment("r") + ", "
            + "case when exists(select 1 from rdb$relation_constraints k where k.rdb$relation_name = r.rdb$relation_name and k.rdb$constraint_type = 'PRIMARY KEY') then 1 else 0 end, "
            + SqlSecurity(session, "r") + " from rdb$relations r where " + Own("r", "rdb$relation_name") + Matching("r.rdb$relation_name", filter, exact)
            + " order by r.rdb$relation_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdRelationCatalogRow(Name(r, 0), Number(r, 1) ?? 0, Flag(r, 2), Text(r, 3), Text(r, 4), Flag(r, 5), Boolean(r, 6)),
            cancellationToken);
    }

    /// <summary>The columns of a field's declared type, for a statement whose field is <c>f</c> and that joins <see cref="TypeJoins" />.</summary>
    private static string TypeColumns =>
        "f.rdb$field_type, f.rdb$field_sub_type, f.rdb$field_length, f.rdb$field_precision, f.rdb$field_scale, f.rdb$character_length, cs.rdb$character_set_name, "
        + "co.rdb$collation_name, cs.rdb$default_collate_name, f.rdb$segment_length, f.rdb$field_name";

    private static string TypeJoins(string collation) =>
        " left join rdb$character_sets cs on cs.rdb$character_set_id = f.rdb$character_set_id"
        + " left join rdb$collations co on co.rdb$character_set_id = f.rdb$character_set_id and co.rdb$collation_id = " + collation;

    /// <summary>Where among <see cref="TypeColumns" /> the collation's name is.</summary>
    private const int CollationAt = 7;

    /// <summary>The number of columns <see cref="TypeColumns" /> selects.</summary>
    private const int TypeWidth = 11;

    private static FirebirdFieldRow Type(DbDataReader r, int at, Dictionary<string, List<(int Lower, int Upper)>> dimensions) =>
        new(
            Number(r, at) ?? 0,
            Number(r, at + 1) ?? 0,
            Number(r, at + 2) ?? 0,
            Number(r, at + 3) ?? 0,
            Number(r, at + 4) ?? 0,
            Number(r, at + 5),
            NameOrNull(r, at + 6),
            NameOrNull(r, at + 7),
            NameOrNull(r, at + 8),
            Number(r, at + 9),
            dimensions.TryGetValue(Name(r, at + 10), out List<(int Lower, int Upper)>? bounds) ? bounds : []);

    /// <summary>The bounds of every array the database declares, by the field that declares it: arrays are rare and their table is small.</summary>
    private static async Task<Dictionary<string, List<(int Lower, int Upper)>>> ReadDimensionsAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        List<(string Field, int Lower, int Upper)> rows = await session.CreateCommand(
                "select d.rdb$field_name, d.rdb$lower_bound, d.rdb$upper_bound from rdb$field_dimensions d order by d.rdb$field_name, d.rdb$dimension").ListAsync(
            static r => (Name(r, 0), Number(r, 1) ?? 1, Number(r, 2) ?? 1),
            cancellationToken).ConfigureAwait(false);

        Dictionary<string, List<(int Lower, int Upper)>> dimensions = new(StringComparer.Ordinal);

        foreach ((string field, int lower, int upper) in rows)
        {
            if (!dimensions.TryGetValue(field, out List<(int Lower, int Upper)>? bounds))
            {
                dimensions[field] = bounds = [];
            }

            bounds.Add((lower, upper));
        }

        return dimensions;
    }

    /// <summary>The columns of one relation, in their order.</summary>
    public static async Task<List<FirebirdColumnRow>> ReadColumnsAsync(FirebirdReadSession session, string relation, CancellationToken cancellationToken)
    {
        Dictionary<string, List<(int Lower, int Upper)>> dimensions = await ReadDimensionsAsync(session, cancellationToken).ConfigureAwait(false);

        string sql =
            "select rf.rdb$field_name, rf.rdb$field_position, rf.rdb$null_flag, f.rdb$null_flag, rf.rdb$default_source, f.rdb$default_source, f.rdb$computed_source, "
            + "rf.rdb$identity_type, g.rdb$initial_value, g.rdb$generator_increment, "
            + "case when rf.rdb$collation_id is not null and rf.rdb$collation_id is distinct from f.rdb$collation_id then co.rdb$collation_name end, "
            + Comment("rf") + ", "
            // The constraint a column's own NOT NULL was declared by, whose name is the user's or the server's.
            + "(select first 1 c.rdb$constraint_name from rdb$relation_constraints c join rdb$check_constraints k on k.rdb$constraint_name = c.rdb$constraint_name "
            + "where c.rdb$relation_name = rf.rdb$relation_name and c.rdb$constraint_type = 'NOT NULL' and k.rdb$trigger_name = rf.rdb$field_name), "
            + TypeColumns
            + " from rdb$relation_fields rf join rdb$fields f on f.rdb$field_name = rf.rdb$field_source"
            + TypeJoins("coalesce(rf.rdb$collation_id, f.rdb$collation_id)")
            + " left join rdb$generators g on g.rdb$generator_name = rf.rdb$generator_name"
            + " where rf.rdb$relation_name = " + NameParameter("@name") + " order by rf.rdb$field_position";

        const int TypeAt = 13;

        return await session.CreateCommand(sql).AddParameter("@name", relation).ListAsync(
            r => new FirebirdColumnRow(
                Name(r, 0),
                Number(r, 1) ?? 0,
                Name(r, TypeAt + TypeWidth - 1),
                Type(r, TypeAt, dimensions),
                Flag(r, 2) || Flag(r, 3),
                Flag(r, 2),
                Text(r, 4),
                Text(r, 5),
                Text(r, 6),
                Number(r, 7),
                Long(r, 8),
                Long(r, 9),
                NameOrNull(r, 10),
                Text(r, 11),
                NameOrNull(r, 12)),
            cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Keys and indexes

    /// <summary>The primary key, unique and check constraints of one relation. A check's text is the source of the trigger Firebird made for it.</summary>
    public static Task<List<FirebirdConstraintRow>> ReadConstraintsAsync(FirebirdReadSession session, string relation, CancellationToken cancellationToken)
    {
        string sql =
            "select c.rdb$relation_name, c.rdb$constraint_name, c.rdb$constraint_type, c.rdb$index_name, "
            + "(select first 1 t.rdb$trigger_source from rdb$check_constraints k join rdb$triggers t on t.rdb$trigger_name = k.rdb$trigger_name and t.rdb$trigger_type = 1 "
            + "where k.rdb$constraint_name = c.rdb$constraint_name) "
            + "from rdb$relation_constraints c where c.rdb$relation_name = " + NameParameter("@name")
            + " and c.rdb$constraint_type in ('PRIMARY KEY', 'UNIQUE', 'CHECK') order by c.rdb$constraint_type desc, c.rdb$constraint_name";

        return session.CreateCommand(sql).AddParameter("@name", relation).ListAsync(
            static r => new FirebirdConstraintRow(Name(r, 0), Name(r, 1), Name(r, 2), NameOrNull(r, 3), Text(r, 4)),
            cancellationToken);
    }

    /// <summary>The indexes of one relation, those of its constraints included.</summary>
    public static Task<List<FirebirdIndexRow>> ReadIndexesAsync(FirebirdReadSession session, string relation, CancellationToken cancellationToken)
    {
        // A partial index is Firebird 5.0's: the column of its condition is in no older catalog.
        string condition = session.IsAtLeast(5) ? "i.rdb$condition_source" : "cast(null as varchar(1))";

        string sql =
            "select i.rdb$index_name, i.rdb$unique_flag, i.rdb$index_inactive, i.rdb$index_type, i.rdb$statistics, i.rdb$foreign_key, i.rdb$expression_source, "
            + condition + ", " + Comment("i")
            + " from rdb$indices i where i.rdb$relation_name = " + NameParameter("@name") + " order by i.rdb$index_name";

        return session.CreateCommand(sql).AddParameter("@name", relation).ListAsync(
            static r => new FirebirdIndexRow(
                Name(r, 0),
                Flag(r, 1),
                Flag(r, 2),
                Flag(r, 3),
                Real(r, 4),
                !r.IsDBNull(5),
                Text(r, 6),
                Text(r, 7),
                Text(r, 8)),
            cancellationToken);
    }

    /// <summary>The segments of the indexes of one relation, each index's in order.</summary>
    public static Task<List<FirebirdSegmentRow>> ReadSegmentsAsync(FirebirdReadSession session, string relation, CancellationToken cancellationToken)
    {
        const string Sql =
            "select s.rdb$index_name, s.rdb$field_name, s.rdb$statistics from rdb$index_segments s join rdb$indices i on i.rdb$index_name = s.rdb$index_name "
            + "where i.rdb$relation_name = ";

        return session.CreateCommand(Sql + NameParameter("@name") + " order by s.rdb$index_name, s.rdb$field_position")
            .AddParameter("@name", relation)
            .ListAsync(static r => new FirebirdSegmentRow(Name(r, 0), Name(r, 1), Real(r, 2)), cancellationToken);
    }

    /// <summary>
    /// The foreign keys, one row per column: all of them, or those <paramref name="touching" /> a relation on either side. In table, key and column order.
    /// </summary>
    public static Task<List<FirebirdForeignKeyRow>> ReadForeignKeysAsync(FirebirdReadSession session, string? touching, CancellationToken cancellationToken)
    {
        string sql =
            "select c.rdb$constraint_name, c.rdb$relation_name, u.rdb$relation_name, x.rdb$update_rule, x.rdb$delete_rule, s.rdb$field_name, p.rdb$field_name, c.rdb$index_name "
            + "from rdb$relation_constraints c "
            + "join rdb$ref_constraints x on x.rdb$constraint_name = c.rdb$constraint_name "
            + "join rdb$relation_constraints u on u.rdb$constraint_name = x.rdb$const_name_uq "
            + "join rdb$index_segments s on s.rdb$index_name = c.rdb$index_name "
            + "join rdb$index_segments p on p.rdb$index_name = u.rdb$index_name and p.rdb$field_position = s.rdb$field_position "
            + "where c.rdb$constraint_type = 'FOREIGN KEY'"
            + (touching is null ? string.Empty : " and (c.rdb$relation_name = " + NameParameter("@name") + " or u.rdb$relation_name = " + NameParameter("@other") + ")")
            + " order by c.rdb$relation_name, c.rdb$constraint_name, s.rdb$field_position";

        FirebirdReadCommand command = session.CreateCommand(sql);

        if (touching is not null)
        {
            command.AddParameter("@name", touching).AddParameter("@other", touching);
        }

        return command.ListAsync(
            static r => new FirebirdForeignKeyRow(Name(r, 0), Name(r, 1), Name(r, 2), Name(r, 3), Name(r, 4), Name(r, 5), Name(r, 6), NameOrNull(r, 7)),
            cancellationToken);
    }

    /// <summary>The columns of every primary key, by table, each key's in order.</summary>
    public static async Task<Dictionary<string, List<string>>> ReadPrimaryKeysAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        List<(string Table, string Column)> rows = await session.CreateCommand(
                "select c.rdb$relation_name, s.rdb$field_name from rdb$relation_constraints c join rdb$index_segments s on s.rdb$index_name = c.rdb$index_name "
                + "where c.rdb$constraint_type = 'PRIMARY KEY' order by c.rdb$relation_name, s.rdb$field_position").ListAsync(
            static r => (Name(r, 0), Name(r, 1)),
            cancellationToken).ConfigureAwait(false);

        Dictionary<string, List<string>> keys = new(StringComparer.Ordinal);

        foreach ((string table, string column) in rows)
        {
            if (!keys.TryGetValue(table, out List<string>? columns))
            {
                keys[table] = columns = [];
            }

            columns.Add(column);
        }

        return keys;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What a definition needs beside the rows above

    /// <summary>The query of a view, as the database keeps it; null where there is no such view or its source was removed.</summary>
    public static async Task<string?> ReadViewSourceAsync(FirebirdReadSession session, string name, CancellationToken cancellationToken)
    {
        List<string?> rows = await session.CreateCommand("select r.rdb$view_source from rdb$relations r where r.rdb$relation_name = " + NameParameter("@name"))
            .AddParameter("@name", name)
            .ListAsync(static r => Text(r, 0), cancellationToken)
            .ConfigureAwait(false);

        return rows.Count > 0 ? rows[0] : null;
    }

    /// <summary>The database's default character set, which a column that declares none has.</summary>
    public static async Task<string?> ReadDefaultCharacterSetAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        List<string?> rows = await session.CreateCommand("select d.rdb$character_set_name from rdb$database d").ListAsync(
            static r => NameOrNull(r, 0),
            cancellationToken).ConfigureAwait(false);

        return rows.Count > 0 ? rows[0] : null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Counts

    /// <summary>How many objects of each kind the database has, by the token the browser counts under.</summary>
    public static Task<List<(string Kind, int Count)>> ReadCountsAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        string relations = "from rdb$relations r where " + Own("r", "rdb$relation_name");

        string sql =
            "select 'tables', count(*) " + relations + " and r.rdb$view_blr is null "
            + "union all select 'views', count(*) " + relations + " and r.rdb$view_blr is not null "
            + "union all select 'functions', (select count(*) from rdb$procedures p where p.rdb$package_name is null and " + Own("p", "rdb$procedure_name") + ") "
            + "+ count(*) from rdb$functions f where f.rdb$package_name is null and " + Own("f", "rdb$function_name")
            + " union all select 'triggers', count(*) from rdb$triggers t where " + Own("t", "rdb$trigger_name")
            + " union all select 'sequences', count(*) from rdb$generators g where " + Own("g", "rdb$generator_name")
            + " union all select 'types', count(*) from rdb$fields d where " + Own("d", "rdb$field_name")
            + " union all select 'packages', count(*) from rdb$packages k where " + Own("k", "rdb$package_name")
            + " union all select 'exceptions', count(*) from rdb$exceptions x where " + Own("x", "rdb$exception_name");

        return session.CreateCommand(sql).ListAsync(static r => (Name(r, 0), Number(r, 1) ?? 0), cancellationToken);
    }
}
