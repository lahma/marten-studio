using Microsoft.Data.Sqlite;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Query;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>Where one cell's expressions are in the select list.</summary>
/// <param name="Column">The column.</param>
/// <param name="Type">Its declared type, empty when it declares none.</param>
/// <param name="TypeOrdinal">The ordinal of <c>typeof(value)</c>: what the value in this row is, which the declared type does not say.</param>
/// <param name="ValueOrdinal">The value's (or its cut text's) ordinal.</param>
/// <param name="LengthOrdinal">The ordinal of the value's length in bytes.</param>
/// <param name="RealOrdinal">The ordinal of the value itself where it is a real (SQLite prints one to 15 digits, so a link built from the cell needs the number), or -1 for a statement that does not select it.</param>
internal sealed record SqliteCellLayout(string Column, string Type, int TypeOrdinal, int ValueOrdinal, int LengthOrdinal, int RealOrdinal = -1);

/// <summary>What Microsoft.Data.Sqlite makes of the database kit's row statements (<see cref="RowSqlStatement{TCell}" />).</summary>
internal static class SqliteRowCommands
{
    extension(RowSqlStatement<SqliteCellLayout> statement)
    {
        /// <summary>A command for this statement on <paramref name="connection" />. SQLite types a parameter by its value, so what each is for is not asked.</summary>
        /// <param name="connection">The runner's connection.</param>
        public SqliteCommand CreateCommand(SqliteConnection connection)
        {
            SqliteCommand command = connection.CreateCommand();
            command.CommandText = statement.Sql;

            foreach (RowSqlParameter parameter in statement.Parameters)
            {
                command.Parameters.AddWithValue("@" + parameter.Name, parameter.Value);
            }

            return command;
        }
    }
}

/// <summary>
/// Every statement the database browser runs against a SQLite relation's rows (AGENTS.md hard rule 4): the page read, the row and cell reads, the exact count, the probe, and the two
/// reference checks. Their skeleton is the database kit's (<see cref="RowSqlBuilder{TCell}" />), and what SQLite says differently is <see cref="SqliteRowDialect" />; the probe is
/// SQLite's alone.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is interpolated.</b> Quoted identifiers - the relation's schema and name and its column names, as the catalog spells them - and keywords and operators the builder and its dialect choose.
/// Nothing else: no value, no type name. Every cursor, key and filter value is a parameter (<see cref="SqliteValues.Bind" />).
/// </para>
/// <para>
/// <b>The cell's kind is the value's, not the column's.</b> A column declares an affinity and each row holds a value of its own type, so every cell is read with <c>typeof(value)</c>
/// beside it. Cells are cut in the engine: a text cell is <c>substr(value, 1, cap + 1)</c> (characters; the reader cuts the one more to the byte cap), a blob's is its first bytes,
/// and the length in bytes is <c>length(cast(value as blob))</c> for either.
/// </para>
/// <para>
/// <b>The keyset is read raw</b>, apart from the cells, as <c>cast(value as text)</c> (a blob as <c>x'HEX'</c>), so a cursor is never built out of a cut value; a key of more than
/// one column is compared as a row value (SQLite 3.15). The walk itself is the kit's (<see cref="RowSqlBuilder{TCell}" />).
/// </para>
/// </remarks>
internal static class SqliteRowQueryBuilder
{
    /// <summary>What names a row's id.</summary>
    internal const string Locator = "rowid";

    /// <summary>The builder of SQLite's row statements: the kit's skeleton with SQLite's dialect.</summary>
    internal static RowSqlBuilder<SqliteCellLayout> Builder { get; } = new(SqliteRowDialect.Instance);

    /// <summary>
    /// The probe of whether a relation holds more than <paramref name="threshold" /> rows: <c>limit 1 offset threshold</c> answers a row exactly when it does, and walks no more
    /// than <paramref name="threshold" /> rows to say so.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    public static RowSqlStatement<SqliteCellLayout> BuildProbe(string schema, string name, long threshold)
    {
        RowSqlParameters parameters = new();
        string sql = "select 1 from " + SqliteRowDialect.Instance.Relation(schema, name) + " limit 1 offset "
            + parameters.Add("threshold", RowSqlParameterKind.BigCount, Math.Max(threshold, 0));

        return new RowSqlStatement<SqliteCellLayout>(sql, parameters.All, RowSqlLayout<SqliteCellLayout>.Scalar);
    }

    /// <summary>What a column's cells are, for the grid's styling, from its declared type: the value in a cell is what decides its own kind (<see cref="CellKind" />).</summary>
    /// <param name="type">The declared type, or empty.</param>
    public static SqlCellKind KindOf(string? type)
    {
        string upper = (type ?? string.Empty).ToUpperInvariant();

        if (upper.Contains("JSON", StringComparison.Ordinal))
        {
            return SqlCellKind.Json;
        }

        if (upper.Contains("BOOL", StringComparison.Ordinal))
        {
            return SqlCellKind.Boolean;
        }

        if (upper.Contains("DATE", StringComparison.Ordinal) || upper.Contains("TIME", StringComparison.Ordinal))
        {
            return SqlCellKind.Timestamp;
        }

        if (upper.Contains("BLOB", StringComparison.Ordinal))
        {
            return SqlCellKind.Binary;
        }

        // The rules SQLite gives for a declared type's affinity: INT, then the text words, then BLOB or nothing, then REAL, FLOA and DOUB, and anything else is numeric.
        if (upper.Contains("INT", StringComparison.Ordinal) || upper.Contains("REAL", StringComparison.Ordinal) || upper.Contains("FLOA", StringComparison.Ordinal)
            || upper.Contains("DOUB", StringComparison.Ordinal) || upper.Contains("NUM", StringComparison.Ordinal) || upper.Contains("DEC", StringComparison.Ordinal))
        {
            return SqlCellKind.Number;
        }

        return SqlCellKind.Text;
    }

    /// <summary>What one value is, from <c>typeof</c>, for the cell that shows it.</summary>
    /// <param name="typeOf">What <c>typeof(value)</c> answered.</param>
    /// <param name="declared">The column's declared type, which says what a text value is for a JSON or a date column.</param>
    public static SqlCellKind CellKind(string typeOf, string declared) =>
        typeOf switch
        {
            "null" => SqlCellKind.Null,
            "integer" or "real" => KindOf(declared) == SqlCellKind.Boolean ? SqlCellKind.Boolean : SqlCellKind.Number,
            "blob" => SqlCellKind.Binary,
            _ => KindOf(declared) is SqlCellKind.Json or SqlCellKind.Timestamp ? KindOf(declared) : SqlCellKind.Text,
        };
}
