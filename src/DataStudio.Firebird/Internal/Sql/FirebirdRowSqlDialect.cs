using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>Where one cell's expressions are in the select list, and what its column is.</summary>
/// <param name="Column">What the catalog says of the column.</param>
/// <param name="Value">The value's ordinal.</param>
/// <param name="Length">The ordinal of a blob's length in bytes, or -1 where the value says its own.</param>
internal sealed record FirebirdCellLayout(FirebirdColumnFacts Column, int Value, int Length = -1);

/// <summary>
/// What Firebird says differently in the database kit's row statements (<see cref="RowSqlBuilder{TCell}" />), for one relation: no row values, the cast that carries a
/// compared value as text to the column's own type, <c>offset … fetch</c>, the walk by <c>rdb$db_key</c>, and each column selected in the form the provider reads whole.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a select list casts.</b> The provider overflows on <c>INT128</c> and <c>NUMERIC</c> beyond 18 digits, cannot read <c>DECFLOAT</c> or a zoned time whole, and a
/// failed read breaks the connection; a <c>CHARACTER SET NONE</c> string it decodes by guessing, replacing what it cannot; a <c>VARCHAR(16) CHARACTER SET OCTETS</c> it takes
/// for a <see cref="Guid" /> and fails on. So exact numbers, booleans and temporal values are selected as the server writes them, bytes of those columns as octets of a length
/// that is never 16, and a floating value as itself.
/// </para>
/// <para>
/// <b>Why a comparison casts twice.</b> <c>cast(cast(@p as varchar … character set utf8) as type of column "T"."C")</c> carries every value as the text it was read as, and
/// the outer cast gives the comparison the column's own type, so the column's index serves it. <c>type of column</c> takes the type alone: no domain's check and no default
/// runs.
/// </para>
/// </remarks>
internal sealed class FirebirdRowSqlDialect : RowSqlDialect<FirebirdCellLayout>
{
    /// <summary>The record's own address, which a table with no key is walked by.</summary>
    public const string Locator = "rdb$db_key";

    private const string Utf8 = " character set utf8";

    private const string Octets = " character set octets";

    /// <summary>The longest text a compared value is bound as, in characters: the longest <c>VARCHAR</c> of UTF-8.</summary>
    private const int LongestText = 8191;

    /// <summary>The longest <c>VARCHAR</c> of bytes.</summary>
    private const int LongestBytes = 32765;

    private readonly IReadOnlyDictionary<string, FirebirdRelationFacts> facts;
    private readonly FirebirdNoneText none;
    private readonly Dictionary<string, FirebirdColumnFacts> selected = new(StringComparer.Ordinal);

    /// <summary>Creates the dialect of one relation.</summary>
    /// <param name="relation">The relation the statements read through the alias <c>t</c>.</param>
    /// <param name="facts">The columns of it and of the relations its foreign keys tie to it.</param>
    /// <param name="none">What the bytes of a <c>NONE</c> column are read as.</param>
    public FirebirdRowSqlDialect(string relation, IReadOnlyDictionary<string, FirebirdRelationFacts> facts, FirebirdNoneText none)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(none);

        this.facts = facts;
        this.none = none;

