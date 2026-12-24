using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Tests.Console;

/// <summary>
/// The place a Firebird error names, turned into the editor's: a line, and a column the server counts in UTF-8 bytes. The numbers are the ones servers 3, 4 and 5 gave for
/// these statements.
/// </summary>
public class FirebirdConsoleErrorsTests
{
    [Theory]
    [InlineData("selec 1 from rdb$database", 1, 1, "selec")]
    [InlineData("select id\nfrom orders\nwhere where id = 1", 3, 7, "where id")]
    [InlineData("select id\r\nfrom orders\r\nwhere where id = 1", 3, 7, "where id")]
    [InlineData("select 'é€é€é€', nocolumn from orders", 1, 27, "nocolumn")]
    [InlineData("select '😊😊', nocolumn from orders", 1, 20, "nocolumn")]
    public void A_line_and_a_column_of_bytes_are_the_offset_of_that_character(string statement, int line, int column, string at)
    {
        int offset = FirebirdConsoleErrors.OffsetOf(statement, line, column);

        offset.Should().BeGreaterThanOrEqualTo(0);
        statement[offset..].Should().StartWith(at);
    }

    [Theory]
    [InlineData("select 1", 1, 9, 8)] // Past the last character: an unexpected end.
    [InlineData("select 1", 1, 10, -1)]
    [InlineData("select 1", 2, 1, -1)]
    [InlineData("select 1", 0, 1, -1)]
    [InlineData("select 1", 1, 0, -1)]
    [InlineData("select 1", 850868864, 31578, -1)] // What an unterminated string gives.
    [InlineData("select 1", 1, -5, -1)]
    [InlineData("select 'é' x", 1, 10, -1)] // Inside a character of two bytes.
    public void Numbers_that_are_no_place_in_the_statement_give_none(string statement, int line, int column, int expected) =>
        FirebirdConsoleErrors.OffsetOf(statement, line, column).Should().Be(expected);

    [Theory]
    [InlineData(new[] { 335544569, 335544436, -104, 335544634, 1, 8, 335544382, 0, 335544569 }, 7)]
    [InlineData(new[] { 335544569, 335544436, -206, 335544578, 335544382, 0, 336397208, 1, 8, 335544569 }, 7)]
    [InlineData(new[] { 335544569, 335544436, -104, 335544851, 1, 8, 335544569 }, 7)]
    [InlineData(new[] { 335544352, 335544569 }, -1)]
    [InlineData(new[] { 335544634 }, -1)]
    public void The_two_numbers_after_the_three_codes_are_the_place(int[] numbers, int expected) =>
        FirebirdConsoleErrors.OffsetOf(numbers, "select nocolumn from t").Should().Be(expected);

    [Fact]
    public void A_failure_that_is_not_the_servers_names_its_type_and_nothing_else()
    {
        SqlError error = FirebirdConsoleErrors.From(new OverflowException("secret path C:\\db"), "select 1", new Version(4, 0));

        error.MessageText.Should().Contain(nameof(OverflowException)).And.NotContain("secret").And.NotContain("3.0", "the cast is only that server's need");
        FirebirdConsoleErrors.From(new OverflowException(), "select 1", new Version(3, 0)).MessageText.Should().Contain("as varchar(17)");
        error.Position.Should().Be(0);
        FirebirdConsoleErrors.IsConnectionLost(new OverflowException()).Should().BeFalse();
    }
}
