namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The statements the Firebird console has of its own: the examples of the idle page, and the one read of the monitoring tables that says what a visitor's
/// statement read.
/// </summary>
/// <remarks>
/// <b>Every example runs on Firebird 3, 4 and 5</b> and reads system tables alone, so that it answers on any database; each passes the statement check. None reads a table's
/// size: Firebird keeps none that a plain read can say.
/// </remarks>
internal static class FirebirdConsoleStatements
{
    /// <summary>
    /// What the monitoring read starts with, so that it leaves itself out of what it counts. A comment of this text at the start of a visitor's statement only leaves that
    /// statement's own figures out.
    /// </summary>
    internal const string MonitoringMark = "/* studio:statement-reads */";

    /// <summary>The position of the table's name among the columns of <see cref="Reads" />.</summary>
    internal const int ReadsTable = 0;

    /// <summary>The position of the records read one after another.</summary>
    internal const int ReadsSequential = 1;

    /// <summary>The position of the records read through an index.</summary>
    internal const int ReadsIndexed = 2;

    /// <summary>The position of the statement's page fetches.</summary>
    internal const int ReadsFetches = 3;

    /// <summary>The position of the statement's page reads from disk.</summary>
    internal const int ReadsPages = 4;

    /// <summary>The position of the whole explained plan, in <see cref="ReadsWithPlan" /> alone.</summary>
    internal const int ReadsPlan = 5;

    private const string Columns =
        "select trim(trailing from t.mon$table_name), r.mon$record_seq_reads, r.mon$record_idx_reads, io.mon$page_fetches, io.mon$page_reads";

    private const string Source =
        " from mon$statements st "
        + "join mon$io_stats io on io.mon$stat_id = st.mon$stat_id and io.mon$stat_group = 3 "
        + "left join mon$table_stats t on t.mon$stat_id = st.mon$stat_id and t.mon$stat_group = 3 "
        + "left join mon$record_stats r on r.mon$stat_id = t.mon$record_stat_id and r.mon$stat_group = t.mon$stat_group "
        + "where st.mon$attachment_id = current_connection and st.mon$sql_text not starting with '" + MonitoringMark + "' "
        + "order by 1";

    /// <summary>
    /// What the statements of this connection read, this one aside: one row for each table, and one with no table for a statement that read none. The caller has disposed
    /// every other command of its own first, so what is left is the visitor's statement, still prepared.
    /// </summary>
    internal const string Reads = MonitoringMark + " " + Columns + Source;

    /// <summary><see cref="Reads" /> and the whole explained plan, which the provider cuts at about 8,000 characters.</summary>
    internal const string ReadsWithPlan = MonitoringMark + " " + Columns + ", st.mon$explained_plan" + Source;

    /// <summary>
    /// What asks the server to hand a column's values over in a form the provider can read, and nothing for a column it reads as it is. It changes how this one
    /// connection is answered and nothing else, and servers know it from 4.0.
    /// </summary>
    /// <remarks>
    /// The provider fails for a time stored with an offset (<c>+02:00</c>), for a number past .NET's <see cref="decimal" /> and for a <c>VARCHAR(16) CHARACTER SET OCTETS</c>
    /// of other than 16 bytes, which it takes for a UUID; it drops the zeros a <c>NUMERIC</c> ends in. As text each value is what the server writes, which is also what the
    /// row browser shows. <b>A number the statement worked out</b> (<c>1.50 * 2</c>, <c>abs(PRICE)</c>) is a <c>DECIMAL</c> to the provider and an integer of some size
    /// with a scale to the server, whose binding of <c>DECIMAL</c> leaves it as it is: so a <c>DECIMAL</c> asks for every integer too.
    /// </remarks>
    /// <param name="typeName">The type as the provider names it.</param>
    /// <param name="type">What the provider reads it as.</param>
    internal static IReadOnlyList<string> Bindings(string typeName, Type type) => typeName switch
    {
        "TIME WITH TIME ZONE" or "TIMESTAMP WITH TIME ZONE" => ["set bind of time zone to varchar"],
        "NUMERIC" => ["set bind of numeric to varchar"],
        "DECIMAL" =>
        [
            "set bind of decimal to varchar", "set bind of smallint to varchar", "set bind of integer to varchar", "set bind of bigint to varchar",
            "set bind of int128 to varchar",
        ],
        "INT128" => ["set bind of int128 to varchar"],
        "DECFLOAT" => ["set bind of decfloat to varchar"],
        _ when type == typeof(Guid) => ["set bind of varbinary(16) to varbinary(17)"],
        _ => [],
    };

    /// <summary>The idle console's examples: what each demonstrates, the text, and no alias.</summary>
    internal static IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples { get; } =
    [
        (
            "Tables by record formats",
            "select trim(rdb$relation_name) as table_name, rdb$format as record_formats from rdb$relations "
            + "where coalesce(rdb$system_flag, 0) = 0 and rdb$view_blr is null order by rdb$format desc, 1",
            null),
        (
            "Indexes with the worst selectivity",
            "select first 20 trim(rdb$index_name) as index_name, trim(rdb$relation_name) as table_name, rdb$statistics as selectivity from rdb$indices "
            + "where coalesce(rdb$system_flag, 0) = 0 and rdb$statistics > 0 order by rdb$statistics desc, 1",
            null),
        (
            "Foreign keys",
            "select trim(c.rdb$relation_name) as table_name, trim(c.rdb$constraint_name) as foreign_key, trim(u.rdb$relation_name) as referenced_table "
            + "from rdb$relation_constraints c "
            + "join rdb$ref_constraints r on r.rdb$constraint_name = c.rdb$constraint_name "
            + "join rdb$relation_constraints u on u.rdb$constraint_name = r.rdb$const_name_uq "
            + "where c.rdb$constraint_type = 'FOREIGN KEY' order by 1, 2",
            null),
        (
            "Triggers of the tables",
            "select trim(rdb$relation_name) as table_name, trim(rdb$trigger_name) as trigger_name, coalesce(rdb$trigger_inactive, 0) as inactive from rdb$triggers "
            + "where coalesce(rdb$system_flag, 0) = 0 and rdb$relation_name is not null order by 1, 2",
            null),
        (
            "Tables and their columns",
            "select trim(f.rdb$relation_name) as table_name, f.rdb$field_position + 1 as column_number, trim(f.rdb$field_name) as column_name "
            + "from rdb$relation_fields f join rdb$relations t on t.rdb$relation_name = f.rdb$relation_name "
            + "where coalesce(t.rdb$system_flag, 0) = 0 and t.rdb$view_blr is null order by 1, 2",
            null),
    ];
}
