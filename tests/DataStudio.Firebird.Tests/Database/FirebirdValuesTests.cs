using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Database;

/// <summary>How a value is written as a key and bound again, how a name is written for a person, and what the module says of its record key.</summary>
public class FirebirdValuesTests
{
    [Fact]
    public void A_value_is_written_in_the_form_that_reads_back_as_itself_whatever_the_servers_culture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fi-FI");

        try
        {
            KeyText(0.1 + 0.2, "D").Should().Be("0.30000000000000004");
            KeyText(1.5f, "F").Should().Be("1.5");
            KeyText("2.50", "CAST").Should().Be("2.50");
            KeyText(new Guid("00112233-4455-6677-8899-aabbccddeeff"), "U").Should().Be("x'00112233445566778899AABBCCDDEEFF'");
            KeyText(new byte[] { 0x41, 0x42 }, FirebirdValues.HexAlias).Should().Be("x'4142'", "an OCTETS value is never text");
            KeyText(new byte[] { 0x41, 0x42 }, "CAST").Should().Be("AB");
            KeyText(new byte[] { 0xC4, 0xD6 }, "CAST").Should().Be("x'C4D6'", "bytes that are not UTF-8 are said as bytes");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("AB")]
    [InlineData("äö €")]
    [InlineData("")]
    [InlineData("x'41'")]
    [InlineData("a\0b")]
    public void A_NONE_value_of_any_bytes_round_trips_through_its_key_text(string written)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(written);

