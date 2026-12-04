using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>
/// The SQL text the kit shows a person in SQLite's dialect (<c>SqliteSqlText</c>): double-quoted identifiers, single-quoted literals, <c>is null</c> for a NULL, and
/// <see langword="null" /> for a name or a value it cannot write safely.
/// </summary>
public class SqliteSqlTextTests
{
    private static readonly SqliteSqlText Text = SqliteSqlText.Instance;

    [Fact]
    public void A_select_of_a_relation_is_quoted_and_limited_to_the_console_rows()
    {
        Text.ConsoleRowLimit.Should().Be(100);
        Text.SelectStatement("main", "t").Should().Be("select * from \"main\".\"t\" limit 100");
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("")]
    [InlineData(" ")]
    public void A_name_that_cannot_be_printed_safely_is_no_statement(string name)
    {
        Text.SelectStatement("main", name).Should().BeNull();
        Text.SelectStatement(name, "t").Should().BeNull();
        Text.RowStatement("main", name, [new("id", "1")]).Should().BeNull();
        Text.WhereClause([new(name, "1")]).Should().BeNull();
    }

    [Fact]
    public void A_where_clause_compares_each_column_with_its_literal_and_tests_a_null_with_is_null()
    {
        Text.WhereClause([new("id", "7"), new("name", null)]).Should().Be("where \"id\" = 7\n  and \"name\" is null");
    }

    [Theory]
    [InlineData("7", "7")]
    [InlineData("-3", "-3")]
    [InlineData("2.5", "2.5")]
    [InlineData("007", "'007'")]
    [InlineData("7.0", "'7.0'")]
    [InlineData("1e5", "'1e5'")]
    [InlineData("12345678901234567890", "'12345678901234567890'")]
    [InlineData("", "''")]
    [InlineData("hello", "'hello'")]
    [InlineData("x'0aFF'", "x'0AFF'")]
    [InlineData("x''", "x''")]
    [InlineData("x'0aF'", "'x''0aF'''")]
    public void A_literal_follows_the_value_a_number_as_it_is_printed_is_bare_a_blob_is_hex_and_the_rest_is_quoted(string value, string literal) =>
        SqliteSqlText.Literal(value).Should().Be(literal);

    [Fact]
    public void A_quote_in_a_literal_is_doubled_and_a_backslash_is_left_alone()
    {
        Text.WhereClause([new("name", "it's a \\ path")]).Should().Be("where \"name\" = 'it''s a \\ path'");
    }

    [Fact]
    public void A_value_with_a_nul_is_no_statement()
    {
        Text.WhereClause([new("name", "a\0b")]).Should().BeNull();
    }

    [Fact]
    public void No_columns_is_no_where_clause_and_no_row_statement()
    {
        Text.WhereClause([]).Should().BeNull();
        Text.RowStatement("main", "t", []).Should().BeNull();
    }

    [Fact]
    public void A_row_statement_is_the_select_of_its_table_and_the_where_clause_of_its_key()
    {
        Text.RowStatement("main", "t", [new("id", "7")]).Should().Be("select * from \"main\".\"t\"\nwhere \"id\" = 7");
    }

    /// <summary>The text is only ever shown: pasted into the studio's own read-only console it must parse, so SQLite itself is asked to prepare what the builder wrote.</summary>
    [Fact]
    public void What_the_builder_writes_is_a_statement_sqlite_accepts()
    {
        using Support.TempFolder folder = new();
        string path = Support.TestDatabase.Create(folder);
        string statement = Text.RowStatement("main", "t", [new("x", "it's"), new("owner", null)])!;

        using Microsoft.Data.Sqlite.SqliteConnection connection = new(Support.TestDatabase.HostString(path));
        connection.Open();

        Support.TestDatabase.Run(connection, statement).Should().Be(0, "no row of the fixture has that x, and the statement ran");
    }
}
