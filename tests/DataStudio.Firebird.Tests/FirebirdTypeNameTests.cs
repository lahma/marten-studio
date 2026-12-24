using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Tests;

/// <summary>A declared type in Firebird's words, from the numbers <c>RDB$FIELDS</c> keeps.</summary>
public class FirebirdTypeNameTests
{
    internal static FirebirdFieldRow Field(
        int type,
        int subType = 0,
        int precision = 0,
        int scale = 0,
        int length = 0,
        int? characterLength = null,
        string? characterSet = null,
        string? collation = null,
        string? defaultCollation = null,
        int? segmentLength = null,
        params (int Lower, int Upper)[] dimensions) =>
        new(type, subType, length, precision, scale, characterLength, characterSet, collation, defaultCollation, segmentLength, dimensions);

    [Theory]
    [InlineData(7, 0, 0, 0, "SMALLINT")]
    [InlineData(8, 0, 0, 0, "INTEGER")]
    [InlineData(16, 0, 0, 0, "BIGINT")]
    [InlineData(26, 0, 0, 0, "INT128")]
    [InlineData(16, 1, 18, -2, "NUMERIC(18,2)")]
    [InlineData(8, 2, 9, -3, "DECIMAL(9,3)")]
    [InlineData(7, 1, 0, -1, "NUMERIC(4,1)")]
    [InlineData(26, 1, 38, -10, "NUMERIC(38,10)")]
    [InlineData(10, 0, 0, 0, "FLOAT")]
    [InlineData(27, 0, 0, 0, "DOUBLE PRECISION")]
    [InlineData(27, 0, 0, -2, "NUMERIC(15,2)")]
    [InlineData(12, 0, 0, 0, "DATE")]
    [InlineData(13, 0, 0, 0, "TIME")]
    [InlineData(35, 0, 0, 0, "TIMESTAMP")]
    [InlineData(28, 0, 0, 0, "TIME WITH TIME ZONE")]
    [InlineData(29, 0, 0, 0, "TIMESTAMP WITH TIME ZONE")]
    [InlineData(23, 0, 0, 0, "BOOLEAN")]
    [InlineData(24, 0, 16, 0, "DECFLOAT(16)")]
    [InlineData(25, 0, 34, 0, "DECFLOAT(34)")]
    [InlineData(261, 0, 0, 0, "BLOB SUB_TYPE BINARY")]
    [InlineData(261, 1, 0, 0, "BLOB SUB_TYPE TEXT")]
    [InlineData(261, -3, 0, 0, "BLOB SUB_TYPE -3")]
    [InlineData(99, 0, 0, 0, "UNKNOWN(99)")]
    public void A_type_is_named_as_Firebird_declares_it(int type, int subType, int precision, int scale, string expected) =>
        FirebirdTypes.Declared(Field(type, subType, precision, scale), "UTF8").Should().Be(expected);

    [Fact]
    public void A_character_type_has_its_length_in_characters_and_its_character_set()
    {
        FirebirdTypes.Declared(Field(37, length: 160, characterLength: 40, characterSet: "UTF8"), "UTF8").Should().Be("VARCHAR(40) CHARACTER SET UTF8");
        FirebirdTypes.Declared(Field(14, length: 3, characterLength: 3, characterSet: "WIN1252"), "UTF8").Should().Be("CHAR(3) CHARACTER SET WIN1252");
    }

    [Theory]
    [InlineData("NONE", "VARCHAR(8)")]
    [InlineData(null, "VARCHAR(8)")]
    [InlineData("UTF8", "VARCHAR(8) CHARACTER SET NONE")]
    public void The_character_set_NONE_is_written_only_where_the_database_has_another(string? database, string expected) =>
        FirebirdTypes.Declared(Field(37, length: 8, characterLength: 8, characterSet: "NONE"), database).Should().Be(expected);

    [Fact]
    public void An_array_has_its_bounds_with_a_lower_bound_of_one_left_out()
    {
        FirebirdTypes.Declared(Field(8, dimensions: [(1, 4)]), "UTF8").Should().Be("INTEGER[4]");
        FirebirdTypes.Declared(Field(8, dimensions: [(0, 3), (1, 2)]), "UTF8").Should().Be("INTEGER[0:3, 2]");
        FirebirdTypes.Declared(Field(37, characterLength: 5, characterSet: "UTF8", dimensions: [(1, 2)]), "UTF8").Should().Be("VARCHAR(5)[2] CHARACTER SET UTF8");
    }

    [Fact]
    public void A_blob_names_its_segment_size_only_where_it_is_not_the_usual_one()
    {
        FirebirdTypes.Declared(Field(261, segmentLength: 80), "UTF8").Should().Be("BLOB SUB_TYPE BINARY");
        FirebirdTypes.Declared(Field(261, segmentLength: 4096), "UTF8").Should().Be("BLOB SUB_TYPE BINARY SEGMENT SIZE 4096");
    }

    [Fact]
    public void A_collation_is_said_only_where_it_is_not_the_character_sets_own()
    {
        FirebirdTypes.Collation(Field(37, characterSet: "UTF8", collation: "UNICODE_CI", defaultCollation: "UTF8")).Should().Be("UNICODE_CI");
        FirebirdTypes.Collation(Field(37, characterSet: "UTF8", collation: "UTF8", defaultCollation: "UTF8")).Should().BeNull();
        FirebirdTypes.Collation(Field(8, collation: "UNICODE_CI", defaultCollation: "UTF8")).Should().BeNull("only character data collates");
    }

    [Theory]
    [InlineData("EMAIL", true)]
    [InlineData("RDB$12", false)]
    [InlineData("", false)]
    public void A_domain_the_user_named_is_told_from_the_one_Firebird_made_for_a_column(string field, bool expected) =>
        FirebirdTypes.IsUserDomain(field).Should().Be(expected);
}
