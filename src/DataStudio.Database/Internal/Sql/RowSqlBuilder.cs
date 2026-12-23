using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Internal.Sql;

/// <summary>
/// The skeleton of every statement the database browser runs against a relation's rows (AGENTS.md hard rule 4): the page read, the row and cell reads, the key read, the exact
/// count and the two reference checks. What an engine says differently is its <see cref="RowSqlDialect{TCell}" />; this class writes only what every engine writes the same.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is interpolated.</b> What the dialect answers, and words this class chooses. The names are the catalog's (the caller hands in the grant's names, never a URL's) and are
/// quoted by the dialect; every cursor, key and filter value is a parameter.
/// </para>
/// <para>
/// <b>The keyset is read raw.</b> The row key's columns, the sort column and the locator are selected a second time in their text form, apart from the cells, so a cursor is never
/// built out of a cut value.
/// </para>
/// <para>
/// <b>Two texts for a nullable sort, never <c>@p is null</c>.</b> A walk sorted <c>s nulls last, key</c> continues with <c>(s &gt; @s or s is null or (s = @s and key &gt;
/// @key))</c> from a row whose <c>s</c> was set, and with <c>(s is null and key &gt; @key)</c> from one whose <c>s</c> was NULL. Folding the two into one text with
/// <c>@s is null</c> leaves a parameter with no type to resolve, and would ask the planner to plan both walks at once.
/// </para>
/// <para>
/// <b>A composite key without row values</b> (<see cref="RowSqlDialect{TCell}.HasRowValues" />) is compared column by column, led by a bound on the first column alone so that an
/// index range starts there: <c>a &gt;= @k1 and (a &gt; @k1 or (a = @k1 and b &gt; @k2))</c>.
/// </para>
/// </remarks>
/// <typeparam name="TCell">Where one cell's expressions are in the select list.</typeparam>
internal sealed class RowSqlBuilder<TCell>
{
    private const string Alias = RowSqlDialect<TCell>.Alias;

    private readonly RowSqlDialect<TCell> dialect;

