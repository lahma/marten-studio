using System.Text;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;

using Npgsql;

using NpgsqlTypes;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>Where one cell's expressions are in the select list.</summary>
/// <param name="Column">The column.</param>
/// <param name="Type">Its type.</param>
/// <param name="Shape">How it was read.</param>
/// <param name="ValueOrdinal">The value's (or its cut text's) ordinal.</param>
/// <param name="LengthOrdinal">The full length's ordinal, or <c>-1</c> for a <see cref="TableRowCellShape.Native" /> cell.</param>
internal sealed record TableRowCellLayout(string Column, string Type, TableRowCellShape Shape, int ValueOrdinal, int LengthOrdinal);

/// <summary>What Npgsql makes of the database kit's row statements (<see cref="RowSqlStatement{TCell}" />).</summary>
internal static class PostgresRowCommands
{
    extension(RowSqlParameter parameter)
    {
        /// <summary>How Npgsql sends it: a count as an integer, and every cursor, key, filter and searched-for value as <see cref="NpgsqlDbType.Unknown" />.</summary>
        public NpgsqlDbType Type => parameter.Kind switch
        {
            RowSqlParameterKind.Count => NpgsqlDbType.Integer,
            RowSqlParameterKind.BigCount => NpgsqlDbType.Bigint,
            RowSqlParameterKind.Key or RowSqlParameterKind.Text => NpgsqlDbType.Unknown,
            _ => throw new ArgumentOutOfRangeException(nameof(parameter), parameter.Kind, "A kind of parameter Postgres is not told how to send."),
        };
    }

    extension(RowSqlStatement<TableRowCellLayout> statement)
    {
        /// <summary>A command for this statement, enlisted in <paramref name="transaction" />.</summary>
        public NpgsqlCommand CreateCommand(NpgsqlConnection connection, NpgsqlTransaction transaction, int commandTimeoutSeconds)
        {
            var command = new NpgsqlCommand(statement.Sql, connection, transaction) { CommandTimeout = commandTimeoutSeconds };

            foreach (RowSqlParameter parameter in statement.Parameters)
            {
                command.Parameters.Add(new NpgsqlParameter(parameter.Name, parameter.Type) { Value = parameter.Value });
            }

            return command;
        }
    }
}

/// <summary>
/// Every statement the database browser runs against a non-Marten relation's rows (AGENTS.md hard
/// rule 4): the page read, the row and cell reads, the exact count, and the two reference checks. Their
/// skeleton is the database kit's (<see cref="RowSqlBuilder{TCell}" />), and what Postgres says differently
/// is <see cref="PostgresRowDialect" />.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is interpolated.</b> Quoted identifiers - the relation's schema and name and its column names,
/// every one of them as the catalog spells it (the caller hands in the grant's names, never a URL's) - and
/// keywords and operators the builder and its dialect choose. Nothing else: no value, no type name. Every cursor, key and
/// filter value is a parameter sent as untyped text (<see cref="NpgsqlDbType.Unknown" />), so Postgres
/// resolves it against the column and applies the column's own input function - which is what makes an
/// enum label, a domain, a <c>citext</c>, a <c>bpchar</c> and <c>007</c> in a text column all compare the way
/// they would in <c>psql</c>. The one cast written is <c>::text</c>, to read a value's text form.
/// </para>
/// <para>
/// <b>Every built-in is <c>pg_catalog.</c>-qualified</b> - <c>substring</c>, <c>octet_length</c>,
/// <c>lower</c>, <c>strpos</c>, <c>count</c> - so a reading role's <c>search_path</c> cannot put a function
/// of its own in front of them.
/// </para>
/// <para>
/// <b>Cells are cut on the server.</b> A text-form cell is <c>substring(col::text, 1, @cap)</c> beside
/// <c>octet_length(col::text)</c>, a <c>bytea</c> is <c>substring(col, 1, @bytes)</c> beside
/// <c>octet_length(col)</c>: a 40 MB value never crosses the wire to be drawn as a kilobyte. A text cap is
/// a number of UTF-8 bytes (<see cref="TableRowCaps" />): the server sends one character more than that
/// many, which is never fewer bytes than the cap, and the reader cuts it to the cap on a character
/// boundary - so a cut is known from a value that happens to fit exactly (a byte cap needs no such margin:
/// the octet length says whether bytes were cut). <c>substring</c> rather than <c>left</c>, because on a
/// column stored <c>EXTERNAL</c> <c>substring</c> reads only the TOAST chunks it needs; and
/// <c>octet_length</c> of a text column is answered from the TOAST header without detoasting it. A
/// <c>json</c> or <c>jsonb</c> column's text is rendered once per row, by a lateral subquery both
/// expressions read (<see cref="PostgresRowDialect" />), rather than once for the cut and again for the length.
/// </para>
/// </remarks>
internal static class TableRowQueryBuilder
{
    /// <summary>
    /// The largest offset a page may start at: past it Postgres counts rows only to discard them. The same ceiling
    /// the documents list pages to.
    /// </summary>
    public const int MaxOffset = DatabaseBrowserLimits.MaxOffset;

