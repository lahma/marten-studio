using System.Globalization;
using System.Text;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>One parameter: its name and its value, a <see cref="long" />, a <see cref="double" />, a <see cref="string" /> or the bytes of a blob. Values never reach the SQL text.</summary>
/// <param name="Name">The name, without the <c>@</c>.</param>
/// <param name="Value">The value.</param>
internal sealed record SqliteRowParameter(string Name, object Value);

/// <summary>Where one cell's expressions are in the select list.</summary>
/// <param name="Column">The column.</param>
/// <param name="Type">Its declared type, empty when it declares none.</param>
/// <param name="TypeOrdinal">The ordinal of <c>typeof(value)</c>: what the value in this row is, which the declared type does not say.</param>
/// <param name="ValueOrdinal">The value's (or its cut text's) ordinal.</param>
/// <param name="LengthOrdinal">The ordinal of the value's length in bytes.</param>
/// <param name="RealOrdinal">The ordinal of the value itself where it is a real (SQLite prints one to 15 digits, so a link built from the cell needs the number), or -1 for a statement that does not select it.</param>
internal sealed record SqliteCellLayout(string Column, string Type, int TypeOrdinal, int ValueOrdinal, int LengthOrdinal, int RealOrdinal = -1);

/// <summary>What a reader of a built statement needs to know about its select list.</summary>
/// <param name="KeyColumns">The row key's columns, in key order.</param>
/// <param name="KeyOrdinals">The text of each of <paramref name="KeyColumns" />.</param>
/// <param name="SortOrdinal">The text of the sort column, or <c>-1</c>.</param>
/// <param name="LocatorOrdinal">The text of the row id, or <c>-1</c>.</param>
/// <param name="Cells">The cells, in display order.</param>
/// <param name="ValueOrdinals">For the key read of <see cref="SqliteRowQueryBuilder.BuildKeyRead" />, the text of each wanted column.</param>
internal sealed record SqliteRowLayout(
    IReadOnlyList<string> KeyColumns,
    IReadOnlyList<int> KeyOrdinals,
    int SortOrdinal,
    int LocatorOrdinal,
    IReadOnlyList<SqliteCellLayout> Cells,
    IReadOnlyList<int> ValueOrdinals)
{
    /// <summary>A statement with nothing to lay out - a count, an existence check.</summary>
    public static SqliteRowLayout Scalar { get; } = new([], [], -1, -1, [], []);
}

/// <summary>A built statement: its text, its parameters, and where its columns are.</summary>
/// <param name="Sql">The exact text sent - the "Show SQL" disclosure's.</param>
/// <param name="Parameters">The parameters.</param>
/// <param name="Layout">Where each part of a row is.</param>
internal sealed record SqliteRowStatement(string Sql, IReadOnlyList<SqliteRowParameter> Parameters, SqliteRowLayout Layout) : IRowStatement
{
    /// <summary>The parameter names as the SQL spells them - what "Show SQL" shows, never the values.</summary>
    public IReadOnlyList<string> ParameterNames => [.. Parameters.Select(static x => "@" + x.Name)];

    /// <inheritdoc />
    public IEnumerable<string?> BoundText => Parameters.Select(static x => x.Value as string);

    /// <summary>A command for this statement on <paramref name="connection" />.</summary>
    /// <param name="connection">The runner's connection.</param>
    public SqliteCommand CreateCommand(SqliteConnection connection)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = Sql;

        foreach (SqliteRowParameter parameter in Parameters)
        {
            command.Parameters.AddWithValue("@" + parameter.Name, parameter.Value);
        }

        return command;
    }
}