        if (facts.TryGetValue(relation, out FirebirdRelationFacts? own))
        {
            foreach (FirebirdColumnFacts column in own.Columns.Values)
            {
                if (FirebirdSqlText.Quote(column.Name) is { } quoted)
                {
                    selected[Alias + "." + quoted] = column;
                }
            }
        }
    }

    /// <inheritdoc />
    public override string LocatorName => Locator;

    /// <inheritdoc />
    public override string LocatorExpression => Alias + "." + Locator;

    /// <inheritdoc />
    public override string LocatorSelect => LocatorExpression + " as " + FirebirdValues.HexAlias;

    /// <inheritdoc />
    public override bool OpensRowsByLocator => false;

    /// <inheritdoc />
    public override bool HasRowValues => false;

    /// <inheritdoc />
    public override string OneRowEnd => "fetch first 1 rows only";

    /// <inheritdoc />
    public override string BoundedItem => "1 as one";

    /// <inheritdoc />
    public override string ExistsEnd => " from rdb$database";

    /// <summary>
    /// A table with no key is walked in the order its records are stored, which is <c>rdb$db_key</c>'s from Firebird 4.0 on: <c>order by rdb$db_key</c> is not (measured on
    /// 4.0.7 and 5.0.4).
    /// </summary>
    public override string UnsortedLocatorWalk => "plan (" + Alias + " natural)\n";

    /// <summary>
    /// No plan under a filter, so that an index can serve it: without <c>order by</c>, a table read by one index or by several comes in record order (measured on 3.0.14,
    /// 4.0.7 and 5.0.4).
    /// </summary>
    public override string FilteredLocatorWalk => string.Empty;

    /// <summary>What the catalog says of a column of the relation, or of one its foreign keys tie to it.</summary>
    /// <param name="of">The relation.</param>
    /// <param name="column">The column's name.</param>
    public FirebirdColumnFacts FactsOf(RowSqlRelation of, string column) =>
        facts.TryGetValue(of.Name, out FirebirdRelationFacts? found) && found.Columns.TryGetValue(column, out FirebirdColumnFacts? known)
            ? known
            : new FirebirdColumnFacts(column, FirebirdColumnKind.Other);

    /// <inheritdoc />
    public override string Quote(string name) =>
        FirebirdSqlText.Quote(name) ?? throw new ArgumentException("A name that cannot be quoted is never read.", nameof(name));

    /// <summary>Firebird 3.0 to 5.0 have no schemas.</summary>
    public override string Relation(string schema, string name) => Quote(name);

    /// <summary>A zoned time is written at UTC, so that a key and a cursor name one instant: the hour a zone repeats has two of them for one shown text.</summary>
    public override string KeyText(string expression)
    {
        FirebirdColumnFacts column = Selected(expression);
        string value = Read(column.Zoned ? expression + " at time zone 'UTC'" : expression, column);

        return column.Kind is FirebirdColumnKind.Uuid or FirebirdColumnKind.Octets or FirebirdColumnKind.Blob
            ? value + " as " + FirebirdValues.HexAlias
            : value;
    }

    /// <inheritdoc />
    public override FirebirdCellLayout Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps)
    {
        ArgumentNullException.ThrowIfNull(select);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(caps);

        return Add(
            select,
            column.Name,
            () => parameters.Once("bytes", RowSqlParameterKind.Count, caps.Binary),
            () => parameters.Once("cap", RowSqlParameterKind.Count, checked(caps.Text + 1)));
    }

    /// <inheritdoc />
    public override FirebirdCellLayout WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap)
    {
        ArgumentNullException.ThrowIfNull(select);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(column);

        return Add(
            select,
            column.Name,
            () => parameters.Add("bytes", RowSqlParameterKind.Count, cap),
            () => parameters.Add("cap", RowSqlParameterKind.Count, checked(cap + 1)));
    }

    /// <inheritdoc />
    public override object BindKey(string value) => value;

    /// <inheritdoc />
    public override object BindKey(RowSqlRelation relation, string column, string value)
    {
        return FirebirdValues.Bind(FactsOf(relation, column), value, none);
    }

    /// <summary>The record key's eight bytes; what is no record key binds as eight zero bytes, which are no record's.</summary>
    public override object BindLocator(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return FirebirdValues.TryHex(value, out byte[] bytes) && bytes.Length == 8 ? bytes : new byte[8];
    }

    /// <inheritdoc />
    public override object BindFilter(string value, bool quoted) => value;

    /// <inheritdoc />
    public override object BindFilter(RowSqlRelation relation, string column, string value, bool quoted) => BindKey(relation, column, value);

    /// <inheritdoc />
    public override string Compared(RowSqlRelation relation, string column, string parameter)
    {
        FirebirdColumnFacts known = FactsOf(relation, column);
        string type = " as type of column " + Quote(relation.Name) + "." + Quote(column) + ")";

        return known.Kind switch
        {
            FirebirdColumnKind.Single or FirebirdColumnKind.Double => "cast(" + parameter + type,
            FirebirdColumnKind.Uuid or FirebirdColumnKind.Octets or FirebirdColumnKind.NoneText =>
                "cast(cast(" + parameter + " as " + Varchar(FirebirdValues.OctetsLength(known), Octets) + ")" + type,
            _ => "cast(cast(" + parameter + " as " + Varchar(LongestText, Utf8) + ")" + type,
        };
    }

    /// <inheritdoc />
    public override string Contains(string column, string parameter)
    {
        FirebirdColumnFacts known = Selected(column);
        string text = "cast(" + parameter + " as " + Varchar(LongestText, Utf8) + ")";

        // A NONE column is searched as the bytes it holds, never converted, so no row can fail: the server writes the searched text in the set and compares bytes, folding
        // the case of ASCII letters alone.
        if (known.Kind is FirebirdColumnKind.NoneText or FirebirdColumnKind.NoneTextBlob)
        {
            text = "cast(cast(" + text + " as " + Varchar(LongestText, " character set " + none.Name) + ") as " + Varchar(LongestBytes, " character set none") + ")";
        }

        // A UUID is searched as the text its cell shows.
        return (known.Kind == FirebirdColumnKind.Uuid ? "uuid_to_char(" + column + ")" : column) + " containing " + text;
    }

    /// <inheritdoc />
    public override string PageEnd(RowSqlParameters parameters, long rows, int? offset)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        return offset is { } skipped
            ? "offset " + parameters.Add("offset", RowSqlParameterKind.BigCount, (long) skipped) + " rows fetch next "
                + parameters.Add("limit", RowSqlParameterKind.BigCount, rows) + " rows only"
            : "fetch first " + parameters.Add("limit", RowSqlParameterKind.BigCount, rows) + " rows only";
    }

    /// <inheritdoc />
    public override string BoundedEnd(string parameter) => "fetch first " + parameter + " rows only";

    /// <summary>The bounded probe of whether <paramref name="name" /> holds more than <paramref name="threshold" /> rows: it answers a row exactly when it does.</summary>
    /// <param name="name">The relation.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    public RowSqlStatement<FirebirdCellLayout> Probe(string name, long threshold)
    {
        RowSqlParameters parameters = new();
        string skipped = parameters.Add("threshold", RowSqlParameterKind.BigCount, Math.Max(threshold, 0));

        return new RowSqlStatement<FirebirdCellLayout>(
            "select 1\nfrom " + Quote(name) + "\noffset " + skipped + " rows fetch next 1 rows only",
            parameters.All,
            RowSqlLayout<FirebirdCellLayout>.Scalar);
    }

    private FirebirdColumnFacts Selected(string expression) =>
        selected.TryGetValue(expression, out FirebirdColumnFacts? column) ? column : new FirebirdColumnFacts(expression, FirebirdColumnKind.Other);

    /// <summary>A column in the form the provider reads whole.</summary>
    private static string Read(string reference, FirebirdColumnFacts column)
    {
        string trimmed = column.Padded ? "trim(trailing from " + reference + ")" : reference;

        return column.Kind switch
        {
            FirebirdColumnKind.Exact or FirebirdColumnKind.Temporal => "cast(" + reference + " as " + Varchar(80, Utf8) + ")",
            FirebirdColumnKind.Boolean => "cast(" + reference + " as " + Varchar(8, Utf8) + ")",
            FirebirdColumnKind.Single or FirebirdColumnKind.Double or FirebirdColumnKind.Uuid or FirebirdColumnKind.Array => reference,
            FirebirdColumnKind.Text => trimmed,
            FirebirdColumnKind.NoneText or FirebirdColumnKind.Octets =>
                "cast(" + (column.Kind == FirebirdColumnKind.NoneText ? trimmed : reference) + " as " + Varchar(FirebirdValues.OctetsLength(column), Octets) + ")",
            FirebirdColumnKind.TextBlob => "cast(substring(" + reference + " from 1 for 1024) as " + Varchar(1024, Utf8) + ")",
            FirebirdColumnKind.NoneTextBlob => "cast(substring(" + reference + " from 1 for 1024) as " + Varchar(1024, Octets) + ")",
            FirebirdColumnKind.Blob => "cast(substring(" + reference + " from 1 for 64) as " + Varchar(64, Octets) + ")",
            _ => "cast(" + reference + " as " + Varchar(LongestText, Utf8) + ")",
        };
    }

    private FirebirdCellLayout Add(RowSqlSelectList select, string name, Func<string> bytes, Func<string> characters)
    {
        string reference = Column(name);
        FirebirdColumnFacts column = Selected(reference);

        switch (column.Kind)
        {
            case FirebirdColumnKind.Array:
                // An array is never fetched: only whether there is one.
                return new FirebirdCellLayout(column, select.Add("case when " + reference + " is null then 1 else 0 end"));

            case FirebirdColumnKind.Blob:
                int cut = select.Add("substring(" + reference + " from 1 for cast(" + bytes() + " as integer))");
                return new FirebirdCellLayout(column, cut, select.Add("octet_length(" + reference + ")"));

            case FirebirdColumnKind.TextBlob or FirebirdColumnKind.NoneTextBlob:
                string part = "substring(" + reference + " from 1 for cast(" + characters() + " as integer))";

                if (column.Kind == FirebirdColumnKind.NoneTextBlob)
                {
                    part = "cast(" + part + " as blob sub_type binary)";
                }

                int value = select.Add(part);
                return new FirebirdCellLayout(column, value, select.Add("octet_length(" + reference + ")"));

            default:
                return new FirebirdCellLayout(column, select.Add(Read(reference, column)));
        }
    }

    private static string Varchar(int length, string characterSet) =>
        "varchar(" + Math.Max(length, 1).ToString(CultureInfo.InvariantCulture) + ")" + characterSet;
}
