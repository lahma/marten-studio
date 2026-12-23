using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Internal.Sql;

/// <summary>
/// What one engine says differently in the statements of <see cref="RowSqlBuilder{TCell}" />. A module holds one instance, in its own builders' folder, and it is the only place
/// that engine's words are written.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a member may interpolate</b> is what hard rule 4 allows a builder: identifiers it quotes with <see cref="Quote" />, the expressions and placeholders it was handed, and
/// words of its own. Never a value - those go through <see cref="RowSqlParameters" /> - and never a type name from a request.
/// </para>
/// <para>
/// <b>A virtual member answers what most engines say</b>; an abstract one has no answer every engine would give.
/// </para>
/// </remarks>
/// <typeparam name="TCell">Where one cell's expressions are in the select list.</typeparam>
internal abstract class RowSqlDialect<TCell>
{
    /// <summary>The alias of the relation being read.</summary>
    public const string Alias = "t";

    /// <summary>What names a row's locator, in a message.</summary>
    public abstract string LocatorName { get; }

    /// <summary>The locator as a predicate compares it and an order sorts by it, on <see cref="Alias" />.</summary>
    public abstract string LocatorExpression { get; }

    /// <summary>The locator as the select list reads it, in the text form a cursor and a row's address carry.</summary>
    public abstract string LocatorSelect { get; }

    /// <summary>
    /// Whether a relation with no key has its rows read by the locator on their own, so that a key read takes the locator in a key's place. The row and cell reads take a
    /// locator either way.
    /// </summary>
    public abstract bool OpensRowsByLocator { get; }

    /// <summary>
    /// Whether the engine compares rows of values, <c>(a, b) &gt; (@k1, @k2)</c>. Without them a composite key's position is written column by column.
    /// </summary>
    public virtual bool HasRowValues => true;

    /// <summary>What follows a sort's direction so that the NULLs come last, which is the order the keyset predicate assumes.</summary>
    public virtual string NullsLast => " nulls last";

    /// <summary>The end of a read of one row.</summary>
    public abstract string OneRowEnd { get; }

    /// <summary>The expression that counts rows.</summary>
    public virtual string CountExpression => "count(*)";

    /// <summary>What the subquery of a bounded count selects, which some engines need to name.</summary>
    public virtual string BoundedItem => "1";

    /// <summary>What follows <c>select exists (…)</c>, for an engine that cannot select without a <c>from</c>.</summary>
    public virtual string ExistsEnd => string.Empty;

    /// <summary>
    /// What an unsorted, forward page walked by the locator writes between its <c>where</c> and its end: the order that makes the walk visit every row once.
    /// </summary>
    public virtual string UnsortedLocatorWalk => "order by " + LocatorExpression + "\n";

    /// <summary>
    /// <see cref="UnsortedLocatorWalk" /> for a page with a filter, for an engine whose walk would keep an index from serving the filter. It must still visit every row once.
    /// </summary>
    public virtual string FilteredLocatorWalk => UnsortedLocatorWalk;

    /// <summary>A name, quoted.</summary>
    /// <param name="name">The name, as the catalog spells it.</param>
    /// <exception cref="ArgumentException">The name is one the dialect refuses to quote.</exception>
    public abstract string Quote(string name);

    /// <summary>A relation, as a <c>from</c> writes it.</summary>
    /// <param name="schema">The schema, as the catalog spells it.</param>
    /// <param name="name">The name, as the catalog spells it.</param>
    public virtual string Relation(string schema, string name) => Quote(schema) + "." + Quote(name);

    /// <summary>A column of the relation being read.</summary>
    /// <param name="name">The column, as the catalog spells it.</param>
    public string Column(string name) => Alias + "." + Quote(name);

    /// <summary>A key's or a sort value's text form in the select list, which a cursor and a row's address are built from.</summary>
    /// <param name="expression">The column.</param>
    public abstract string KeyText(string expression);

