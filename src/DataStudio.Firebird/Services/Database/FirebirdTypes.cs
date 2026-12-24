using System.Globalization;

using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Database;

/// <summary>A field's declared type in Firebird's words, from what the catalog keeps of it.</summary>
internal static class FirebirdTypes
{
    /// <summary>The segment size a blob has when its declaration names none.</summary>
    private const int DefaultSegment = 80;

    /// <summary>Whether <paramref name="field" /> is a domain the user named, rather than the one Firebird makes for a column declared with a type.</summary>
    public static bool IsUserDomain(string field) => field.Length > 0 && !field.StartsWith("RDB$", StringComparison.Ordinal);

    /// <summary>
    /// The declared type, without its collation: <c>VARCHAR(40) CHARACTER SET UTF8</c>, <c>NUMERIC(18,2)</c>, <c>BLOB SUB_TYPE TEXT</c>, an array with its bounds.
    /// </summary>
    /// <param name="type">What the catalog keeps.</param>
    /// <param name="databaseCharacterSet">The database's default character set: <c>NONE</c> is written only where the default is something else.</param>
    public static string Declared(FirebirdFieldRow type, string? databaseCharacterSet)
    {
        ArgumentNullException.ThrowIfNull(type);

        string name = Name(type);

        if (type.Dimensions.Count > 0)
        {
            name += "[" + string.Join(", ", type.Dimensions.Select(static x => x.Lower == 1 ? Invariant(x.Upper) : Invariant(x.Lower) + ":" + Invariant(x.Upper))) + "]";
        }

        return HasCharacterSet(type) && type.CharacterSet is { } characterSet && (characterSet != "NONE" || databaseCharacterSet is not (null or "NONE"))
            ? name + " CHARACTER SET " + characterSet
            : name;
    }

    /// <summary>The collation the type names where it is not its character set's own; otherwise null.</summary>
    public static string? Collation(FirebirdFieldRow type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return HasCharacterSet(type) && type.Collation is { } collation && collation != type.DefaultCollation ? collation : null;
    }

    private static bool HasCharacterSet(FirebirdFieldRow type) => type.Type is 14 or 37 || (type.Type == 261 && type.SubType == 1);

    private static string Name(FirebirdFieldRow type) => type.Type switch
    {
        7 => Exact(type, "SMALLINT", 4),
        8 => Exact(type, "INTEGER", 9),
        16 => Exact(type, "BIGINT", 18),
        26 => Exact(type, "INT128", 38),
        10 => "FLOAT",
        27 => type.Scale < 0 ? Fixed("NUMERIC", 15, type.Scale) : "DOUBLE PRECISION",
        12 => "DATE",
        13 => "TIME",
        35 => "TIMESTAMP",
        28 => "TIME WITH TIME ZONE",
        29 => "TIMESTAMP WITH TIME ZONE",
        24 => "DECFLOAT(16)",
        25 => "DECFLOAT(34)",
        23 => "BOOLEAN",
        14 => "CHAR(" + Invariant(type.CharacterLength ?? type.Length) + ")",
        37 => "VARCHAR(" + Invariant(type.CharacterLength ?? type.Length) + ")",
        261 => Blob(type),
        _ => "UNKNOWN(" + Invariant(type.Type) + ")",
    };

    /// <summary>An integer type, or the exact numeric stored in it: sub-type 1 is <c>NUMERIC</c>, 2 <c>DECIMAL</c>, and the scale is kept negative.</summary>
    private static string Exact(FirebirdFieldRow type, string integer, int digits)
    {
        if (type.SubType == 0 && type.Scale == 0)
        {
            return integer;
        }

        return Fixed(type.SubType == 2 ? "DECIMAL" : "NUMERIC", type.Precision > 0 ? type.Precision : digits, type.Scale);
    }

    private static string Fixed(string name, int precision, int scale) => name + "(" + Invariant(precision) + "," + Invariant(-scale) + ")";

    private static string Blob(FirebirdFieldRow type)
    {
        string name = "BLOB SUB_TYPE " + type.SubType switch
        {
            0 => "BINARY",
            1 => "TEXT",
            int other => Invariant(other),
        };

        return type.SegmentLength is > 0 and not DefaultSegment ? name + " SEGMENT SIZE " + Invariant(type.SegmentLength.Value) : name;
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
