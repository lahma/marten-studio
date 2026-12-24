using System.Data.Common;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>One trigger: on a table or a view, on the database, or on a DDL statement. <see cref="Table" /> is null for the last two.</summary>
internal sealed record FirebirdTriggerRow(
    string Name,
    string? Table,
    long Type,
    bool Inactive,
    int Position,
    string? Engine,
    string? EntryPoint,
    bool? SqlSecurityDefiner,
    string? Source,
    string? Comment);

/// <summary>A procedure or a function that belongs to no package.</summary>
/// <param name="Name">The routine.</param>
/// <param name="IsFunction">Whether it is a function.</param>
/// <param name="ProcedureType">1 for a selectable procedure, 2 for an executable one.</param>
/// <param name="Engine">The external engine that runs it, for an external routine.</param>
/// <param name="EntryPoint">What the engine or the library calls.</param>
/// <param name="Module">The library of a legacy external function.</param>
/// <param name="Deterministic">Whether a function says it is.</param>
/// <param name="SqlSecurityDefiner">Firebird 4.0's <c>SQL SECURITY</c>; null where the routine names none.</param>
/// <param name="Source">The body, after <c>AS</c>; read only for a definition.</param>
/// <param name="Comment">The comment.</param>
internal sealed record FirebirdRoutineCatalogRow(
    string Name,
    bool IsFunction,
    int ProcedureType,
    string? Engine,
    string? EntryPoint,
    string? Module,
    bool Deterministic,
    bool? SqlSecurityDefiner,
    string? Source,
    string? Comment);

/// <summary>Which way a parameter goes.</summary>
internal enum FirebirdParameterKind
{
    /// <summary>Into the routine.</summary>
    Input,

    /// <summary>A column a procedure returns.</summary>
    Output,

    /// <summary>What a function returns.</summary>
    Return,
}

/// <summary>One parameter of a routine.</summary>
/// <param name="Routine">The routine.</param>
/// <param name="IsFunction">Whether it is a function's.</param>
/// <param name="Kind">Which way it goes.</param>
/// <param name="Position">Its place among those of its kind.</param>
/// <param name="Name">Its name; empty for a function's result.</param>
/// <param name="Field">The domain behind it: one the user named, one Firebird made, or empty for a legacy external function's.</param>
/// <param name="Type">The declared type.</param>
/// <param name="NotNull">Whether it refuses null.</param>
/// <param name="Default">The default, with its keyword.</param>
/// <param name="TypeOfColumn">Whether it is declared <c>TYPE OF</c>.</param>
/// <param name="Relation">For <c>TYPE OF COLUMN</c>: the table.</param>
/// <param name="Column">For <c>TYPE OF COLUMN</c>: the column.</param>
/// <param name="Mechanism">How a legacy external function passes it.</param>
/// <param name="OwnNotNull">Whether the parameter itself says it refuses null, apart from its domain.</param>
/// <param name="OwnCollation">The collation the parameter's declaration named, over its domain's or its column's.</param>
internal sealed record FirebirdParameterRow(
    string Routine,
    bool IsFunction,
    FirebirdParameterKind Kind,
    int Position,
    string Name,
    string Field,
    FirebirdFieldRow Type,
    bool NotNull,
    string? Default,
    bool TypeOfColumn,
    string? Relation,
    string? Column,
    int? Mechanism,
    bool OwnNotNull = false,
    string? OwnCollation = null);

/// <summary>A sequence (a generator).</summary>
internal sealed record FirebirdSequenceRow(string Name, long? InitialValue, long? Increment, string? Comment);

/// <summary>A domain the user named.</summary>
internal sealed record FirebirdDomainRow(
    string Name,
    FirebirdFieldRow Type,
    bool NotNull,
    string? Default,
    string? Check,
    int UsedByColumns,
    string? Comment);

/// <summary>A package; the sources are read only for a definition.</summary>
internal sealed record FirebirdPackageCatalogRow(string Name, bool HasBody, string? Header, string? Body, bool? SqlSecurityDefiner, string? Comment);

/// <summary>An exception.</summary>
internal sealed record FirebirdExceptionRow(string Name, int Number, string? Message, string? Comment);