    /// <summary>Creates the builder of one engine's statements.</summary>
    /// <param name="dialect">What the engine says differently.</param>
    public RowSqlBuilder(RowSqlDialect<TCell> dialect)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        this.dialect = dialect;
    }

    /// <summary>The page read.</summary>
    /// <param name="spec">What to read.</param>
    /// <exception cref="ArgumentException">The spec does not hold together - a cursor for another walk, say.</exception>
    public RowSqlStatement<TCell> BuildList(TableRowListSpec spec)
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
            throw new ArgumentException(dialect.LocatorName + " paging reads the " + dialect.LocatorName + ".", nameof(spec));
        }

        var parameters = new RowSqlParameters();
        var sql = new StringBuilder("select ");
        var select = new RowSqlSelectList(sql);
        var relation = new RowSqlRelation(spec.Schema, spec.Name);

        List<int> keyOrdinals = [.. spec.KeyColumns.Select(column => select.Add(dialect.KeyText(dialect.Column(column))))];

        bool keyset = spec.Paging != TableRowPagingMode.Offset;
        int sortOrdinal = keyset && spec.SortColumn is { } sorted ? select.Add(dialect.KeyText(dialect.Column(sorted))) : -1;
        int locatorOrdinal = spec.SelectLocator ? select.Add(dialect.LocatorSelect) : -1;

        List<TCell> cells = [.. spec.Columns.Select(column => dialect.Cell(select, parameters, column, spec.Caps))];

        AppendFrom(sql, relation, select);

        List<string> predicates = [.. spec.Filter.Select((term, i) => Predicate(relation, term, i + 1, parameters))];

        if (keyset && spec.Cursor is { } cursor)
        {
            predicates.Add(Keyset(spec, relation, cursor, parameters));
        }
        else if (spec.Cursor is not null)
        {
            throw new ArgumentException("An offset page takes no cursor.", nameof(spec));
        }

        AppendWhere(sql, predicates);

        if (spec.StoredOrder || spec is { Paging: TableRowPagingMode.Locator, SortColumn: null, Descending: false })
        {
            sql.Append(spec.Filter.Count == 0 ? dialect.UnsortedLocatorWalk : dialect.FilteredLocatorWalk);
        }
        else if (OrderBy(spec) is { Count: > 0 } order)
        {
            sql.Append("order by ").Append(string.Join(", ", order)).Append('\n');
        }

        sql.Append(dialect.PageEnd(parameters, (long) spec.PageSize + 1, keyset ? null : spec.Offset));

        return new RowSqlStatement<TCell>(
            sql.ToString(),
            parameters.All,
            new RowSqlLayout<TCell>(spec.KeyColumns, keyOrdinals, sortOrdinal, locatorOrdinal, cells, []));
    }

    /// <summary>One row by its key (or, for a relation with none, by its locator), every column read under <paramref name="caps" />.</summary>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    /// <param name="columns">The cells to read.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, as the browser carries them, in key order.</param>
    /// <param name="locator">A locator to read by instead of a key.</param>
    /// <param name="caps">The caps.</param>
    public RowSqlStatement<TCell> BuildRow(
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

        var parameters = new RowSqlParameters();
        var sql = new StringBuilder("select ");
        var select = new RowSqlSelectList(sql);
        var relation = new RowSqlRelation(schema, name);

        List<int> keyOrdinals = [.. keyColumns.Select(column => select.Add(dialect.KeyText(dialect.Column(column))))];
        List<TCell> cells = [.. columns.Select(column => dialect.Cell(select, parameters, column, caps))];

        AppendFrom(sql, relation, select);
        AppendWhere(sql, ByKey(relation, keyColumns, keyValues, locator, parameters));
        sql.Append(dialect.OneRowEnd);

        return new RowSqlStatement<TCell>(sql.ToString(), parameters.All, new RowSqlLayout<TCell>(keyColumns, keyOrdinals, -1, -1, cells, []));
    }

    /// <summary>One cell of one row, whole, up to <paramref name="cap" /> bytes.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="column">The column.</param>
    /// <param name="keyColumns">The key columns - or empty, and <paramref name="locator" /> given.</param>
    /// <param name="keyValues">The key values, as the browser carries them, in key order.</param>
    /// <param name="locator">A locator to read by instead of a key.</param>
    /// <param name="cap">How many bytes to keep.</param>
    public RowSqlStatement<TCell> BuildCell(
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

        var parameters = new RowSqlParameters();
        var sql = new StringBuilder("select ");
        var select = new RowSqlSelectList(sql);
        var relation = new RowSqlRelation(schema, name);

        TCell cell = dialect.WholeCell(select, parameters, column, cap);

        AppendFrom(sql, relation, select);
        AppendWhere(sql, ByKey(relation, keyColumns, keyValues, locator, parameters));
        sql.Append(dialect.OneRowEnd);

        return new RowSqlStatement<TCell>(sql.ToString(), parameters.All, new RowSqlLayout<TCell>([], [], -1, -1, [cell], []));
    }

    /// <summary>The text of <paramref name="wanted" /> for one row by its key - the values a reference check compares with, never cut.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="keyColumns">The key columns.</param>
    /// <param name="keyValues">The key values.</param>
    /// <param name="wanted">The columns to read.</param>
    /// <param name="locator">A locator to read by instead of a key, where <see cref="RowSqlDialect{TCell}.OpensRowsByLocator" />; ignored otherwise.</param>
    public RowSqlStatement<TCell> BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        string? opened = dialect.OpensRowsByLocator ? locator : null;

        if (keyColumns.Count == 0 && opened is null)
        {
            throw new ArgumentException(
                dialect.OpensRowsByLocator ? "A key read needs a key or a " + dialect.LocatorName + "." : "A key read needs a key.",
                nameof(keyColumns));
        }

        var parameters = new RowSqlParameters();
        var sql = new StringBuilder("select ");
        var select = new RowSqlSelectList(sql);
        var relation = new RowSqlRelation(schema, name);

        List<int> keyOrdinals = [.. keyColumns.Select(column => select.Add(dialect.KeyText(dialect.Column(column))))];
        List<int> valueOrdinals = [.. wanted.Select(column => select.Add(dialect.KeyText(dialect.Column(column))))];

        // A row with nothing to compare - no key of its own and no key a reference points through - is still read, to say whether it is there: a select list is never empty.
        if (keyOrdinals.Count == 0 && valueOrdinals.Count == 0)
        {
            select.Add("1");
        }

        AppendFrom(sql, relation, select);
        AppendWhere(sql, ByKey(relation, keyColumns, keyValues, opened, parameters));
        sql.Append(dialect.OneRowEnd);

        return new RowSqlStatement<TCell>(sql.ToString(), parameters.All, new RowSqlLayout<TCell>(keyColumns, keyOrdinals, -1, -1, [], valueOrdinals));
    }

    /// <summary>Whether the parent row a foreign key names exists: <c>exists</c>, which stops at the first match, against the parent as the catalog names it.</summary>
    /// <param name="schema">The parent's schema.</param>
    /// <param name="table">The parent table.</param>
    /// <param name="columns">The parent's columns the key points at.</param>
    /// <param name="values">This row's values for them.</param>
    public RowSqlStatement<TCell> BuildExists(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values)
    {
        var parameters = new RowSqlParameters();

        string sql = "select exists (\n    select 1\n    from " + dialect.Relation(schema, table) + " as p\n    where "
            + string.Join("\n      and ", Equalities(new RowSqlRelation(schema, table), "p", columns, values, parameters, "v")) + ")" + dialect.ExistsEnd;

        return new RowSqlStatement<TCell>(sql, parameters.All, RowSqlLayout<TCell>.Scalar);
    }

    /// <summary>How many rows of a pointing table reference one row, bounded: a count over at most <paramref name="cap" /> matches, so a table of ten million is not scanned.</summary>
    /// <param name="schema">The pointing table's schema.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="values">The referenced row's values.</param>
    /// <param name="cap">How many matches to look at.</param>
    public RowSqlStatement<TCell> BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values, int cap)
    {
        var parameters = new RowSqlParameters();
        List<string> equalities = Equalities(new RowSqlRelation(schema, table), "c", columns, values, parameters, "v");

        string sql = "select " + dialect.CountExpression + "\nfrom (\n    select " + dialect.BoundedItem + "\n    from " + dialect.Relation(schema, table) + " as c\n    where "
            + string.Join("\n      and ", equalities) + "\n    "
            + dialect.BoundedEnd(parameters.Add("cap", RowSqlParameterKind.Count, dialect.BindCount(Math.Max(cap, 1)))) + ") as bounded";

        return new RowSqlStatement<TCell>(sql, parameters.All, RowSqlLayout<TCell>.Scalar);
    }

    /// <summary>
    /// The exact count: the whole relation, or - with a filter - at most <paramref name="cap" /> matching rows, so a filtered count is bounded the way an inbound count is.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="filter">The filter; empty for the whole relation.</param>
    /// <param name="cap">For a filtered count, how many matches to look at.</param>
    public RowSqlStatement<TCell> BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var parameters = new RowSqlParameters();
        var target = new RowSqlRelation(schema, name);
        string relation = dialect.Relation(schema, name) + " as " + Alias;

        if (filter.Count == 0)
        {
            return new RowSqlStatement<TCell>("select " + dialect.CountExpression + "\nfrom " + relation, [], RowSqlLayout<TCell>.Scalar);
        }

        List<string> predicates = [.. filter.Select((term, i) => Predicate(target, term, i + 1, parameters))];

        string sql = "select " + dialect.CountExpression + "\nfrom (\n    select " + dialect.BoundedItem + "\n    from " + relation + "\n    where "
            + string.Join("\n      and ", predicates) + "\n    "
            + dialect.BoundedEnd(parameters.Add("cap", RowSqlParameterKind.BigCount, Math.Max(cap, 1))) + ") as bounded";

        return new RowSqlStatement<TCell>(sql, parameters.All, RowSqlLayout<TCell>.Scalar);
    }

    /// <summary>The <c>from</c>, after the select list: the relation under its alias, then what the items added.</summary>
    private void AppendFrom(StringBuilder sql, RowSqlRelation relation, RowSqlSelectList select)
    {
        sql.Append("\nfrom ").Append(dialect.Relation(relation.Schema, relation.Name)).Append(" as " + Alias + "\n");
        select.AppendFromAdditions(sql);
    }

    private static void AppendWhere(StringBuilder sql, List<string> predicates)
    {
        for (int i = 0; i < predicates.Count; i++)
        {
            sql.Append(i == 0 ? "where " : "  and ").Append(predicates[i]).Append('\n');
        }
    }

    /// <summary>The predicate that starts a page where a cursor left off.</summary>
    private string Keyset(TableRowListSpec spec, RowSqlRelation relation, TableRowCursor cursor, RowSqlParameters parameters)
    {
        bool byLocator = spec.Paging == TableRowPagingMode.Locator;

        if (cursor.IsLocator != byLocator)
        {
            throw new ArgumentException("The cursor walks a different order.", nameof(spec));
        }

        IReadOnlyList<string> keyColumns = byLocator ? [] : spec.KeyColumns;
        int expected = byLocator ? 1 : keyColumns.Count;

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

        List<string> keys;
        List<string> bound;

        if (byLocator)
        {
            keys = [dialect.LocatorExpression];
            bound = [dialect.ComparedLocator(relation, parameters.Add("c", RowSqlParameterKind.Key, dialect.BindLocator(cursor.Key[0])))];
        }
        else
        {
            keys = [.. keyColumns.Select(dialect.Column)];
            bound = [.. keyColumns.Select((column, i) => dialect.Compared(
                relation,
                column,
                parameters.Add("k" + (i + 1).ToString(CultureInfo.InvariantCulture), RowSqlParameterKind.Key, dialect.BindKey(relation, keyColumns[i], cursor.Key[i]))))];
        }

        if (spec.SortColumn is not { } sortColumn)
        {
            // The key alone, in the key's own direction.
            return Past(keys, spec.Descending ? "<" : ">", bound);
        }

        string sort = dialect.Column(sortColumn);

        // The key tiebreak is always ascending, whatever the sort's direction: that is how OrderBy writes it.
        if (cursor.SortValue is null)
        {
            return "(" + sort + " is null and " + Past(keys, ">", bound) + ")";
        }

        string value = dialect.Compared(relation, sortColumn, parameters.Add("s", RowSqlParameterKind.Key, dialect.BindKey(relation, sortColumn, cursor.SortValue)));

        return "(" + sort + (spec.Descending ? " < " : " > ") + value
            + " or " + sort + " is null"
            + " or (" + sort + " = " + value + " and " + Past(keys, ">", bound) + "))";
    }

    /// <summary>
    /// The rows past a key, as a conjunction: <paramref name="comparison" /> is <c>&gt;</c> for an ascending walk and <c>&lt;</c> for a descending one. A single column is a
    /// plain comparison; several are a row of values where the engine has them, and are otherwise compared column by column behind a bound on the first.
    /// </summary>
    private string Past(List<string> keys, string comparison, List<string> bound)
    {
        if (keys.Count == 1)
        {
            return keys[0] + " " + comparison + " " + bound[0];
        }

        if (dialect.HasRowValues)
        {
            return "(" + string.Join(", ", keys) + ") " + comparison + " (" + string.Join(", ", bound) + ")";
        }

        List<string> ways = [];

        for (int i = 0; i < keys.Count; i++)
        {
            // The first i columns equal, the next one past.
            string way = string.Join(" and ", keys.Take(i).Select((key, j) => key + " = " + bound[j]).Append(keys[i] + " " + comparison + " " + bound[i]));
            ways.Add(i == 0 ? way : "(" + way + ")");
        }

        return keys[0] + " " + comparison + "= " + bound[0] + " and (" + string.Join(" or ", ways) + ")";
    }

    private List<string> OrderBy(TableRowListSpec spec)
    {
        List<string> order = [];
        string direction = spec.Descending ? " desc" : " asc";

        if (spec.SortColumn is { } sortColumn)
        {
            order.Add(dialect.Column(sortColumn) + direction + dialect.NullsLast);
        }

        // With no sort column the key is the order, in the asked direction; after a sort column it is a tiebreak, always ascending - which is what the keyset predicate assumes.
        string tail = spec.SortColumn is null && spec.Descending ? " desc" : string.Empty;

        if (spec.Paging == TableRowPagingMode.Locator || (spec.KeyColumns.Count == 0 && spec.SelectLocator))
        {
            order.Add(dialect.LocatorExpression + tail);
        }
        else if (spec.KeyColumns.Count > 0)
        {
            order.AddRange(spec.KeyColumns.Select(column => dialect.Column(column) + tail));
        }
        else
        {
            order.AddRange(spec.TieBreakColumns
                .Where(column => !string.Equals(column, spec.SortColumn, StringComparison.Ordinal))
                .Select(column => dialect.Column(column) + tail));
        }

        // Empty only for an offset page of a view none of whose columns can be ordered: there is nothing to order it by, and the page says so.
        if (order.Count == 0 && spec.Paging != TableRowPagingMode.Offset)
        {
            throw new ArgumentException("A keyset page needs an order.", nameof(spec));
        }

        return order;
    }

    private string Predicate(RowSqlRelation relation, RowFilterTerm term, int index, RowSqlParameters parameters)
    {
        string column = dialect.Column(term.Column);

        if (term.Operator == RowFilterOperator.IsNull)
        {
            return column + " is null";
        }

        if (term.Operator == RowFilterOperator.IsNotNull)
        {
            return column + " is not null";
        }

        string name = "f" + index.ToString(CultureInfo.InvariantCulture);

        // A substring is of the value's text, so what is searched for is bound as one, whatever it looks like.
        if (term.Operator == RowFilterOperator.Contains)
        {
            return dialect.Contains(column, parameters.Add(name, RowSqlParameterKind.Text, dialect.BindText(term.Value ?? string.Empty)));
        }

        string value = dialect.Compared(
            relation,
            term.Column,
            parameters.Add(name, RowSqlParameterKind.Key, dialect.BindFilter(relation, term.Column, term.Value ?? string.Empty, term.ValueQuoted)));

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

    private List<string> ByKey(
        RowSqlRelation relation,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        RowSqlParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(keyColumns);
        ArgumentNullException.ThrowIfNull(keyValues);

        if (keyColumns.Count == 0)
        {
            return locator is null
                ? throw new ArgumentException("A row is read by its key or by its " + dialect.LocatorName + ".", nameof(locator))
                : [dialect.LocatorExpression + " = " + dialect.ComparedLocator(relation, parameters.Add("c", RowSqlParameterKind.Key, dialect.BindLocator(locator)))];
        }

        return Equalities(relation, Alias, keyColumns, keyValues, parameters, "k");
    }

    private List<string> Equalities(
        RowSqlRelation relation,
        string alias,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> values,
        RowSqlParameters parameters,
        string prefix)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(values);

        if (columns.Count == 0 || columns.Count != values.Count)
        {
            throw new ArgumentException("Every column needs exactly one value.", nameof(values));
        }

        return
        [
            .. columns.Select((column, i) => alias + "." + dialect.Quote(column) + " = " + dialect.Compared(
                relation,
                column,
                parameters.Add(prefix + (i + 1).ToString(CultureInfo.InvariantCulture), RowSqlParameterKind.Key, dialect.BindKey(relation, column, values[i])))),
        ];
    }
}
