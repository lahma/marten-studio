using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// What Postgres says differently in the database kit's row statements (<see cref="RowSqlBuilder{TCell}" />): <c>ctid</c>, <c>::text</c>, the server-side cell caps and their
/// JSON lateral, and <c>pg_catalog.</c>-qualified built-ins. How the statements are written, and why, is <see cref="TableRowQueryBuilder" />'s remarks.
/// </summary>
/// <remarks>
/// The kit writes two texts for a nullable sort, never <c>@p is null</c>: here that would leave an untyped parameter Postgres cannot type (<c>42P18</c>).
/// </remarks>
internal sealed class PostgresRowDialect : RowSqlDialect<TableRowCellLayout>
{
    /// <summary>The one instance: it holds no state.</summary>
    public static PostgresRowDialect Instance { get; } = new();

    /// <inheritdoc />
    public override string LocatorName => "ctid";

    /// <inheritdoc />
    public override string LocatorExpression => Alias + ".ctid";

    /// <inheritdoc />
    public override string LocatorSelect => Alias + ".ctid::text";

    /// <inheritdoc />
    public override bool OpensRowsByLocator => false;

    /// <inheritdoc />
    public override string OneRowEnd => "limit 1";

    /// <inheritdoc />
    public override string CountExpression => "pg_catalog.count(*)";

    /// <inheritdoc />
    public override string Quote(string name) => SqlIdentifier.Quote(name);

    /// <inheritdoc />
    public override string KeyText(string expression) => expression + "::text";

    /// <inheritdoc />
    public override TableRowCellLayout Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps)
    {
        string reference = Column(column.Name);
        TableRowCellShape shape = TableRowQueryBuilder.ShapeOf(column.Type);

        switch (shape)
        {
            case TableRowCellShape.Native:
                return new TableRowCellLayout(column.Name, column.Type, shape, select.Add(reference), -1);

            case TableRowCellShape.Binary:
            {
                // No +1 here: octet_length says whether bytes were cut, and bytes have no code points.
                string bytes = parameters.Once("bytes", RowSqlParameterKind.Count, caps.Binary);
                int value = select.Add("pg_catalog.substring(" + reference + ", 1, " + bytes + ")");
                int length = select.Add("pg_catalog.octet_length(" + reference + ")");
                return new TableRowCellLayout(column.Name, column.Type, shape, value, length);
            }

            default:
            {
                string cap = shape == TableRowCellShape.Json
                    ? parameters.Once("jsonCap", RowSqlParameterKind.Count, checked(caps.Json + 1))
                    : parameters.Once("cap", RowSqlParameterKind.Count, checked(caps.Text + 1));

                // A jsonb value has no text until jsonb_out writes one, and two expressions over
                // "payload"::text would write it twice: a JSON column's text comes from a lateral of its own.
                string text = shape == TableRowCellShape.Json ? Lateral(select, reference) : reference + "::text";

                int value = select.Add("pg_catalog.substring(" + text + ", 1, " + cap + ")");
                int length = select.Add("pg_catalog.octet_length(" + text + ")");
                return new TableRowCellLayout(column.Name, column.Type, shape, value, length);
            }
        }
    }

    /// <inheritdoc />
    public override TableRowCellLayout WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap)
    {
        string reference = Column(column.Name);
        TableRowCellShape shape = TableRowQueryBuilder.ShapeOf(column.Type);
        int value;
        int length;

        if (shape == TableRowCellShape.Binary)
        {
            string bytes = parameters.Add("cap", RowSqlParameterKind.Count, cap);
            value = select.Add("pg_catalog.substring(" + reference + ", 1, " + bytes + ")");
            length = select.Add("pg_catalog.octet_length(" + reference + ")");
        }
        else
        {
            // A JSON value is rendered to text once, by a lateral of its own, and both expressions read that.
            string text = shape == TableRowCellShape.Json ? Lateral(select, reference) : reference + "::text";
            string chars = parameters.Add("cap", RowSqlParameterKind.Count, checked(cap + 1));
            value = select.Add("pg_catalog.substring(" + text + ", 1, " + chars + ")");
            length = select.Add("pg_catalog.octet_length(" + text + ")");
        }

        return new TableRowCellLayout(column.Name, column.Type, shape == TableRowCellShape.Binary ? TableRowCellShape.Binary : TableRowCellShape.Text, value, length);
    }

    /// <summary>The text itself: it is sent untyped, so Postgres resolves it against the column.</summary>
    public override object BindKey(string value) => value;

    /// <summary>The text itself, quoted or not: Postgres applies the column's own input function.</summary>
    public override object BindFilter(string value, bool quoted) => value;

    /// <inheritdoc />
    public override string Contains(string column, string parameter) =>
        "pg_catalog.strpos(pg_catalog.lower(" + column + "::text), pg_catalog.lower(" + parameter + ")) > 0";

    /// <inheritdoc />
    public override string PageEnd(RowSqlParameters parameters, long rows, int? offset)
    {
        // Sent as an integer, as the page and the offset are.
        string end = "limit " + parameters.Add("limit", RowSqlParameterKind.Count, unchecked((int) rows));

        return offset is { } skipped
            ? end + " offset " + parameters.Add("offset", RowSqlParameterKind.Count, skipped)
            : end;
    }

    /// <inheritdoc />
    public override string BoundedEnd(string parameter) => "limit " + parameter;

    /// <summary>
    /// Adds <c>cross join lateral (select t."col"::text as v offset 0) as jN</c> to the <c>from</c>, one per JSON column, and answers the expression that reads its text: it is
    /// rendered once per row and read twice - by the cut and by the length.
    /// </summary>
    /// <remarks>
    /// <c>offset 0</c> is what makes it once: without it the planner pulls the subquery up into the outer
    /// query and substitutes the expression back into both places that read <c>jN.v</c>. The lateral reads
    /// only the row the outer query is on, so a filter, a keyset predicate and a key lookup still apply to
    /// <c>t</c> before it, and the aliases are this dialect's own - never an identifier from anywhere else.
    /// </remarks>
    private static string Lateral(RowSqlSelectList select, string reference)
    {
        string alias = "j" + (select.FromAdditionCount + 1).ToString(CultureInfo.InvariantCulture);
        select.AddToFrom("cross join lateral (select " + reference + "::text as v offset 0) as " + alias);
        return alias + ".v";
    }
}