    /// <summary>
    /// One more than the largest page a read asks for, whatever the options say - the same ceiling the documents
    /// list has, so a page of rows is never a bigger read than a page of documents.
    /// </summary>
    public const int MaxPageSize = DatabaseBrowserLimits.MaxPageSize;

    /// <summary>
    /// How many pointing rows an inbound count looks at before it stops - one more than it reports, so
    /// "1,000+" is a fact.
    /// </summary>
    public const int InboundCap = RelationshipQueries.DefaultInboundCap;

    private static readonly HashSet<string> NativeTypes = new(StringComparer.Ordinal)
    {
        "smallint", "integer", "bigint", "real", "double precision", "boolean", "uuid", "oid",
        "timestamp without time zone", "timestamp with time zone",
    };

    private static readonly HashSet<string> TemporalTypes = new(StringComparer.Ordinal)
    {
        "date", "time without time zone", "time with time zone", "interval",
    };

    /// <summary>The builder of Postgres' row statements: the kit's skeleton with Postgres' dialect.</summary>
    internal static RowSqlBuilder<TableRowCellLayout> Builder { get; } = new(PostgresRowDialect.Instance);

    /// <summary>How a column of <paramref name="type" /> (a <c>format_type</c> spelling) is read.</summary>
    public static TableRowCellShape ShapeOf(string? type)
    {
        string normalized = Normalize(type);

        if (normalized.EndsWith("[]", StringComparison.Ordinal))
        {
            return TableRowCellShape.Array;
        }

        return normalized switch
        {
            "bytea" => TableRowCellShape.Binary,
            "json" or "jsonb" => TableRowCellShape.Json,
            "numeric" or "money" => TableRowCellShape.Number,
            _ when NativeTypes.Contains(normalized) => TableRowCellShape.Native,
            _ when TemporalTypes.Contains(normalized) || normalized.StartsWith("interval ", StringComparison.Ordinal)
                => TableRowCellShape.Temporal,
            _ => TableRowCellShape.Text,
        };
    }

    /// <summary>What a column's cells are, for the grid's styling.</summary>
    public static SqlCellKind KindOf(string? type)
    {
        string normalized = Normalize(type);

        return ShapeOf(type) switch
        {
            TableRowCellShape.Binary => SqlCellKind.Binary,
            TableRowCellShape.Json => SqlCellKind.Json,
            TableRowCellShape.Array => SqlCellKind.Array,
            TableRowCellShape.Number => SqlCellKind.Number,
            TableRowCellShape.Temporal => SqlCellKind.Timestamp,
            TableRowCellShape.Native => normalized switch
            {
                "boolean" => SqlCellKind.Boolean,
                "uuid" => SqlCellKind.Uuid,
                "timestamp without time zone" or "timestamp with time zone" => SqlCellKind.Timestamp,
                _ => SqlCellKind.Number,
            },
            _ => SqlCellKind.Text,
        };
    }

    private static string Normalize(string? type)
    {
        if (string.IsNullOrEmpty(type))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(type.Length);
        int depth = 0;

        foreach (char c in type)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(depth - 1, 0);
            }
            else if (depth == 0)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString().Trim();
    }
}
