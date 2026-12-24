using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// What the catalog of a database declares, one line per thing, for comparing two databases: the <c>RDB$</c> rows of the user's objects with every name the server
/// made itself replaced by what it stands for. A column's field (<c>RDB$nn</c>) is written as its type, an index or constraint (<c>RDB$PRIMARYn</c>, <c>INTEG_n</c>)
/// as what it covers.
/// </summary>
/// <remarks>Read by the test with statements of its own, so that nothing of the module's decides what counts as the same.</remarks>
internal static class CatalogRows
{
    private const int CommentLimit = 4000;

    /// <summary>The lines of the database behind <paramref name="connectionString" />, sorted.</summary>
    public static async Task<List<string>> ReadAsync(string connectionString, int major, CancellationToken cancellationToken)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync(cancellationToken);

        async Task<List<string?[]>> QueryAsync(string sql)
        {
            await using FbCommand command = new(sql, connection);
            await using FbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            List<string?[]> rows = [];

            while (await reader.ReadAsync(cancellationToken))
            {
                string?[] row = new string?[reader.FieldCount];

                for (int i = 0; i < row.Length; i++)
                {
                    row[i] = reader.IsDBNull(i) ? null : Text(reader.GetValue(i));
                }

                rows.Add(row);
            }

            return rows;
        }

        // SQL SECURITY is Firebird 4.0's, the condition of an index 5.0's: an older catalog has neither column.
        string Security(string alias) => major >= 4 ? alias + ".rdb$sql_security" : "cast(null as boolean)";

        const string User = "coalesce(x.rdb$system_flag, 0) = 0";

        List<string> lines = [];

        void Add(string kind, IEnumerable<string?> values) => lines.Add(kind + " | " + string.Join(" | ", values.Select(static x => x ?? "-")));

        Dictionary<string, string> dimensions = (await QueryAsync(
                "select rdb$field_name, rdb$dimension, rdb$lower_bound, rdb$upper_bound from rdb$field_dimensions order by 1, 2"))
            .GroupBy(static x => x[0]!, StringComparer.Ordinal)
            .ToDictionary(static x => x.Key, static x => "[" + string.Join(",", x.Select(static d => d[2] + ":" + d[3])) + "]", StringComparer.Ordinal);

        Dictionary<string, string> fields = new(StringComparer.Ordinal);

        foreach (string?[] f in await QueryAsync(
                     "select x.rdb$field_name, x.rdb$field_type, coalesce(x.rdb$field_sub_type, 0), x.rdb$field_length, coalesce(x.rdb$field_scale, 0), "
                     + "coalesce(x.rdb$field_precision, 0), x.rdb$character_length, cs.rdb$character_set_name, co.rdb$collation_name, coalesce(x.rdb$null_flag, 0), "
                     + "x.rdb$default_source, x.rdb$validation_source, x.rdb$computed_source, x.rdb$segment_length from rdb$fields x "
                     + "left join rdb$character_sets cs on cs.rdb$character_set_id = x.rdb$character_set_id "
                     + "left join rdb$collations co on co.rdb$character_set_id = x.rdb$character_set_id and co.rdb$collation_id = x.rdb$collation_id"))
        {
            fields[f[0]!] = "(" + string.Join("; ", f.Skip(1).Select(static x => x ?? "-")) + dimensions.GetValueOrDefault(f[0]!) + ")";
        }

        // A field the user named is compared by its name here and by its declaration as a domain.
        string Field(string? name) => name is null ? "-" : name.StartsWith("RDB$", StringComparison.Ordinal) ? fields[name] : name;

        foreach (string?[] d in await QueryAsync(
                     "select x.rdb$field_name, x.rdb$description from rdb$fields x where " + User + " and x.rdb$field_name not starting with 'RDB$'"))
        {
            Add("domain", [d[0], fields[d[0]!], Cut(d[1])]);
        }

        foreach (string?[] r in await QueryAsync(
                     "select x.rdb$relation_name, x.rdb$relation_type, x.rdb$external_file, x.rdb$view_source, " + Security("x") + ", x.rdb$description "
                     + "from rdb$relations x where " + User))
        {
            Add("relation", [r[0], r[1], r[2], r[3], r[4], Cut(r[5])]);
        }

