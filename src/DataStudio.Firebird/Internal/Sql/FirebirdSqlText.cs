using System.Globalization;
using System.Numerics;
using System.Text;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Query;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// Firebird's dialect for the SQL the pages show a person (<see cref="DatabaseSqlText" />), never run by the studio. Firebird 3 to 5 have no schemas, so the schema
/// the kit passes is not written.
/// </summary>
internal sealed class FirebirdSqlText : DatabaseSqlText
{
    /// <summary>The greatest power of two a double holds.</summary>
    private const int MostExponent = 1023;

    /// <summary>The one instance: it holds no state.</summary>
    public static FirebirdSqlText Instance { get; } = new();

    /// <inheritdoc />
    protected override string LimitClause => "fetch first " + RowLimitText + " rows only";

    /// <summary>
    /// The words Firebird 3.0 to 5.0 reserve, so that a name that is one of them is quoted in what a person is shown. A word too many only quotes a name that did not need
    /// it.
    /// </summary>
    private static readonly HashSet<string> Reserved = new(
        ("ADD ADMIN ALL ALTER AND ANY AS AT AVG BEGIN BETWEEN BIGINT BINARY BIT_LENGTH BLOB BOOLEAN BOTH BY CASE CAST CHAR CHARACTER CHARACTER_LENGTH CHAR_LENGTH CHECK CLOSE "
        + "COLLATE COLUMN COMMENT COMMIT CONNECT CONSTRAINT CORR COUNT COVAR_POP COVAR_SAMP CREATE CROSS CURRENT CURRENT_CONNECTION CURRENT_DATE CURRENT_ROLE CURRENT_TIME "
        + "CURRENT_TIMESTAMP CURRENT_TRANSACTION CURRENT_USER CURSOR DATE DAY DEC DECFLOAT DECIMAL DECLARE DEFAULT DELETE DELETING DETERMINISTIC DISCONNECT DISTINCT DOUBLE "
        + "DROP ELSE END ESCAPE EXECUTE EXISTS EXTERNAL EXTRACT FALSE FETCH FILTER FLOAT FOR FOREIGN FROM FULL FUNCTION GDSCODE GLOBAL GRANT GROUP HAVING HOUR IN INDEX INNER "
        + "INSENSITIVE INSERT INSERTING INT INT128 INTEGER INTO IS JOIN LATERAL LEADING LEFT LIKE LOCAL LOCALTIME LOCALTIMESTAMP LONG LOWER MAX MERGE MIN MINUTE MONTH NATIONAL "
        + "NATURAL NCHAR NO NOT NULL NUMERIC OCTET_LENGTH OF OFFSET ON ONLY OPEN OR ORDER OUTER OVER PARAMETER PLAN POSITION POST_EVENT PRECISION PRIMARY PROCEDURE "
        + "PUBLICATION RDB$DB_KEY RDB$ERROR RDB$GET_CONTEXT RDB$RECORD_VERSION RDB$SET_CONTEXT REAL RECORD_VERSION RECREATE RECURSIVE REFERENCES REGR_AVGX REGR_AVGY "
        + "REGR_COUNT REGR_INTERCEPT REGR_R2 REGR_SLOPE REGR_SXX REGR_SXY REGR_SYY RELEASE RESETTING RETURN RETURNING_VALUES RETURNS REVOKE RIGHT ROLLBACK ROW ROWS ROW_COUNT "
        + "SAVEPOINT SCROLL SECOND SELECT SENSITIVE SET SIMILAR SMALLINT SOME SQLCODE SQLSTATE START STDDEV_POP STDDEV_SAMP SUM TABLE THEN TIME TIMESTAMP TIMEZONE_HOUR "
        + "TIMEZONE_MINUTE TO TRAILING TRIGGER TRIM TRUE UNBOUNDED UNION UNIQUE UNKNOWN UPDATE UPDATING UPPER USER USING VALUE VALUES VARBINARY VARCHAR VARIABLE VARYING "
        + "VAR_POP VAR_SAMP VIEW WHEN WHERE WHILE WINDOW WITH WITHOUT YEAR").Split(' '),
        StringComparer.Ordinal);