internal static partial class FirebirdCatalogQueries
{
    private static bool? Boolean(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetBoolean(ordinal);

    /// <summary><c>SQL SECURITY</c> of an object, which no catalog before Firebird 4.0 has.</summary>
    private static string SqlSecurity(FirebirdReadSession session, string alias) =>
        session.IsAtLeast(4) ? alias + ".rdb$sql_security" : "cast(null as boolean)";

    /// <summary>
    /// The triggers the user wrote, in name order: all, or those of one <paramref name="table" />. Their sources are read only <paramref name="withSource" />.
    /// </summary>
    public static Task<List<FirebirdTriggerRow>> ReadTriggersAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        string? table,
        bool withSource,
        int limit,
        CancellationToken cancellationToken)
    {
        string source = withSource ? "t.rdb$trigger_source" : "cast(null as varchar(1))";

        string sql =
            "select t.rdb$trigger_name, t.rdb$relation_name, t.rdb$trigger_type, t.rdb$trigger_inactive, t.rdb$trigger_sequence, t.rdb$engine_name, t.rdb$entrypoint, "
            + SqlSecurity(session, "t") + ", " + source + ", " + Comment("t")
            + " from rdb$triggers t where " + Own("t", "rdb$trigger_name") + Matching("t.rdb$trigger_name", filter, exact)
            + (table is null ? string.Empty : " and t.rdb$relation_name = " + NameParameter("@table"))
            + " order by t.rdb$relation_name, t.rdb$trigger_type, t.rdb$trigger_sequence, t.rdb$trigger_name rows @limit";

        FirebirdReadCommand command = Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit);

        if (table is not null)
        {
            command.AddParameter("@table", table);
        }

