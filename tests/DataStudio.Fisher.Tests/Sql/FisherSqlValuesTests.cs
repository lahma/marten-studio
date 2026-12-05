using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>The forms Fisher stores a value in (MAP-P401 §5.4, traps 1 and 2), and what a statement is made of (hard rule 4).</summary>
public class FisherSqlValuesTests
{
    [Fact]
    public void A_guid_binds_as_lowercase_canonical_text()
    {
        Guid id = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");

        FisherSqlText.Bind(id).Should().Be("abcdef01-2345-6789-abcd-ef0123456789");
    }

    [Fact]
    public void A_moment_binds_as_utc_text_with_milliseconds_and_a_Z()
    {
        DateTimeOffset local = new(2026, 12, 5, 14, 30, 15, 123, TimeSpan.FromHours(2));

        FisherSqlText.Bind(local).Should().Be("2026-12-05T12:30:15.123Z");
        FisherSqlText.ParseTimestamp("2026-12-05T12:30:15.123Z").Should().Be(local);
    }

    [Fact]
    public void A_flag_binds_as_zero_or_one_and_a_whole_number_as_a_long()
    {
        FisherSqlText.Bind(true).Should().Be(1L);
        FisherSqlText.Bind(false).Should().Be(0L);
        FisherSqlText.Bind(7).Should().Be(7L).And.BeOfType<long>();
    }

    [Fact]
    public void A_value_no_column_holds_is_refused()
    {
        FluentActions.Invoking(() => FisherSqlText.Bind(1.5m)).Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("INTEGER", "42", 42L)]
    [InlineData("TEXT", "42", "42")]
    [InlineData(null, "abc", "abc")]
    public void A_text_becomes_what_the_column_holds(string? type, string text, object expected)
    {
        FisherSqlText.ForColumn(type, text).Should().Be(expected);
    }

    [Fact]
    public void A_text_that_is_not_a_number_matches_nothing_in_an_integer_column()
    {
        FisherSqlText.ForColumn("INTEGER", "abc").Should().BeNull();
    }

    [Fact]
    public void A_guid_text_is_never_folded_by_the_column_rule()
    {
        FisherSqlText.ForColumn("TEXT", "ABCDEF01-2345-6789-ABCD-EF0123456789").Should().Be("ABCDEF01-2345-6789-ABCD-EF0123456789");
    }

    [Theory]
    [InlineData("main", "fi_")]
    [InlineData("MAIN", "fi_")]
    [InlineData(null, "fi_")]
    [InlineData("  ", "fi_")]
    [InlineData("app", "app_fi_")]
    public void The_prefix_folds_the_schema_name_in(string? schema, string expected)
    {
        FisherSqlText.Prefix(schema).Should().Be(expected);
    }

    [Fact]
    public void An_identifier_that_cannot_be_written_is_refused()
    {
        FluentActions.Invoking(() => FisherSqlText.Quote("a\"b")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => FisherSqlText.Quote(" ")).Should().Throw<ArgumentException>();
        FisherSqlText.Quote("fi_events").Should().Be("\"fi_events\"");
    }

    [Fact]
    public void A_value_is_a_parameter_never_text()
    {
        FisherStatement statement = new FisherStatementWriter().Append("select ").Value("x'; drop table t; --").Build();

        statement.Text.Should().Be("select $p0");
        statement.Parameters.Should().ContainSingle().Which.Value.Should().Be("x'; drop table t; --");
    }
}
