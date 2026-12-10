using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Database;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>The uuid generators the studio recognises in a column's default.</summary>
internal enum PostgresUuidDefault
{
    /// <summary><c>gen_random_uuid()</c>, a built-in from 13.</summary>
    GenRandomUuid,

    /// <summary><c>uuidv4()</c>, a built-in from 18.</summary>
    UuidV4,

    /// <summary><c>uuidv7()</c>, a built-in from 18.</summary>
    UuidV7,

    /// <summary><c>uuidv7(interval)</c>, a built-in from 18.</summary>
    UuidV7Shifted,

    /// <summary><c>gen_random_uuid()</c> from the pgcrypto extension, which a database upgraded from 12 still binds.</summary>
    PgcryptoGenRandomUuid,

    /// <summary><c>uuid_generate_v1()</c> from uuid-ossp.</summary>
    OsspV1,

    /// <summary><c>uuid_generate_v1mc()</c> from uuid-ossp.</summary>
    OsspV1Mc,

    /// <summary><c>uuid_generate_v4()</c> from uuid-ossp.</summary>
    OsspV4,

    /// <summary><c>uuid_generate_v7()</c> from the pg_uuidv7 extension.</summary>
    PgUuidv7,
}

/// <summary>
/// What a column's type and default tell, without reading a value, beyond the type's spelling: a uuid's version, from the function its
/// default calls, and that a type which accepts a size declares none.
/// </summary>
/// <remarks>
/// A uuid's version is never read from the rows: a store such as Marten fills a <c>uuid</c> id with a sequential layout that has no
/// RFC 9562 version, and a row may hold any uuid its writer gave it. Only a declared source counts: a built-in the default's text names,
/// or the single function <c>pg_depend</c> records for it, owned by a named extension.
/// </remarks>
internal static class PostgresColumnTypes
{
    /// <summary>The generator a uuid column's default calls, or <see langword="null" /> when it is none the studio recognises.</summary>
    /// <param name="defaultText">The deparsed default.</param>
    /// <param name="defaultFunctions">How many functions the default records in <c>pg_depend</c>; a pinned built-in is never recorded.</param>
    /// <param name="defaultExtension">The extension that owns the one recorded function, if any.</param>
    /// <returns>The generator, or <see langword="null" />.</returns>
    internal static PostgresUuidDefault? UuidDefault(string? defaultText, int defaultFunctions, string? defaultExtension)
    {
        if (string.IsNullOrEmpty(defaultText))
        {
            return null;
        }

        if (defaultFunctions == 0)
        {
            return defaultText switch
            {
                "gen_random_uuid()" => PostgresUuidDefault.GenRandomUuid,
                "uuidv4()" => PostgresUuidDefault.UuidV4,
                "uuidv7()" => PostgresUuidDefault.UuidV7,
                _ when defaultText.StartsWith("uuidv7(", StringComparison.Ordinal)
                    && defaultText.EndsWith(')')
                    && defaultText.Length > "uuidv7()".Length => PostgresUuidDefault.UuidV7Shifted,
                _ => null,
            };
        }

        if (defaultFunctions != 1 || defaultExtension is null)
        {
            return null;
        }

        return defaultExtension switch
        {
            "pgcrypto" when Calls(defaultText, "gen_random_uuid") => PostgresUuidDefault.PgcryptoGenRandomUuid,
            "uuid-ossp" when Calls(defaultText, "uuid_generate_v1") => PostgresUuidDefault.OsspV1,
            "uuid-ossp" when Calls(defaultText, "uuid_generate_v1mc") => PostgresUuidDefault.OsspV1Mc,
            "uuid-ossp" when Calls(defaultText, "uuid_generate_v4") => PostgresUuidDefault.OsspV4,
            "pg_uuidv7" when Calls(defaultText, "uuid_generate_v7") => PostgresUuidDefault.PgUuidv7,
            _ => null,
        };
    }

    /// <summary>What the studio knows of a column's type beyond its spelling, or <see langword="null" /> when it knows nothing more.</summary>
    /// <param name="type">The type as <c>format_type</c> spells it.</param>
    /// <param name="defaultText">The deparsed default.</param>
    /// <param name="defaultFunctions">How many functions the default records in <c>pg_depend</c>.</param>
    /// <param name="defaultExtension">The extension that owns the one recorded function, if any.</param>
    /// <returns>The note, or <see langword="null" />.</returns>
    internal static ColumnTypeNote? Note(string type, string? defaultText, int defaultFunctions, string? defaultExtension)
    {
        switch (type)
        {
            case "uuid":
                return UuidDefault(defaultText, defaultFunctions, defaultExtension) is { } generator
                    ? new ColumnTypeNote(PostgresTypeWords.UuidLabel(generator), PostgresTypeWords.UuidTitle(generator))
                    : null;
            case "character varying":
                return new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthTitle);
            case "character varying[]":
                return new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthElementsTitle);
            case "bit varying":
                return new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyBitLengthTitle);
            case "bit varying[]":
                return new ColumnTypeNote(PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyBitLengthElementsTitle);
            case "numeric":
                return new ColumnTypeNote(PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionTitle);
            case "numeric[]":
                return new ColumnTypeNote(PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionElementsTitle);
            default:
                return null;
        }
    }

    private static bool Calls(string text, string name) =>
        string.Equals(text, name + "()", StringComparison.Ordinal)
        || text.EndsWith("." + name + "()", StringComparison.Ordinal);
}