/// <summary>
/// Every statement the database browser runs against a SQLite relation's rows (AGENTS.md hard rule 4): the page read, the row and cell reads, the exact count, the probe, and the two
/// reference checks.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is interpolated.</b> Quoted identifiers - the relation's schema and name and its column names, as the catalog spells them - and keywords and operators this class chooses.
/// Nothing else: no value, no type name. Every cursor, key and filter value is a parameter (<see cref="SqliteValues.Bind" />).
/// </para>
/// <para>
/// <b>The cell's kind is the value's, not the column's.</b> A column declares an affinity and each row holds a value of its own type, so every cell is read with <c>typeof(value)</c>
/// beside it. Cells are cut in the engine: a text cell is <c>substr(value, 1, cap + 1)</c> (characters; the reader cuts the one more to the byte cap), a blob's is its first bytes,
/// and the length in bytes is <c>length(cast(value as blob))</c> for either.
/// </para>
/// <para>
/// <b>The keyset is read raw</b>, apart from the cells, as <c>cast(value as text)</c> (a blob as <c>x'HEX'</c>), so a cursor is never built out of a cut value. A walk sorted
/// <c>s nulls last, key</c> continues with <c>(s &gt; @s or s is null or (s = @s and key &gt; @key))</c> from a row whose <c>s</c> was set and with <c>(s is null and key &gt; @key)</c>
/// from one whose <c>s</c> was NULL, with row values for a key of more than one column (SQLite 3.15).
/// </para>
/// </remarks>
internal static class SqliteRowQueryBuilder
{
    /// <summary>The alias of the relation being read.</summary>
    private const string Alias = "t";

    /// <summary>What follows the relation's name in a <c>from</c>.</summary>
    private const string AsAlias = " as " + Alias + "\n";

    /// <summary>What names a row's id.</summary>
    internal const string Locator = "rowid";

    /// <summary>The page read.</summary>
    /// <exception cref="ArgumentException">The spec does not hold together - a cursor for another walk, say.</exception>
    public static SqliteRowStatement BuildList(TableRowListSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentOutOfRangeException.ThrowIfLessThan(spec.PageSize, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(spec.Offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(spec.Offset, DatabaseBrowserLimits.MaxOffset);

        if (spec.Paging == TableRowPagingMode.Key && spec.KeyColumns.Count == 0)
        {
            throw new ArgumentException("Keyset paging needs a key.", nameof(spec));
        }

        if (spec.Paging == TableRowPagingMode.Locator && !spec.SelectLocator)
        {
            throw new ArgumentException("rowid paging reads the rowid.", nameof(spec));
        }

        Parameters parameters = new();
        StringBuilder sql = new("select ");
        SelectList items = new(sql);

        List<int> keyOrdinals = [.. spec.KeyColumns.Select(column => items.Add(TextOf(Column(column))))];

        bool keyset = spec.Paging != TableRowPagingMode.Offset;
        int sortOrdinal = keyset && spec.SortColumn is { } sorted ? items.Add(TextOf(Column(sorted))) : -1;
        int locatorOrdinal = spec.SelectLocator ? items.Add("'i:' || " + Alias + "." + Locator) : -1;

        List<SqliteCellLayout> cells = [.. spec.Columns.Select(column => Cell(items, parameters, column, spec.Caps))];

        sql.Append("\nfrom ").Append(Relation(spec.Schema, spec.Name)).Append(AsAlias);

        List<string> predicates = [.. spec.Filter.Select((term, i) => Predicate(term, i + 1, parameters))];

        if (keyset && spec.Cursor is { } cursor)
        {
            predicates.Add(Keyset(spec, cursor, parameters));
        }
        else if (spec.Cursor is not null)
        {
            throw new ArgumentException("An offset page takes no cursor.", nameof(spec));
        }

        AppendWhere(sql, predicates);

        List<string> order = OrderBy(spec);

        if (order.Count > 0)
        {
            sql.Append("order by ").Append(string.Join(", ", order)).Append('\n');
        }

        sql.Append("limit ").Append(parameters.Add("limit", (long) spec.PageSize + 1));

        if (!keyset)
        {
            sql.Append(" offset ").Append(parameters.Add("offset", (long) spec.Offset));
        }

        return new SqliteRowStatement(sql.ToString(), parameters.All, new SqliteRowLayout(spec.KeyColumns, keyOrdinals, sortOrdinal, locatorOrdinal, cells, []));
    }

    /// <summary>One row by its key (or, for a relation with none, by its <c>rowid</c>), every column read under <paramref name="caps" />.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="columns">The cells to read.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, as the browser carries them.</param>
    /// <param name="locator">A <c>rowid</c> to read by instead of a key.</param>
    /// <param name="caps">The caps.</param>
    public static SqliteRowStatement BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(caps);

        Parameters parameters = new();
        StringBuilder sql = new("select ");
        SelectList items = new(sql);

        List<int> keyOrdinals = [.. keyColumns.Select(column => items.Add(TextOf(Column(column))))];
        List<SqliteCellLayout> cells = [.. columns.Select(column => Cell(items, parameters, column, caps))];

        sql.Append("\nfrom ").Append(Relation(schema, name)).Append(AsAlias);
        AppendWhere(sql, ByKey(keyColumns, keyValues, locator, parameters));
        sql.Append("limit 1");

        return new SqliteRowStatement(sql.ToString(), parameters.All, new SqliteRowLayout(keyColumns, keyOrdinals, -1, -1, cells, []));
    }

    /// <summary>One cell of one row, whole, up to <paramref name="cap" /> bytes (a blob's first bytes; a text's first <paramref name="cap" /> + 1 characters, which the reader cuts).</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="column">The column.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, as the browser carries them.</param>
    /// <param name="locator">A <c>rowid</c> to read by instead of a key.</param>
    /// <param name="cap">How many bytes to keep.</param>
    public static SqliteRowStatement BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);

