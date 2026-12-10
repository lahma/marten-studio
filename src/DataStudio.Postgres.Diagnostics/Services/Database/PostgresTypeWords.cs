using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// What the database browser says of a column's type beyond its spelling: that a type which accepts a size declares none, and which
/// version of uuid its default makes. Constants and pure functions of an enum, so nothing needs masking.
/// </summary>
internal static class PostgresTypeWords
{
    /// <summary>The badge of a <c>character varying</c> or <c>bit varying</c> column that declares no length.</summary>
    public const string AnyLengthLabel = "any length";

    /// <summary>The badge of a <c>numeric</c> column that declares no precision.</summary>
    public const string AnyPrecisionLabel = "any precision";

    /// <summary>What <see cref="AnyLengthLabel" /> says on a <c>character varying</c> column.</summary>
    public const string AnyLengthTitle = "No length is declared: it accepts a string of any length.";

    /// <summary>What <see cref="AnyLengthLabel" /> says on an array of <c>character varying</c>.</summary>
    public const string AnyLengthElementsTitle = "No length is declared: each element accepts a string of any length.";

    /// <summary>What <see cref="AnyLengthLabel" /> says on a <c>bit varying</c> column.</summary>
    public const string AnyBitLengthTitle = "No length is declared: it accepts a bit string of any length.";

    /// <summary>What <see cref="AnyLengthLabel" /> says on an array of <c>bit varying</c>.</summary>
    public const string AnyBitLengthElementsTitle = "No length is declared: each element accepts a bit string of any length.";

    /// <summary>What <see cref="AnyPrecisionLabel" /> says on a <c>numeric</c> column.</summary>
    public const string AnyPrecisionTitle =
        "No precision or scale is declared: it keeps every digit it is given, up to 131072 before the decimal point and 16383 after.";

    /// <summary>What <see cref="AnyPrecisionLabel" /> says on an array of <c>numeric</c>.</summary>
    public const string AnyPrecisionElementsTitle =
        "No precision or scale is declared: each element keeps every digit it is given, up to 131072 before the decimal point and 16383 after.";

    /// <summary>The end of every uuid badge's sentence: what it describes, and what it does not.</summary>
    public const string UuidDefaultTail =
        " A row written with a uuid of its own keeps it: this says what the default makes, read from the catalog, not from the rows.";

    /// <summary>The badge of a uuid column whose default makes <paramref name="generator" />'s values: <c>v1</c>, <c>v4</c> or <c>v7</c>.</summary>
    /// <param name="generator">The default.</param>
    /// <returns>The label.</returns>
    public static string UuidLabel(PostgresUuidDefault generator) => generator switch
    {
        PostgresUuidDefault.UuidV7 or PostgresUuidDefault.UuidV7Shifted or PostgresUuidDefault.PgUuidv7 => "v7",
        PostgresUuidDefault.OsspV1 or PostgresUuidDefault.OsspV1Mc => "v1",
        _ => "v4",
    };

    /// <summary>The sentence behind <see cref="UuidLabel" />: the version, and the default that makes it.</summary>
    /// <param name="generator">The default.</param>
    /// <returns>The sentence.</returns>
    public static string UuidTitle(PostgresUuidDefault generator) => generator switch
    {
        PostgresUuidDefault.GenRandomUuid => "Version 4, random: the column's default is gen_random_uuid()." + UuidDefaultTail,
        PostgresUuidDefault.UuidV4 => "Version 4, random: the column's default is uuidv4()." + UuidDefaultTail,
        PostgresUuidDefault.UuidV7 =>
            "Version 7, time-ordered (a timestamp, then random bits): the column's default is uuidv7()." + UuidDefaultTail,
        PostgresUuidDefault.UuidV7Shifted =>
            "Version 7, time-ordered (a timestamp, then random bits), its timestamp shifted by the interval the default passes: the column's default is uuidv7(interval)."
            + UuidDefaultTail,
        PostgresUuidDefault.PgcryptoGenRandomUuid =>
            "Version 4, random: the column's default is gen_random_uuid() from the pgcrypto extension." + UuidDefaultTail,
        PostgresUuidDefault.OsspV1 =>
            "Version 1, time-based with the server's MAC address: the column's default is uuid_generate_v1() from the uuid-ossp extension."
            + UuidDefaultTail,
        PostgresUuidDefault.OsspV1Mc =>
            "Version 1, time-based with a random multicast address in place of the MAC address: the column's default is uuid_generate_v1mc() from the uuid-ossp extension."
            + UuidDefaultTail,
        PostgresUuidDefault.OsspV4 =>
            "Version 4, random: the column's default is uuid_generate_v4() from the uuid-ossp extension." + UuidDefaultTail,
        PostgresUuidDefault.PgUuidv7 =>
            "Version 7, time-ordered: the column's default is uuid_generate_v7() from the pg_uuidv7 extension." + UuidDefaultTail,
        _ => throw new ArgumentOutOfRangeException(nameof(generator), generator, null),
    };
}