    /// <summary>One cell of a list or of a row's detail: its items in the select list, and where they are.</summary>
    /// <param name="select">The select list.</param>
    /// <param name="parameters">The statement's parameters; a cap every cell shares is bound once.</param>
    /// <param name="column">The column.</param>
    /// <param name="caps">The caps.</param>
    public abstract TCell Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps);

    /// <summary>One cell whole, up to <paramref name="cap" /> bytes: the only items of its statement.</summary>
    /// <param name="select">The select list.</param>
    /// <param name="parameters">The statement's parameters.</param>
    /// <param name="column">The column.</param>
    /// <param name="cap">How many bytes to keep.</param>
    public abstract TCell WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap);

    /// <summary>What a key or a cursor's sort value, as the browser carries it, is bound as.</summary>
    /// <param name="value">The text.</param>
    public abstract object BindKey(string value);

    /// <summary>What the value of one column is bound as, for an engine that binds by the column's type.</summary>
    /// <param name="relation">The relation the column is of.</param>
    /// <param name="column">The column, as the catalog spells it.</param>
    /// <param name="value">The text.</param>
    public virtual object BindKey(RowSqlRelation relation, string column, string value) => BindKey(value);

    /// <summary>What a locator, as the browser carries it, is bound as: as a key, unless the engine's locator is of a type no key has.</summary>
    /// <param name="value">The text.</param>
    public virtual object BindLocator(string value) => BindKey(value);

    /// <summary>What a filter's value is bound as, for a comparison.</summary>
    /// <param name="value">The value, quotes removed.</param>
    /// <param name="quoted">Whether it was written in quotes.</param>
    public abstract object BindFilter(string value, bool quoted);

    /// <summary>What a filter's value for one column is bound as, for an engine that binds by the column's type.</summary>
    /// <param name="relation">The relation the column is of.</param>
    /// <param name="column">The column, as the catalog spells it.</param>
    /// <param name="value">The value, quotes removed.</param>
    /// <param name="quoted">Whether it was written in quotes.</param>
    public virtual object BindFilter(RowSqlRelation relation, string column, string value, bool quoted) => BindFilter(value, quoted);

    /// <summary>What the text a column is searched for is bound as.</summary>
    /// <param name="value">The text.</param>
    public virtual object BindText(string value) => value;

    /// <summary>What a number of rows is bound as.</summary>
    /// <param name="value">The number.</param>
    public virtual object BindCount(int value) => value;

    /// <summary>How a bound key, cursor or filter value is written where it is compared with a column.</summary>
    /// <param name="relation">The relation the column is of.</param>
    /// <param name="column">The column, as the catalog spells it.</param>
    /// <param name="parameter">The text that stands for the value.</param>
    public virtual string Compared(RowSqlRelation relation, string column, string parameter) => parameter;

    /// <summary>How a bound locator is written where it is compared with <see cref="LocatorExpression" />.</summary>
    /// <param name="relation">The relation read.</param>
    /// <param name="parameter">The text that stands for the value.</param>
    public virtual string ComparedLocator(RowSqlRelation relation, string parameter) => parameter;

    /// <summary>The "contains" filter: a case-insensitive substring of the column's text.</summary>
    /// <param name="column">The column.</param>
    /// <param name="parameter">The text that stands for what is searched for.</param>
    public abstract string Contains(string column, string parameter);

    /// <summary>
    /// The end of a page: the clause that keeps <paramref name="rows" /> rows and skips <paramref name="offset" /> of them, and the parameters it needs, bound in the order the
    /// clause wants them.
    /// </summary>
    /// <param name="parameters">The statement's parameters.</param>
    /// <param name="rows">The rows to read: one more than the page shows.</param>
    /// <param name="offset">The offset of an offset page, or <see langword="null" /> for a keyset page.</param>
    public abstract string PageEnd(RowSqlParameters parameters, long rows, int? offset);

    /// <summary>The end of the subquery of a bounded count: the clause that keeps at most the bound number of rows.</summary>
    /// <param name="parameter">The text that stands for the number.</param>
    public abstract string BoundedEnd(string parameter);
}
