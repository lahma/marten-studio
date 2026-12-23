using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// What SQLite says differently in the database kit's row statements (<see cref="RowSqlBuilder{TCell}" />): the row id, a value's text tagged with its own storage class, the
/// <c>typeof</c> read beside every cell and the engine-side caps. How the statements are written, and why, is <see cref="SqliteRowQueryBuilder" />'s remarks.
/// </summary>
internal sealed class SqliteRowDialect : RowSqlDialect<SqliteCellLayout>
{
    /// <summary>The one instance: it holds no state.</summary>
    public static SqliteRowDialect Instance { get; } = new();

    /// <inheritdoc />
    public override string LocatorName => SqliteRowQueryBuilder.Locator;

    /// <inheritdoc />
    public override string LocatorExpression => Alias + "." + SqliteRowQueryBuilder.Locator;

    /// <inheritdoc />
    public override string LocatorSelect => "'i:' || " + Alias + "." + SqliteRowQueryBuilder.Locator;

    /// <inheritdoc />
    public override bool OpensRowsByLocator => true;

    /// <inheritdoc />
    public override string OneRowEnd => "limit 1";

    /// <inheritdoc />
    public override string Quote(string name) =>
        SqliteSqlText.Quote(name) ?? throw new ArgumentException("A name that cannot be quoted is never read.", nameof(name));

    /// <summary>
    /// A value as a key (<see cref="SqliteValues" />): its storage class and its value. An integer, a text and a blob are written here; a real is the value itself, because SQLite's own text
    /// for it keeps 15 digits and the reader writes the shortest form that reads back as the same double.
    /// </summary>
    public override string KeyText(string expression) =>
        "case typeof(" + expression + ") when 'integer' then 'i:' || " + expression + " when 'real' then " + expression
        + " when 'text' then 't:' || " + expression + " when 'blob' then 'b:' || hex(" + expression + ") else 'n:' end";

    /// <inheritdoc />
    public override SqliteCellLayout Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps)
    {
        string reference = Column(column.Name);
        string bytes = parameters.Once("bytes", RowSqlParameterKind.Count, caps.Binary);
        string chars = SqliteRowQueryBuilder.KindOf(column.Type) == SqlCellKind.Json
            ? parameters.Once("jsonCap", RowSqlParameterKind.BigCount, checked((long) caps.Json + 1))
            : parameters.Once("cap", RowSqlParameterKind.BigCount, checked((long) caps.Text + 1));

        int type = select.Add("typeof(" + reference + ")");
        int value = select.Add(Cut(reference, bytes, chars));
        int length = select.Add(Length(reference));

        // A real's own value beside its text: SQLite prints a real to 15 digits, and a link built from the cell must name the value the row holds.
        int real = select.Add("case typeof(" + reference + ") when 'real' then " + reference + " end");

        return new SqliteCellLayout(column.Name, column.Type, type, value, length, real);
    }

    /// <inheritdoc />
    public override SqliteCellLayout WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap)
    {
        string reference = Column(column.Name);
        string bytes = parameters.Add("bytes", RowSqlParameterKind.BigCount, (long) cap);
        string chars = parameters.Add("cap", RowSqlParameterKind.BigCount, (long) cap + 1);

        int type = select.Add("typeof(" + reference + ")");
        int value = select.Add(Cut(reference, bytes, chars));
        int length = select.Add(Length(reference));

        return new SqliteCellLayout(column.Name, column.Type, type, value, length);
    }

    /// <summary>The value as the class the key says it is.</summary>
    public override object BindKey(string value) => SqliteValues.Bind(value);

    /// <summary>By what the filter grammar parsed, never by how the value looks (<see cref="SqliteValues.BindFilter" />).</summary>
    public override object BindFilter(string value, bool quoted) => SqliteValues.BindFilter(value, quoted);

    /// <summary>A 64-bit integer, which is SQLite's only one.</summary>
    public override object BindCount(int value) => (long) value;

    /// <summary>A substring is of the value's text, so what is searched for is bound as one: "5" finds "15", which a number would not.</summary>
    public override string Contains(string column, string parameter) => "instr(lower(cast(" + column + " as text)), lower(" + parameter + ")) > 0";

    /// <inheritdoc />
    public override string PageEnd(RowSqlParameters parameters, long rows, int? offset)
    {
        string end = "limit " + parameters.Add("limit", RowSqlParameterKind.BigCount, rows);

        return offset is { } skipped
            ? end + " offset " + parameters.Add("offset", RowSqlParameterKind.BigCount, (long) skipped)
            : end;
    }

    /// <inheritdoc />
    public override string BoundedEnd(string parameter) => "limit " + parameter;

    /// <summary>A cell cut in the engine: a blob's first bytes, anything else's first characters.</summary>
    private static string Cut(string reference, string bytes, string chars) =>
        "case typeof(" + reference + ") when 'blob' then substr(" + reference + ", 1, " + bytes + ") else substr(" + reference + ", 1, " + chars + ") end";

    /// <summary>The length in bytes, of a text or a blob alike.</summary>
    private static string Length(string reference) => "length(cast(" + reference + " as blob))";
}