    /// <summary>A name as a person would write it: bare where Firebird reads it back as itself, and quoted otherwise; <see langword="null" /> for a name no statement can carry.</summary>
    /// <param name="name">The name, as the catalog holds it.</param>
    public static string? Name(string? name) => name is not null && IsBare(name) ? name : Quote(name);

    private static bool IsBare(string name) =>
        name.Length > 0
        && char.IsAsciiLetterUpper(name[0])
        && name.All(static x => char.IsAsciiLetterUpper(x) || char.IsAsciiDigit(x) || x is '_' or '$')
        && !Reserved.Contains(name);

    /// <summary>A name in double quotes, a double quote doubled; <see langword="null" /> for a name no statement can carry.</summary>
    public static string? Quote(string? name) =>
        string.IsNullOrEmpty(name) || name.Contains('\0', StringComparison.Ordinal) ? null : "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <inheritdoc />
    public override string? Relation(string schema, string name) => Name(name);

    /// <inheritdoc />
    public override string? Column(string name) => Name(name);

    /// <summary>A value in quotes, a quote doubled; <see langword="null" /> for one that holds a NUL, which is sent in no statement.</summary>
    /// <param name="value">The value as text.</param>
    public override string? Literal(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return value.Contains('\0', StringComparison.Ordinal) ? null : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// <paramref name="cell" /> with how a statement writes the value of its column, where the server does not find that value by its text in quotes:
    /// <list type="bullet">
    /// <item><description>Bytes are a binary literal. Those of a <c>NONE</c> string say <c>_none</c>, so that a <c>CHAR</c> is padded as the column is: a binary literal is
    /// not.</description></item>
    /// <item><description>A <c>NONE</c> string is its text in quotes only where UTF-8 writes that text as the bytes the column holds.</description></item>
    /// <item><description>A <c>FLOAT</c> is cast, for its text is compared as the <c>DOUBLE</c> it reads as.</description></item>
    /// <item><description>A <c>DOUBLE PRECISION</c> is its text in quotes only where the server reads that exactly (<see cref="IsShort" />), and otherwise the arithmetic
    /// that makes it: the server's own reading of a longer text is often one step off.</description></item>
    /// <item><description>An infinity of <c>DECFLOAT</c> is cast, for <c>DECFLOAT(16)</c> is compared with no string of it.</description></item>
    /// <item><description>An infinity or a NaN of <c>FLOAT</c> and <c>DOUBLE PRECISION</c>, a subnormal <c>DOUBLE PRECISION</c>, and a NaN of <c>DECFLOAT</c>, have no
    /// literal.</description></item>
    /// </list>
    /// </summary>
    /// <param name="cell">The cell as the grid shows it.</param>
    /// <param name="column">What the catalog says of its column.</param>
    /// <param name="value">The value as the reader handed it, never <see cref="DBNull" />; bytes are whole, however few the cell shows.</param>
    /// <param name="longest">The most bytes a literal is kept for: a longer value has none.</param>
    public static SqlCell Written(SqlCell cell, FirebirdColumnFacts column, object value, int longest)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(value);

        return value switch
        {
            Guid uuid => cell with { Literal = FirebirdValues.Hex(FirebirdValues.Bytes(uuid)) },
            byte[] bytes when column.Kind is FirebirdColumnKind.Octets or FirebirdColumnKind.Uuid => Binary(cell, bytes, string.Empty, longest),
            byte[] bytes when column.Kind == FirebirdColumnKind.NoneText => IsUtf8Text(cell, bytes) ? cell : Binary(cell, bytes, "_none ", longest),
            float number => float.IsFinite(number) ? cell with { Literal = "cast('" + Float(number) + "' as float)" } : cell with { HasNoLiteral = true },
            double number => !double.IsFinite(number) || double.IsSubnormal(number) ? cell with { HasNoLiteral = true } : Double(cell, number),
            string text when column.Digits is not null && text.EndsWith("NaN", StringComparison.Ordinal) => cell with { HasNoLiteral = true },
            string text when column.Digits is not null && text.EndsWith("Infinity", StringComparison.Ordinal) => cell with { Literal = "cast('" + text + "' as decfloat(34))" },
            _ => cell,
        };
    }