        Parameters parameters = new();
        StringBuilder sql = new("select ");
        SelectList items = new(sql);

        string reference = Column(column.Name);
        string bytes = parameters.Add("bytes", (long) cap);
        string chars = parameters.Add("cap", (long) cap + 1);

        int type = items.Add("typeof(" + reference + ")");
        int value = items.Add("case typeof(" + reference + ") when 'blob' then substr(" + reference + ", 1, " + bytes + ") else substr(" + reference + ", 1, " + chars + ") end");
        int length = items.Add("length(cast(" + reference + " as blob))");

        sql.Append("\nfrom ").Append(Relation(schema, name)).Append(AsAlias);
        AppendWhere(sql, ByKey(keyColumns, keyValues, locator, parameters));
        sql.Append("limit 1");

        return new SqliteRowStatement(
            sql.ToString(),
            parameters.All,
            new SqliteRowLayout([], [], -1, -1, [new SqliteCellLayout(column.Name, column.Type, type, value, length)], []));
    }

    /// <summary>The text of <paramref name="wanted" /> for one row by its key - the values a reference check compares with, never cut.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="keyColumns">The key columns.</param>
    /// <param name="keyValues">The key values.</param>
    /// <param name="wanted">The columns to read.</param>
    /// <param name="locator">A <c>rowid</c> to read by instead of a key.</param>
    public static SqliteRowStatement BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        if (keyColumns.Count == 0 && locator is null)
        {
            throw new ArgumentException("A key read needs a key or a rowid.", nameof(keyColumns));
        }

        Parameters parameters = new();
        StringBuilder sql = new("select ");
        SelectList items = new(sql);

        List<int> keyOrdinals = [.. keyColumns.Select(column => items.Add(TextOf(Column(column))))];
        List<int> valueOrdinals = [.. wanted.Select(column => items.Add(TextOf(Column(column))))];

        // A row with nothing to compare - no key of its own and no key a reference points through (sqlite_stat1, a plain table with no key) - is still read, to say whether it is there: a
        // select list is never empty.
        if (keyOrdinals.Count == 0 && valueOrdinals.Count == 0)
        {
            items.Add("1");
        }

        sql.Append("\nfrom ").Append(Relation(schema, name)).Append(AsAlias);
        AppendWhere(sql, ByKey(keyColumns, keyValues, locator, parameters));
        sql.Append("limit 1");

        return new SqliteRowStatement(sql.ToString(), parameters.All, new SqliteRowLayout(keyColumns, keyOrdinals, -1, -1, [], valueOrdinals));
    }

    /// <summary>Whether the parent row a foreign key names exists: <c>exists</c>, which stops at the first match.</summary>
    /// <param name="schema">The parent's schema.</param>
    /// <param name="table">The parent table.</param>
    /// <param name="columns">The parent's columns the key points at.</param>
    /// <param name="values">This row's values for them.</param>
    public static SqliteRowStatement BuildExists(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values)
    {
        Parameters parameters = new();

        string sql = "select exists (\n    select 1\n    from " + Relation(schema, table) + " as p\n    where "
            + string.Join("\n      and ", Equalities("p", columns, values, parameters)) + ")";

        return new SqliteRowStatement(sql, parameters.All, SqliteRowLayout.Scalar);
    }

    /// <summary>How many rows of a pointing table reference one row, bounded: <c>count(*)</c> over at most <see cref="DatabaseBrowserLimits.InboundCap" /> matches.</summary>
    /// <param name="schema">The pointing table's schema.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="values">The referenced row's values.</param>
    public static SqliteRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values)
    {
        Parameters parameters = new();
        List<string> equalities = Equalities("c", columns, values, parameters);

        string sql = "select count(*)\nfrom (\n    select 1\n    from " + Relation(schema, table) + " as c\n    where "
            + string.Join("\n      and ", equalities) + "\n    limit " + parameters.Add("cap", (long) Math.Max(DatabaseBrowserLimits.InboundCap, 1)) + ") as bounded";

        return new SqliteRowStatement(sql, parameters.All, SqliteRowLayout.Scalar);
    }

    /// <summary>The exact count: the whole relation, or - with a filter - at most <paramref name="cap" /> matching rows.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="filter">The filter; empty for the whole relation.</param>
    /// <param name="cap">For a filtered count, how many matches to look at.</param>
    public static SqliteRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap)
    {
        ArgumentNullException.ThrowIfNull(filter);

        Parameters parameters = new();
        string relation = Relation(schema, name) + " as " + Alias;

        if (filter.Count == 0)
        {
            return new SqliteRowStatement("select count(*)\nfrom " + relation, [], SqliteRowLayout.Scalar);
        }

        List<string> predicates = [.. filter.Select((term, i) => Predicate(term, i + 1, parameters))];

        string sql = "select count(*)\nfrom (\n    select 1\n    from " + relation + "\n    where "
            + string.Join("\n      and ", predicates) + "\n    limit " + parameters.Add("cap", Math.Max(cap, 1)) + ") as bounded";

        return new SqliteRowStatement(sql, parameters.All, SqliteRowLayout.Scalar);
    }

    /// <summary>
    /// The probe of whether a relation holds more than <paramref name="threshold" /> rows: <c>limit 1 offset threshold</c> answers a row exactly when it does, and walks no more
    /// than <paramref name="threshold" /> rows to say so.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    public static SqliteRowStatement BuildProbe(string schema, string name, long threshold)
    {
        Parameters parameters = new();
        string sql = "select 1 from " + Relation(schema, name) + " limit 1 offset " + parameters.Add("threshold", Math.Max(threshold, 0));

        return new SqliteRowStatement(sql, parameters.All, SqliteRowLayout.Scalar);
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

    private static SqliteCellLayout Cell(SelectList items, Parameters parameters, TableRowColumnRead column, TableRowCaps caps)
    {
        string reference = Column(column.Name);
        string bytes = parameters.Once("bytes", caps.Binary);
        string chars = KindOf(column.Type) == SqlCellKind.Json
            ? parameters.Once("jsonCap", checked((long) caps.Json + 1))
            : parameters.Once("cap", checked((long) caps.Text + 1));

        int type = items.Add("typeof(" + reference + ")");
        int value = items.Add("case typeof(" + reference + ") when 'blob' then substr(" + reference + ", 1, " + bytes + ") else substr(" + reference + ", 1, " + chars + ") end");
        int length = items.Add("length(cast(" + reference + " as blob))");

        // A real's own value beside its text: SQLite prints a real to 15 digits, and a link built from the cell must name the value the row holds.
        int real = items.Add("case typeof(" + reference + ") when 'real' then " + reference + " end");

        return new SqliteCellLayout(column.Name, column.Type, type, value, length, real);
    }

    private static string Keyset(TableRowListSpec spec, TableRowCursor cursor, Parameters parameters)
    {
        bool locator = spec.Paging == TableRowPagingMode.Locator;

        if (cursor.IsLocator != locator)
        {
            throw new ArgumentException("The cursor walks a different order.", nameof(spec));
        }

        IReadOnlyList<string> keyColumns = locator ? [] : spec.KeyColumns;
        int expected = locator ? 1 : keyColumns.Count;

        if (cursor.Key.Count != expected)
        {
            throw new ArgumentException(
                "The cursor has " + cursor.Key.Count.ToString(CultureInfo.InvariantCulture) + " key values and the walk has " + expected.ToString(CultureInfo.InvariantCulture) + ".",
                nameof(spec));
        }

        if (!string.Equals(cursor.SortColumn, spec.SortColumn, StringComparison.Ordinal) || cursor.Descending != spec.Descending)
        {
            throw new ArgumentException("The cursor belongs to a different sort.", nameof(spec));
        }

        string keyExpression;
        string keyParameters;

        if (locator)
        {
            keyExpression = Alias + "." + Locator;
            keyParameters = parameters.Add("c", SqliteValues.Bind(cursor.Key[0]));
        }
        else if (keyColumns.Count == 1)
        {
            keyExpression = Column(keyColumns[0]);
            keyParameters = parameters.Add("k1", SqliteValues.Bind(cursor.Key[0]));
        }
        else
        {
            keyExpression = "(" + string.Join(", ", keyColumns.Select(Column)) + ")";
            keyParameters = "(" + string.Join(", ", cursor.Key.Select((value, i) => parameters.Add("k" + (i + 1).ToString(CultureInfo.InvariantCulture), SqliteValues.Bind(value)))) + ")";
        }

        if (spec.SortColumn is not { } sortColumn)
        {
            // The key alone: a plain row-value comparison, in the key's own direction.
            return keyExpression + (spec.Descending ? " < " : " > ") + keyParameters;
        }

        string sort = Column(sortColumn);

        // The key tiebreak is always ascending, whatever the sort's direction: that is how OrderBy writes it.
        if (cursor.SortValue is null)
        {
            return "(" + sort + " is null and " + keyExpression + " > " + keyParameters + ")";
        }

        string value = parameters.Add("s", SqliteValues.Bind(cursor.SortValue));

        return "(" + sort + (spec.Descending ? " < " : " > ") + value
            + " or " + sort + " is null"
            + " or (" + sort + " = " + value + " and " + keyExpression + " > " + keyParameters + "))";
    }

    private static List<string> OrderBy(TableRowListSpec spec)
    {
        List<string> order = [];
        string direction = spec.Descending ? " desc" : " asc";

        if (spec.SortColumn is { } sortColumn)
        {
            order.Add(Column(sortColumn) + direction + " nulls last");
        }

        // With no sort column the key is the order, in the asked direction; after a sort column it is a tiebreak, always ascending - which is what the keyset predicate assumes.
        string tail = spec.SortColumn is null && spec.Descending ? " desc" : string.Empty;

        if (spec.Paging == TableRowPagingMode.Locator || (spec.KeyColumns.Count == 0 && spec.SelectLocator))
        {
            order.Add(Alias + "." + Locator + tail);
        }
        else if (spec.KeyColumns.Count > 0)
        {
            order.AddRange(spec.KeyColumns.Select(column => Column(column) + tail));
        }
        else
        {
            order.AddRange(spec.TieBreakColumns
                .Where(column => !string.Equals(column, spec.SortColumn, StringComparison.Ordinal))
                .Select(column => Column(column) + tail));
        }

        if (order.Count == 0 && spec.Paging != TableRowPagingMode.Offset)
        {
            throw new ArgumentException("A keyset page needs an order.", nameof(spec));
        }

        return order;
    }

    private static string Predicate(RowFilterTerm term, int index, Parameters parameters)
    {
        string column = Column(term.Column);

        if (term.Operator == RowFilterOperator.IsNull)
        {
            return column + " is null";
        }

        if (term.Operator == RowFilterOperator.IsNotNull)
        {
            return column + " is not null";
        }

        string name = "f" + index.ToString(CultureInfo.InvariantCulture);

        // A substring is of the value's text, so it is always bound as one: "5" finds "15", which a number would not.
        if (term.Operator == RowFilterOperator.Contains)
        {
            return "instr(lower(cast(" + column + " as text)), lower(" + parameters.Add(name, term.Value ?? string.Empty) + ")) > 0";
        }

        string value = parameters.Add(name, SqliteValues.BindFilter(term.Value ?? string.Empty, term.ValueQuoted));

        return term.Operator switch
        {
            RowFilterOperator.Equal => column + " = " + value,
            RowFilterOperator.NotEqual => column + " <> " + value,
            RowFilterOperator.LessThan => column + " < " + value,
            RowFilterOperator.LessThanOrEqual => column + " <= " + value,
            RowFilterOperator.GreaterThan => column + " > " + value,
            RowFilterOperator.GreaterThanOrEqual => column + " >= " + value,
            _ => throw new ArgumentException(term.Operator + " is not an operator the builder emits.", nameof(term)),
        };
    }

    private static List<string> ByKey(IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, Parameters parameters)
    {
        ArgumentNullException.ThrowIfNull(keyColumns);
        ArgumentNullException.ThrowIfNull(keyValues);

        if (keyColumns.Count == 0)
        {
            return locator is null
                ? throw new ArgumentException("A row is read by its key or by its rowid.", nameof(locator))
                : [Alias + "." + Locator + " = " + parameters.Add("c", SqliteValues.Bind(locator))];
        }

        return Equalities(Alias, keyColumns, keyValues, parameters, "k");
    }

    private static List<string> Equalities(string alias, IReadOnlyList<string> columns, IReadOnlyList<string> values, Parameters parameters, string prefix = "v")
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(values);

        if (columns.Count == 0 || columns.Count != values.Count)
        {
            throw new ArgumentException("Every column needs exactly one value.", nameof(values));
        }

        return
        [
            .. columns.Select((column, i) => alias + "." + Quote(column) + " = "
                + parameters.Add(prefix + (i + 1).ToString(CultureInfo.InvariantCulture), SqliteValues.Bind(values[i]))),
        ];
    }

    private static void AppendWhere(StringBuilder sql, List<string> predicates)
    {
        for (int i = 0; i < predicates.Count; i++)
        {
            sql.Append(i == 0 ? "where " : "  and ").Append(predicates[i]).Append('\n');
        }
    }

    /// <summary>
    /// A value as a key (<see cref="SqliteValues" />): its storage class and its value. An integer, a text and a blob are written here; a real is the value itself, because SQLite's own text
    /// for it keeps 15 digits and the reader writes the shortest form that reads back as the same double.
    /// </summary>
    private static string TextOf(string expression) =>
        "case typeof(" + expression + ") when 'integer' then 'i:' || " + expression + " when 'real' then " + expression
        + " when 'text' then 't:' || " + expression + " when 'blob' then 'b:' || hex(" + expression + ") else 'n:' end";

    private static string Column(string name) => Alias + "." + Quote(name);

    private static string Quote(string name) =>
        SqliteSqlText.Quote(name) ?? throw new ArgumentException("A name that cannot be quoted is never read.", nameof(name));

    private static string Relation(string schema, string name) => Quote(schema) + "." + Quote(name);

    /// <summary>The select list, one item per line, counting ordinals as it goes.</summary>
    private sealed class SelectList(StringBuilder sql)
    {
        private int count;

        public int Add(string expression)
        {
            if (count > 0)
            {
                sql.Append(",\n       ");
            }

            sql.Append(expression);
            return count++;
        }
    }

    /// <summary>The parameters, named once each.</summary>
    private sealed class Parameters
    {
        private readonly List<SqliteRowParameter> all = [];

        public IReadOnlyList<SqliteRowParameter> All => all;

        public string Add(string name, object value)
        {
            if (all.Any(x => string.Equals(x.Name, name, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("Parameter @" + name + " is already bound.");
            }

            all.Add(new SqliteRowParameter(name, value));
            return "@" + name;
        }

        /// <summary>A parameter shared by every cell that needs it - one cap, however many columns.</summary>
        public string Once(string name, object value)
        {
            if (!all.Any(x => string.Equals(x.Name, name, StringComparison.Ordinal)))
            {
                all.Add(new SqliteRowParameter(name, value));
            }

            return "@" + name;
        }
    }
}