        foreach (string?[] c in await QueryAsync(
                     "select r.rdb$relation_name, x.rdb$field_position, x.rdb$field_name, x.rdb$field_source, coalesce(x.rdb$null_flag, 0), x.rdb$default_source, "
                     + "co.rdb$collation_name, x.rdb$identity_type, g.rdb$initial_value, g.rdb$generator_increment, x.rdb$base_field, x.rdb$description "
                     + "from rdb$relations r join rdb$relation_fields x on x.rdb$relation_name = r.rdb$relation_name "
                     + "join rdb$fields f on f.rdb$field_name = x.rdb$field_source "
                     + "left join rdb$collations co on co.rdb$character_set_id = f.rdb$character_set_id and co.rdb$collation_id = x.rdb$collation_id "
                     + "left join rdb$generators g on g.rdb$generator_name = x.rdb$generator_name "
                     + "where coalesce(r.rdb$system_flag, 0) = 0"))
        {
            Add("column", [c[0], c[1], c[2], Field(c[3]), c[4], c[5], c[6], c[7], c[8], c[9], c[10], Cut(c[11])]);
        }

        // The columns of every index, and what an index is called: its own name, or what it covers where the server made the name.
        Dictionary<string, string> segments = (await QueryAsync("select rdb$index_name, rdb$field_position, rdb$field_name from rdb$index_segments order by 1, 2"))
            .GroupBy(static x => x[0]!, StringComparer.Ordinal)
            .ToDictionary(static x => x.Key, static x => string.Join(",", x.Select(static s => s[2])), StringComparer.Ordinal);

        List<string?[]> indices = await QueryAsync(
            "select x.rdb$relation_name, x.rdb$index_name, coalesce(x.rdb$unique_flag, 0), coalesce(x.rdb$index_inactive, 0), coalesce(x.rdb$index_type, 0), "
            + "x.rdb$foreign_key, x.rdb$expression_source, " + (major >= 5 ? "x.rdb$condition_source" : "cast(null as varchar(1))") + ", x.rdb$description "
            + "from rdb$indices x join rdb$relations r on r.rdb$relation_name = x.rdb$relation_name where coalesce(r.rdb$system_flag, 0) = 0");

        Dictionary<string, string> indexNames = indices.ToDictionary(
            static x => x[1]!,
            x => Generated(x[1]!) ? x[0] + "(" + segments.GetValueOrDefault(x[1]!) + ")" : x[1]!,
            StringComparer.Ordinal);

        string? Index(string? name) => name is null ? null : indexNames[name];

        foreach (string?[] i in indices)
        {
            Add("index", [i[0], Generated(i[1]!) ? "*" : i[1], segments.GetValueOrDefault(i[1]!), i[2], i[3], i[4], Index(i[5]), i[6], i[7], Cut(i[8])]);
        }

        // What a constraint holds beyond its row: the column of a NOT NULL, the text of a check, what a foreign key refers to and what it does then.
        List<string?[]> constraints = await QueryAsync(
            "select x.rdb$relation_name, x.rdb$constraint_name, x.rdb$constraint_type, x.rdb$index_name, x.rdb$deferrable, x.rdb$initially_deferred "
            + "from rdb$relation_constraints x join rdb$relations r on r.rdb$relation_name = x.rdb$relation_name where coalesce(r.rdb$system_flag, 0) = 0");

        ILookup<string, string> checkTriggers = (await QueryAsync("select rdb$constraint_name, rdb$trigger_name from rdb$check_constraints"))
            .ToLookup(static x => x[0]!, static x => x[1]!, StringComparer.Ordinal);

        Dictionary<string, string?> triggerSources = (await QueryAsync("select rdb$trigger_name, rdb$trigger_source from rdb$triggers"))
            .ToDictionary(static x => x[0]!, static x => x[1], StringComparer.Ordinal);

        Dictionary<string, string?[]> references = (await QueryAsync(
                "select x.rdb$constraint_name, u.rdb$relation_name, u.rdb$index_name, x.rdb$update_rule, x.rdb$delete_rule from rdb$ref_constraints x "
                + "join rdb$relation_constraints u on u.rdb$constraint_name = x.rdb$const_name_uq"))
            .ToDictionary(static x => x[0]!, static x => x, StringComparer.Ordinal);

        foreach (string?[] c in constraints)
        {
            string name = c[1]!;
            string? detail = c[2] switch
            {
                "NOT NULL" => checkTriggers[name].Single(),
                "CHECK" => checkTriggers[name].Select(x => triggerSources[x]).Distinct(StringComparer.Ordinal).Single(),
                "FOREIGN KEY" => references[name] is var to ? to[1] + "(" + segments[to[2]!] + ") update " + to[3] + " delete " + to[4] : null,
                _ => null,
            };

            Add("constraint", [c[0], Generated(name) ? "*" : name, c[2], Index(c[3]), c[4], c[5], detail]);
        }