    private static SqlCell Binary(SqlCell cell, byte[] bytes, string introducer, int longest) =>
        bytes.Length <= longest ? cell with { Literal = introducer + FirebirdValues.Hex(bytes) } : cell with { HasNoLiteral = true };

    /// <summary>A finite, normal <c>DOUBLE PRECISION</c>: a whole number over or times a power of two, both of which the server holds exactly.</summary>
    private static SqlCell Double(SqlCell cell, double number)
    {
        if (IsShort(number.ToString("R", CultureInfo.InvariantCulture)))
        {
            return cell;
        }

        long bits = BitConverter.DoubleToInt64Bits(number);
        long whole = (bits & 0x000F_FFFF_FFFF_FFFF) | 0x0010_0000_0000_0000;
        int zeros = BitOperations.TrailingZeroCount(whole);
        int exponent = (int) ((bits >> 52) & 0x7FF) - 1075 + zeros;

        string written = (number < 0 ? "-" : string.Empty) + (whole >> zeros).ToString(CultureInfo.InvariantCulture)
            + (exponent >= 0 ? " * " + PowerOfTwo(exponent)
                : -exponent <= MostExponent ? " / " + PowerOfTwo(-exponent)
                : " / " + PowerOfTwo(MostExponent) + " / " + PowerOfTwo(-exponent - MostExponent));

        return cell with { Literal = written };
    }

    private static string PowerOfTwo(int exponent) => "power(2e0, " + exponent.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>
    /// Whether the server reads a double's text exactly: at most fifteen digits, which it holds as they are, times or over a power of ten of at most 22, which it holds
    /// exactly too, so that there is one rounding.
    /// </summary>
    private static bool IsShort(string text)
    {
        int exponent = text.IndexOf('E', StringComparison.Ordinal);
        ReadOnlySpan<char> mantissa = exponent < 0 ? text : text.AsSpan(0, exponent);
        int point = mantissa.IndexOf('.');
        int places = (point < 0 ? 0 : mantissa.Length - point - 1) - (exponent < 0 ? 0 : int.Parse(text.AsSpan(exponent + 1), CultureInfo.InvariantCulture));
        int digits = 0;

        foreach (char digit in mantissa.TrimStart("-0."))
        {
            digits += char.IsAsciiDigit(digit) ? 1 : 0;
        }

        return digits <= 15 && Math.Abs(places) <= 22;
    }

    /// <summary>Whether the cell shows the whole value and its text in quotes, sent as UTF-8, is the column's bytes: a NUL is sent in no statement.</summary>
    private static bool IsUtf8Text(SqlCell cell, byte[] bytes) =>
        cell is { Kind: SqlCellKind.Text, IsTruncated: false }
        && !cell.Text.Contains('\0', StringComparison.Ordinal)
        && Encoding.UTF8.GetBytes(cell.Text).AsSpan().SequenceEqual(bytes);

    /// <summary>
    /// A <c>FLOAT</c> as the server takes it back. The shortest text of the largest one is past it as a <c>DOUBLE</c>, which the server refuses as out of range; ten digits
    /// rounded down are not, and round to it.
    /// </summary>
    private static string Float(float number) =>
        Math.Abs(number) == float.MaxValue ? (number > 0 ? "3.402823466E+38" : "-3.402823466E+38") : number.ToString("R", CultureInfo.InvariantCulture);
}