        foreach (string set in new[] { "UTF8", "WIN1252", "GBK" })
        {
            FirebirdNoneText none = FirebirdNoneText.For(set, null);
            string key = FirebirdValues.KeyText(bytes, "CAST", none);
            object bound = Bind(FirebirdColumnKind.NoneText, key, none);

            bound.Should().BeOfType<byte[]>(set).Which.Should().Equal(bytes, set);
        }
    }

    [Fact]
    public void Every_set_the_studio_names_decodes_without_being_registered()
    {
        foreach (string name in FirebirdNoneText.Names)
        {
            FirebirdNoneText none = FirebirdNoneText.For(name, null);

            none.Name.Should().Be(name);
            none.Decode("Ab 1"u8.ToArray()).Should().Be("Ab 1", name);
        }
    }

    [Theory]
    [InlineData(null, null, "UTF8")]
    [InlineData(null, "NONE", "UTF8")]
    [InlineData(null, "win1251", "WIN1251")]
    [InlineData("WIN1252", "WIN1251", "WIN1252")]
    [InlineData(null, "CP943C", "ASCII")]
    public void The_set_of_NONE_bytes_is_the_options_else_the_hosts_else_UTF8(string? configured, string? host, string expected) =>
        FirebirdNoneText.For(configured, host).Name.Should().Be(expected);

    [Fact]
    public void A_NONE_value_is_text_only_where_its_bytes_are_text_of_the_set()
    {
        FirebirdNoneText windows = FirebirdNoneText.For("WIN1252", null);

        FirebirdNoneText.Utf8.Decode([0xC4, 0xD6]).Should().BeNull();
        windows.Decode([0xC4, 0xD6]).Should().Be("ÄÖ");
        FirebirdNoneText.Utf8.DecodeStart([0x41, 0xC3]).Should().Be("A", "the cut went through a character");
        FirebirdNoneText.Utf8.DecodeStart([0xFF, 0x41]).Should().BeNull();
        windows.Encode("Ω").Should().BeNull("no best fit writes a letter the set does not hold");

        Bind(FirebirdColumnKind.NoneText, "Ω", windows).Should().BeOfType<byte[]>().Which.Should().HaveCount(18, "longer than the column, which the server refuses");
    }

    private static string KeyText(object value, string alias) => FirebirdValues.KeyText(value, alias, FirebirdNoneText.Utf8);

    private static object Bind(FirebirdColumnKind kind, string value, FirebirdNoneText? none = null, int? scale = null) =>
        FirebirdValues.Bind(new FirebirdColumnFacts("C", kind, Scale: scale), value, none ?? FirebirdNoneText.Utf8);

    [Theory]
    [InlineData("x'0aFF'", true)]
    [InlineData("x''", true)]
    [InlineData("x'0'", false)]
    [InlineData("x'0g'", false)]
    [InlineData("0AFF", false)]
    [InlineData("x'0AFF", false)]
    public void Only_a_whole_hex_literal_is_bytes(string text, bool expected) => FirebirdValues.TryHex(text, out _).Should().Be(expected);

    [Fact]
    public void A_floating_value_is_bound_as_a_number_and_what_is_no_number_never_as_another_one()
    {
        Bind(FirebirdColumnKind.Double, "1.5").Should().Be(1.5);
        Bind(FirebirdColumnKind.Single, "1.5").Should().Be(1.5f);
        Bind(FirebirdColumnKind.Double, "1,5").Should().Be("not a number: 1,5", "the provider would read it in the server's culture");
        Bind(FirebirdColumnKind.Exact, "170141183460469231731687303715884105727").Should().Be("170141183460469231731687303715884105727");

        foreach (string held in new[] { "-170141183460469231731687303715884105728", "+7", " 1.50000 ", ".5", "2." })
        {
            Bind(FirebirdColumnKind.Exact, held, scale: 1).Should().Be(held);
        }

        foreach (string rounded in new[] { "1.55", "1e-3", "1,5", "", ".", "-", "abc" })
        {
            Bind(FirebirdColumnKind.Exact, rounded, scale: 1)
                .Should().Be("not a number the column holds: " + rounded, "the cast to the column's type would round it, or it is no number");
        }
    }

    [Fact]
    public void An_OCTETS_value_is_bound_from_its_literal_or_a_UUIDs_form()
    {
        byte[] bytes = [0, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF];

        Bind(FirebirdColumnKind.Uuid, "x'00112233445566778899AABBCCDDEEFF'").Should().BeOfType<byte[]>().Which.Should().Equal(bytes);
        Bind(FirebirdColumnKind.Uuid, "00112233-4455-6677-8899-aabbccddeeff").Should().BeOfType<byte[]>().Which.Should().Equal(bytes);
    }

    [Theory]
    [InlineData("CUSTOMERS", "CUSTOMERS")]
    [InlineData("MY_T$1", "MY_T$1")]
    [InlineData("Customers", "\"Customers\"")]
    [InlineData("MY TABLE", "\"MY TABLE\"")]
    [InlineData("1ST", "\"1ST\"")]
    [InlineData("_X", "\"_X\"")]
    [InlineData("ORDER", "\"ORDER\"")]
    [InlineData("VALUE", "\"VALUE\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    public void A_name_is_quoted_for_a_person_only_where_it_needs_it(string name, string expected) => FirebirdSqlText.Name(name).Should().Be(expected);

    [Fact]
    public void The_statements_a_person_is_shown_quote_what_needs_it()
    {
        FirebirdSqlText sql = FirebirdSqlText.Instance;

        sql.SelectStatement(string.Empty, "COUNTRY").Should().Be("select * from COUNTRY fetch first 100 rows only");
        sql.RowStatement(string.Empty, "Order Lines", [new("ID", "1"), new("note", "it's")])
            .Should().Be("select * from \"Order Lines\"\nwhere ID = '1'\n  and \"note\" = 'it''s'");

        sql.RowStatement(string.Empty, "Order\u202ELines", [new("ID", "1")]).Should().BeNull("a name that does not read as what it is has no statement");
        sql.WhereClause([new("ID\n", "1")]).Should().BeNull();
        sql.SelectStatement(string.Empty, "Order\u202ELines").Should().BeNull();
    }

    [Theory]
    [InlineData("BLOB SUB_TYPE TEXT", "Text")]
    [InlineData("BLOB SUB_TYPE 0", "Binary")]
    [InlineData("CHAR(16) CHARACTER SET OCTETS", "Uuid")]
    [InlineData("VARCHAR(16) CHARACTER SET OCTETS", "Binary")]
    [InlineData("VARCHAR(20)", "Text")]
    [InlineData("INTEGER[1:3]", "Array")]
    [InlineData("BIGINT", "Number")]
    [InlineData("NUMERIC(38,4)", "Number")]
    [InlineData("TIMESTAMP WITH TIME ZONE", "Timestamp")]
    [InlineData("BOOLEAN", "Boolean")]
    public void A_types_words_say_its_kind(string type, string expected)
    {
        using ServiceProvider host = FirebirdHost.Build();
        using IServiceScope scope = host.CreateScope();
        IDatabaseRowSource source = scope.ServiceProvider.GetRequiredService<IDatabaseRowSource>();

        source.KindOf(type).ToString().Should().Be(expected);
    }
}