        foreach (string?[] t in await QueryAsync(
                     "select x.rdb$trigger_name, x.rdb$relation_name, x.rdb$trigger_type, coalesce(x.rdb$trigger_inactive, 0), x.rdb$trigger_sequence, x.rdb$trigger_source, "
                     + Security("x") + ", x.rdb$engine_name, x.rdb$entrypoint, x.rdb$description from rdb$triggers x where " + User))
        {
            Add("trigger", t);
        }

        foreach (string?[] g in await QueryAsync(
                     "select x.rdb$generator_name, x.rdb$initial_value, x.rdb$generator_increment, x.rdb$description from rdb$generators x where " + User))
        {
            Add("sequence", g);
        }

        foreach (string?[] e in await QueryAsync("select x.rdb$exception_name, x.rdb$message, x.rdb$description from rdb$exceptions x where " + User))
        {
            Add("exception", e);
        }

        foreach (string?[] p in await QueryAsync(
                     "select x.rdb$package_name, x.rdb$package_header_source, x.rdb$package_body_source, x.rdb$valid_body_flag, " + Security("x") + ", x.rdb$description "
                     + "from rdb$packages x where " + User))
        {
            Add("package", p);
        }

        foreach (string?[] p in await QueryAsync(
                     "select x.rdb$package_name, x.rdb$procedure_name, x.rdb$procedure_type, x.rdb$procedure_source, " + Security("x")
                     + ", x.rdb$engine_name, x.rdb$entrypoint, x.rdb$description from rdb$procedures x where " + User))
        {
            Add("procedure", p);
        }

        foreach (string?[] f in await QueryAsync(
                     "select x.rdb$package_name, x.rdb$function_name, x.rdb$function_source, x.rdb$deterministic_flag, x.rdb$return_argument, " + Security("x")
                     + ", x.rdb$engine_name, x.rdb$entrypoint, x.rdb$module_name, x.rdb$description from rdb$functions x where " + User))
        {
            Add("function", f);
        }

        foreach (string?[] a in await QueryAsync(
                     "select x.rdb$package_name, x.rdb$procedure_name, x.rdb$parameter_type, x.rdb$parameter_number, x.rdb$parameter_name, x.rdb$field_source, "
                     + "coalesce(x.rdb$null_flag, 0), x.rdb$default_source, co.rdb$collation_name, coalesce(x.rdb$parameter_mechanism, 0), x.rdb$relation_name, "
                     + "x.rdb$field_name from rdb$procedure_parameters x join rdb$fields f on f.rdb$field_name = x.rdb$field_source "
                     + "left join rdb$collations co on co.rdb$character_set_id = f.rdb$character_set_id and co.rdb$collation_id = x.rdb$collation_id where " + User))
        {
            Add("parameter", [a[0], a[1], a[2], a[3], a[4], Field(a[5]), a[6], a[7], a[8], a[9], a[10], a[11]]);
        }

        foreach (string?[] a in await QueryAsync(
                     "select x.rdb$package_name, x.rdb$function_name, x.rdb$argument_position, x.rdb$argument_name, x.rdb$field_source, coalesce(x.rdb$null_flag, 0), "
                     + "x.rdb$default_source, co.rdb$collation_name, coalesce(x.rdb$argument_mechanism, 0), x.rdb$relation_name, x.rdb$field_name "
                     + "from rdb$function_arguments x left join rdb$fields f on f.rdb$field_name = x.rdb$field_source "
                     + "left join rdb$collations co on co.rdb$character_set_id = f.rdb$character_set_id and co.rdb$collation_id = x.rdb$collation_id where " + User))
        {
            Add("argument", [a[0], a[1], a[2], a[3], Field(a[4]), a[5], a[6], a[7], a[8], a[9], a[10]]);
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    // Names are CHAR columns, padded; a source keeps the blank lines around it, which a script does not.
    private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture)!.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    // A script carries a comment as far as the module reads it, which the test of the script says.
    private static string? Cut(string? comment) => comment is { Length: > CommentLimit } ? comment[..CommentLimit] : comment;

    private static bool Generated(string name) =>
        name.StartsWith("INTEG_", StringComparison.Ordinal) || name.StartsWith("RDB$", StringComparison.Ordinal);
}
