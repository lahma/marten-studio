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

    private static readonly RowSqlBuilder<TableRowCellLayout> Builder = new(PostgresRowDialect.Instance);

    private static readonly HashSet<string> NativeTypes = new(StringComparer.Ordinal)
    {
        "smallint", "integer", "bigint", "real", "double precision", "boolean", "uuid", "oid",
        "timestamp without time zone", "timestamp with time zone",
    };

    private static readonly HashSet<string> TemporalTypes = new(StringComparer.Ordinal)
    {
        "date", "time without time zone", "time with time zone", "interval",
    };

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

    /// <summary>The page read.</summary>
    /// <exception cref="ArgumentException">The spec does not hold together - a cursor for another walk, say.</exception>
    public static RowSqlStatement<TableRowCellLayout> BuildList(TableRowListSpec spec) =>
        Builder.BuildList(spec);

    /// <summary>One row by its key (or, for a relation with none, by its <c>ctid</c>), every column read under <paramref name="caps" />.</summary>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    /// <param name="columns">The cells to read.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, raw text, in key order.</param>
    /// <param name="locator">A <c>ctid</c> to read by instead of a key.</param>
    /// <param name="caps">The caps.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps) =>
        Builder.BuildRow(schema, name, columns, keyColumns, keyValues, locator, caps);

    /// <summary>
    /// One cell of one row, whole, up to <paramref name="cap" /> bytes: the first <paramref name="cap" /> bytes
    /// of a <c>bytea</c>, or one character more than <paramref name="cap" /> of anything else's text, which the
    /// reader cuts to <paramref name="cap" /> UTF-8 bytes (see <see cref="TableRowCaps" />).
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="column">The column.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, raw text, in key order.</param>
    /// <param name="locator">A <c>ctid</c> to read by instead of a key.</param>
    /// <param name="cap">How many bytes to keep.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap) =>
        Builder.BuildCell(schema, name, column, keyColumns, keyValues, locator, cap);

    /// <summary>
    /// The raw <c>::text</c> of <paramref name="wanted" /> for one row by its key - the values a reference
    /// check compares with, never cut.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="keyColumns">The key columns.</param>
    /// <param name="keyValues">The key values, raw text.</param>
    /// <param name="wanted">The columns to read.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted) =>
        Builder.BuildKeyRead(schema, name, keyColumns, keyValues, wanted);

    /// <summary>
    /// Whether the parent row a foreign key names exists: <c>exists</c>, which stops at the first match,
    /// against the parent as the catalog names it.
    /// </summary>
    /// <param name="schema">The parent's schema.</param>
    /// <param name="table">The parent table.</param>
    /// <param name="columns">The parent's columns the key points at.</param>
    /// <param name="values">This row's values for them, raw text.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildExists(
        string schema,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> values) =>
        Builder.BuildExists(schema, table, columns, values);

    /// <summary>
    /// How many rows of a pointing table reference one row, bounded: <c>count(*)</c> over at most
    /// <paramref name="cap" /> matches, so a table of ten million says "1,000+" rather than scanning.
    /// </summary>
    /// <param name="schema">The pointing table's schema.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="values">The referenced row's values, raw text.</param>
    /// <param name="cap">How many matches to look at.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildInboundCount(
        string schema,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> values,
        int cap = InboundCap) =>
        Builder.BuildInboundCount(schema, table, columns, values, cap);

    /// <summary>
    /// The exact count: the whole relation, or - with a filter - at most <paramref name="cap" /> matching
    /// rows, so a filtered count is bounded the way an inbound count is.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="filter">The filter; empty for the whole relation.</param>
    /// <param name="cap">For a filtered count, how many matches to look at.</param>
    public static RowSqlStatement<TableRowCellLayout> BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) =>
        Builder.BuildCount(schema, name, filter, cap);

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
