using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// What the browser says of a column's type beyond its spelling: a uuid's version from the function its default calls, and that a type
/// which accepts a size declares none. Pure: the catalog's answers (the deparsed default, the functions it records and their extension) are
/// the arguments.
/// </summary>
public class PostgresColumnTypesTests
{
    [Theory]
    [InlineData("gen_random_uuid()", 0, null, "GenRandomUuid")]
    [InlineData("uuidv4()", 0, null, "UuidV4")]
    [InlineData("uuidv7()", 0, null, "UuidV7")]
    [InlineData("uuidv7('-01:00:00'::interval)", 0, null, "UuidV7Shifted")]
    [InlineData("public.gen_random_uuid()", 1, "pgcrypto", "PgcryptoGenRandomUuid")]
    [InlineData("public.uuid_generate_v1()", 1, "uuid-ossp", "OsspV1")]
    [InlineData("public.uuid_generate_v1mc()", 1, "uuid-ossp", "OsspV1Mc")]
    [InlineData("uuid_generate_v1mc()", 1, "uuid-ossp", "OsspV1Mc")]
    [InlineData("public.uuid_generate_v4()", 1, "uuid-ossp", "OsspV4")]
    [InlineData("public.uuid_generate_v7()", 1, "pg_uuidv7", "PgUuidv7")]
    public void A_default_that_calls_a_known_generator_is_recognised(string text, int functions, string? extension, string expected) =>
        PostgresColumnTypes.UuidDefault(text, functions, extension).Should().Be(Enum.Parse<PostgresUuidDefault>(expected));

    [Theory]
    [InlineData(null, 0, null)]
    [InlineData("", 0, null)]
    [InlineData("app.uuidv7()", 1, null)] // a user's polyfill: one function, no extension
    [InlineData("public.uuid_generate_v4()", 1, null)] // the extension is unknown: not a declared source
    [InlineData("gen_random_uuid()", 1, null)] // a built-in is never recorded, so a count of 1 is somebody else's function
    [InlineData("gen_random_uuid()", 1, "uuid-ossp")]
    [InlineData("COALESCE(NULL::uuid, uuidv7())", 0, null)]
    [InlineData("uuidv7(", 0, null)]
    [InlineData("public.uuid_generate_v3(public.uuid_ns_url(), 'x'::text)", 2, "uuid-ossp")]
    [InlineData("public.uuid_generate_v3(public.uuid_ns_url(), 'x'::text)", 1, "uuid-ossp")]
    [InlineData("public.uuid_generate_v4()", 1, "pgcrypto")] // the right name from the wrong extension
    [InlineData("public.uuid_generate_v4()", 2, "uuid-ossp")]
    [InlineData("'00000000-0000-0000-0000-000000000000'::uuid", 0, null)]
    public void Anything_else_is_no_generator(string? text, int functions, string? extension) =>
        PostgresColumnTypes.UuidDefault(text, functions, extension).Should().BeNull();

    [Fact]
    public void V1mc_is_not_v1_and_a_prefix_is_not_a_name()
    {
        PostgresColumnTypes.UuidDefault("public.uuid_generate_v1mc()", 1, "uuid-ossp").Should().Be(PostgresUuidDefault.OsspV1Mc);
        PostgresColumnTypes.UuidDefault("public.uuid_generate_v1()", 1, "uuid-ossp").Should().Be(PostgresUuidDefault.OsspV1);
        PostgresColumnTypes.UuidDefault("public.my_uuid_generate_v1()", 1, "uuid-ossp").Should().BeNull();
        PostgresColumnTypes.UuidDefault("public.xgen_random_uuid()", 1, "pgcrypto").Should().BeNull();
    }

    [Theory]
    [InlineData("GenRandomUuid", "v4")]
    [InlineData("UuidV4", "v4")]
    [InlineData("PgcryptoGenRandomUuid", "v4")]
    [InlineData("OsspV4", "v4")]
    [InlineData("UuidV7", "v7")]
    [InlineData("UuidV7Shifted", "v7")]
    [InlineData("PgUuidv7", "v7")]
    [InlineData("OsspV1", "v1")]
    [InlineData("OsspV1Mc", "v1")]
    public void Every_generator_has_its_version_label_and_a_title_that_says_it_is_read_from_the_catalog(string name, string label)
    {
        PostgresUuidDefault generator = Enum.Parse<PostgresUuidDefault>(name);

        PostgresTypeWords.UuidLabel(generator).Should().Be(label);
        PostgresTypeWords.UuidTitle(generator).Should().EndWith(PostgresTypeWords.UuidDefaultTail);
    }

    [Fact]
    public void A_uuid_note_is_the_defaults_and_a_uuid_with_no_known_default_has_none()
    {
        ColumnTypeNote note = PostgresColumnTypes.Note("uuid", "gen_random_uuid()", 0, null)!;

        note.Label.Should().Be("v4");
        note.Title.Should().Be(PostgresTypeWords.UuidTitle(PostgresUuidDefault.GenRandomUuid));

        PostgresColumnTypes.Note("uuid", null, 0, null).Should().BeNull();
        PostgresColumnTypes.Note("uuid[]", "gen_random_uuid()", 0, null).Should().BeNull("only a uuid column has a version");
        PostgresColumnTypes.Note("text", "(gen_random_uuid())::text", 0, null).Should().BeNull("a text column's values are text, whatever made them");
    }

    [Theory]
    [InlineData("character varying(40)")]
    [InlineData("character varying(20)[]")]
    [InlineData("numeric(12,2)")]
    [InlineData("numeric(10,2)[]")]
    [InlineData("bit varying(64)")]
    [InlineData("bit(8)")]
    [InlineData("timestamp with time zone")]
    [InlineData("interval")]
    [InlineData("text")]
    [InlineData("uuid[]")]
    [InlineData("app.email")]
    public void A_declared_size_or_another_type_has_no_note(string type) =>
        PostgresColumnTypes.Note(type, null, 0, null).Should().BeNull();

    [Theory]
    [InlineData("character varying", PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthTitle)]
    [InlineData("character varying[]", PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyLengthElementsTitle)]
    [InlineData("bit varying", PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyBitLengthTitle)]
    [InlineData("bit varying[]", PostgresTypeWords.AnyLengthLabel, PostgresTypeWords.AnyBitLengthElementsTitle)]
    [InlineData("numeric", PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionTitle)]
    [InlineData("numeric[]", PostgresTypeWords.AnyPrecisionLabel, PostgresTypeWords.AnyPrecisionElementsTitle)]
    public void A_type_that_accepts_a_size_and_declares_none_says_so(string type, string label, string title)
    {
        ColumnTypeNote note = PostgresColumnTypes.Note(type, null, 0, null)!;

        note.Label.Should().Be(label);
        note.Title.Should().Be(title);
    }
}