        return command.ListAsync(
            static r => new FirebirdTriggerRow(
                Name(r, 0),
                NameOrNull(r, 1),
                Long(r, 2) ?? 0,
                Flag(r, 3),
                Number(r, 4) ?? 0,
                NameOrNull(r, 5),
                Text(r, 6)?.TrimEnd(' '),
                Boolean(r, 7),
                Text(r, 8),
                Text(r, 9)),
            cancellationToken);
    }

    /// <summary>The procedures that belong to no package, in name order.</summary>
    public static Task<List<FirebirdRoutineCatalogRow>> ReadProceduresAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        bool withSource,
        int limit,
        CancellationToken cancellationToken)
    {
        string source = withSource ? "p.rdb$procedure_source" : "cast(null as varchar(1))";

        string sql =
            "select p.rdb$procedure_name, p.rdb$procedure_type, p.rdb$engine_name, p.rdb$entrypoint, " + SqlSecurity(session, "p") + ", " + source + ", " + Comment("p")
            + " from rdb$procedures p where p.rdb$package_name is null and " + Own("p", "rdb$procedure_name") + Matching("p.rdb$procedure_name", filter, exact)
            + " order by p.rdb$procedure_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdRoutineCatalogRow(
                Name(r, 0), false, Number(r, 1) ?? 0, NameOrNull(r, 2), Text(r, 3)?.TrimEnd(' '), null, false, Boolean(r, 4), Text(r, 5), Text(r, 6)),
            cancellationToken);
    }

    /// <summary>The functions that belong to no package, in name order.</summary>
    public static Task<List<FirebirdRoutineCatalogRow>> ReadFunctionsAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        bool withSource,
        int limit,
        CancellationToken cancellationToken)
    {
        string source = withSource ? "p.rdb$function_source" : "cast(null as varchar(1))";

        string sql =
            "select p.rdb$function_name, p.rdb$engine_name, p.rdb$entrypoint, p.rdb$module_name, p.rdb$deterministic_flag, " + SqlSecurity(session, "p") + ", "
            + source + ", " + Comment("p")
            + " from rdb$functions p where p.rdb$package_name is null and " + Own("p", "rdb$function_name") + Matching("p.rdb$function_name", filter, exact)
            + " order by p.rdb$function_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdRoutineCatalogRow(
                Name(r, 0), true, 0, NameOrNull(r, 1), Text(r, 2)?.TrimEnd(' '), Text(r, 3)?.TrimEnd(' '), Flag(r, 4), Boolean(r, 5), Text(r, 6), Text(r, 7)),
            cancellationToken);
    }

    /// <summary>
    /// The parameters of the routines that belong to no package, or of the one <paramref name="exact" /> names: procedures' first, each routine's in order, a
    /// function's result before its arguments.
    /// </summary>
    public static async Task<List<FirebirdParameterRow>> ReadParametersAsync(FirebirdReadSession session, string? exact, CancellationToken cancellationToken)
    {
        Dictionary<string, List<(int Lower, int Upper)>> dimensions = await ReadDimensionsAsync(session, cancellationToken).ConfigureAwait(false);

        const int TypeAt = 11;

        string procedures =
            "select a.rdb$procedure_name, a.rdb$parameter_type, a.rdb$parameter_number, a.rdb$parameter_name, a.rdb$null_flag, a.rdb$default_source, "
            + "a.rdb$parameter_mechanism, a.rdb$relation_name, a.rdb$field_name, f.rdb$null_flag, "
            + "case when a.rdb$collation_id is null then 0 else 1 end, " + TypeColumns
            + " from rdb$procedure_parameters a join rdb$fields f on f.rdb$field_name = a.rdb$field_source"
            + TypeJoins("coalesce(a.rdb$collation_id, f.rdb$collation_id)")
            + " where a.rdb$package_name is null"
            + (exact is null ? string.Empty : " and a.rdb$procedure_name = " + NameParameter("@name"))
            + " order by a.rdb$procedure_name, a.rdb$parameter_type, a.rdb$parameter_number";

        List<FirebirdParameterRow> rows = await Bind(session.CreateCommand(procedures), null, exact).ListAsync(
            r => new FirebirdParameterRow(
                Name(r, 0),
                false,
                Number(r, 1) == 1 ? FirebirdParameterKind.Output : FirebirdParameterKind.Input,
                Number(r, 2) ?? 0,
                Name(r, 3),
                Name(r, TypeAt + TypeWidth - 1),
                Type(r, TypeAt, dimensions),
                Flag(r, 4) || Flag(r, 9),
                Text(r, 5),
                Number(r, 6) == 1,
                NameOrNull(r, 7),
                NameOrNull(r, 8),
                null,
                Flag(r, 4),
                Flag(r, 10) ? NameOrNull(r, TypeAt + CollationAt) : null),
            cancellationToken).ConfigureAwait(false);

        // A function of PSQL declares each argument by a field; a legacy external one keeps the type on the argument itself.
        string legacyType =
            "coalesce(f.rdb$field_type, a.rdb$field_type), coalesce(f.rdb$field_sub_type, a.rdb$field_sub_type), coalesce(f.rdb$field_length, a.rdb$field_length), "
            + "coalesce(f.rdb$field_precision, a.rdb$field_precision), coalesce(f.rdb$field_scale, a.rdb$field_scale), "
            + "coalesce(f.rdb$character_length, a.rdb$character_length), cs.rdb$character_set_name, co.rdb$collation_name, cs.rdb$default_collate_name, "
            + "f.rdb$segment_length, a.rdb$field_source";

        string functions =
            "select a.rdb$function_name, p.rdb$return_argument, a.rdb$argument_position, a.rdb$argument_name, a.rdb$null_flag, a.rdb$default_source, "
            + "a.rdb$argument_mechanism, a.rdb$relation_name, a.rdb$field_name, f.rdb$null_flag, a.rdb$mechanism, "
            + "case when a.rdb$collation_id is null then 0 else 1 end, " + legacyType
            + " from rdb$function_arguments a join rdb$functions p on p.rdb$function_name = a.rdb$function_name and p.rdb$package_name is null"
            + " left join rdb$fields f on f.rdb$field_name = a.rdb$field_source"
            + " left join rdb$character_sets cs on cs.rdb$character_set_id = coalesce(f.rdb$character_set_id, a.rdb$character_set_id)"
            + " left join rdb$collations co on co.rdb$character_set_id = coalesce(f.rdb$character_set_id, a.rdb$character_set_id)"
            + " and co.rdb$collation_id = coalesce(a.rdb$collation_id, f.rdb$collation_id)"
            + " where a.rdb$package_name is null"
            + (exact is null ? string.Empty : " and a.rdb$function_name = " + NameParameter("@name"))
            + " order by a.rdb$function_name, a.rdb$argument_position";

        const int FunctionTypeAt = 12;

        rows.AddRange(await Bind(session.CreateCommand(functions), null, exact).ListAsync(
            r =>
            {
                bool result = Number(r, 2) == Number(r, 1);

                return new FirebirdParameterRow(
                    Name(r, 0),
                    true,
                    result ? FirebirdParameterKind.Return : FirebirdParameterKind.Input,
                    Number(r, 2) ?? 0,
                    Name(r, 3),
                    Name(r, FunctionTypeAt + TypeWidth - 1),
                    Type(r, FunctionTypeAt, dimensions),
                    Flag(r, 4) || Flag(r, 9),
                    Text(r, 5),
                    Number(r, 6) == 1,
                    NameOrNull(r, 7),
                    NameOrNull(r, 8),
                    Number(r, 10),
                    Flag(r, 4),
                    Flag(r, 11) ? NameOrNull(r, FunctionTypeAt + CollationAt) : null);
            },
            cancellationToken).ConfigureAwait(false));

        return rows;
    }

    /// <summary>The sequences the user made, in name order. An identity column's generator is the database's own and is not one.</summary>
    public static Task<List<FirebirdSequenceRow>> ReadSequencesAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        int limit,
        CancellationToken cancellationToken)
    {
        string sql =
            "select g.rdb$generator_name, g.rdb$initial_value, g.rdb$generator_increment, " + Comment("g")
            + " from rdb$generators g where " + Own("g", "rdb$generator_name") + Matching("g.rdb$generator_name", filter, exact)
            + " order by g.rdb$generator_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdSequenceRow(Name(r, 0), Long(r, 1), Long(r, 2), Text(r, 3)),
            cancellationToken);
    }

    /// <summary>
    /// Whether the login may read the sequence's value. Firebird has no question to ask for it - a grant may reach a login through a role or a system privilege - so
    /// the value is read, which moves nothing, and dropped.
    /// </summary>
    public static async Task<bool> CanReadSequenceAsync(FirebirdReadSession session, string name, CancellationToken cancellationToken)
    {
        try
        {
            await ReadSequenceValueAsync(session, name, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (FbException exception) when (exception.ErrorCode == FirebirdReader.NoPermission)
        {
            return false;
        }
    }

    /// <summary>
    /// A sequence's current value: <c>GEN_ID(name, 0)</c>, which reads it and does not move it. The one statement that names an object of the database, so it is
    /// built only from the name the catalog itself answered for <paramref name="name" />, quoted.
    /// </summary>
    /// <returns>The value, or null where there is no such sequence of the user's.</returns>
    public static async Task<long?> ReadSequenceValueAsync(FirebirdReadSession session, string name, CancellationToken cancellationToken)
    {
        if (!CanBeName(name))
        {
            return null;
        }

        List<FirebirdSequenceRow> found = await ReadSequencesAsync(session, null, name, 1, cancellationToken).ConfigureAwait(false);

        if (found.Count != 1 || FirebirdSqlText.Quote(found[0].Name) is not { } quoted)
        {
            return null;
        }

        object? value = await session.CreateCommand("select gen_id(" + quoted + ", 0) from rdb$database").ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

        return value is null or DBNull ? null : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The domains the user named, in name order, each with how many columns of the user's relations are declared with it.</summary>
    public static async Task<List<FirebirdDomainRow>> ReadDomainsAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        int limit,
        CancellationToken cancellationToken)
    {
        Dictionary<string, List<(int Lower, int Upper)>> dimensions = await ReadDimensionsAsync(session, cancellationToken).ConfigureAwait(false);

        const int TypeAt = 5;

        string sql =
            "select f.rdb$null_flag, f.rdb$default_source, f.rdb$validation_source, "
            + "(select count(*) from rdb$relation_fields u join rdb$relations r on r.rdb$relation_name = u.rdb$relation_name "
            + "where u.rdb$field_source = f.rdb$field_name and coalesce(r.rdb$system_flag, 0) = 0), " + Comment("f") + ", " + TypeColumns
            + " from rdb$fields f" + TypeJoins("f.rdb$collation_id")
            + " where " + Own("f", "rdb$field_name") + Matching("f.rdb$field_name", filter, exact)
            + " order by f.rdb$field_name rows @limit";

        return await Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            r => new FirebirdDomainRow(
                Name(r, TypeAt + TypeWidth - 1),
                Type(r, TypeAt, dimensions),
                Flag(r, 0),
                Text(r, 1),
                Text(r, 2),
                Number(r, 3) ?? 0,
                Text(r, 4)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The packages, in name order. Their sources are read only <paramref name="withSource" />.</summary>
    public static Task<List<FirebirdPackageCatalogRow>> ReadPackagesAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        bool withSource,
        int limit,
        CancellationToken cancellationToken)
    {
        string sources = withSource ? "k.rdb$package_header_source, k.rdb$package_body_source" : "cast(null as varchar(1)), cast(null as varchar(1))";

        string sql =
            // A body whose source was removed is still a body: the flag that says whether it is valid is null only where there is none.
            "select k.rdb$package_name, case when k.rdb$package_body_source is null and k.rdb$valid_body_flag is null then 0 else 1 end, " + sources + ", " + SqlSecurity(session, "k") + ", " + Comment("k")
            + " from rdb$packages k where " + Own("k", "rdb$package_name") + Matching("k.rdb$package_name", filter, exact)
            + " order by k.rdb$package_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdPackageCatalogRow(Name(r, 0), Flag(r, 1), Text(r, 2), Text(r, 3), Boolean(r, 4), Text(r, 5)),
            cancellationToken);
    }

    /// <summary>The exceptions, in name order.</summary>
    public static Task<List<FirebirdExceptionRow>> ReadExceptionsAsync(
        FirebirdReadSession session,
        string? filter,
        string? exact,
        int limit,
        CancellationToken cancellationToken)
    {
        string sql =
            "select x.rdb$exception_name, x.rdb$exception_number, x.rdb$message, " + Comment("x")
            + " from rdb$exceptions x where " + Own("x", "rdb$exception_name") + Matching("x.rdb$exception_name", filter, exact)
            + " order by x.rdb$exception_name rows @limit";

        return Bind(session.CreateCommand(sql), filter, exact).AddParameter("@limit", limit).ListAsync(
            static r => new FirebirdExceptionRow(Name(r, 0), Number(r, 1) ?? 0, Text(r, 2), Text(r, 3)),
            cancellationToken);
    }
}
