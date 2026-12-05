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
        Text.RowStatement("main", name, [new("id", "i:1")]).Should().BeNull();
        Text.WhereClause([new(name, "i:1")]).Should().BeNull();
    }

    [Fact]
    public void A_where_clause_compares_each_column_with_its_literal_and_tests_a_null_with_is_null()
    {
        Text.WhereClause([new("id", "i:7"), new("name", null)]).Should().Be("where \"id\" = 7\n  and \"name\" is null");
    }

    [Theory]
    [InlineData("i:7", "7")]
    [InlineData("i:-3", "-3")]
    [InlineData("r:2.5", "2.5")]
    [InlineData("r:5", "5")]
    [InlineData("t:007", "'007'")]
    [InlineData("t:5", "'5'")]
    [InlineData("t:7.0", "'7.0'")]
    [InlineData("t:", "''")]
    [InlineData("t:hello", "'hello'")]
    [InlineData("t:x'0aFF'", "'x''0aFF'''")]
    [InlineData("b:0AFF", "x'0AFF'")]
    [InlineData("b:", "x''")]
    [InlineData("n:", "NULL")]
    public void A_literal_follows_the_class_the_key_carries_never_the_look_of_its_value(string key, string literal) =>
        SqliteSqlText.Literal(key).Should().Be(literal);

    [Theory]
    [InlineData("7")]
    [InlineData("x'00ff'")]
    [InlineData("")]
    [InlineData("i:seven")]
    public void A_value_that_is_no_key_has_no_literal_and_no_statement(string value)
    {
        SqliteSqlText.Literal(value).Should().BeNull();
        Text.WhereClause([new("id", value)]).Should().BeNull();
    }

    [Fact]
    public void A_null_key_is_tested_with_is_null()
    {
        Text.WhereClause([new("id", "n:")]).Should().Be("where \"id\" is null");
    }

    [Fact]
    public void A_quote_in_a_literal_is_doubled_and_a_backslash_is_left_alone()
    {
        Text.WhereClause([new("name", "t:it's a \\ path")]).Should().Be("where \"name\" = 'it''s a \\ path'");
    }

    [Fact]
    public void A_value_with_a_nul_is_no_statement()
    {
        Text.WhereClause([new("name", "t:a\0b")]).Should().BeNull();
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
        Text.RowStatement("main", "t", [new("id", "i:7")]).Should().Be("select * from \"main\".\"t\"\nwhere \"id\" = 7");
    }

    /// <summary>The text is only ever shown: pasted into the studio's own read-only console it must parse, so SQLite itself is asked to prepare what the builder wrote.</summary>
    [Fact]
    public void What_the_builder_writes_is_a_statement_sqlite_accepts()
    {
        using Support.TempFolder folder = new();
        string path = Support.TestDatabase.Create(folder);
        string statement = Text.RowStatement("main", "t", [new("x", "t:it's"), new("owner", null)])!;

        using Microsoft.Data.Sqlite.SqliteConnection connection = new(Support.TestDatabase.HostString(path));
        connection.Open();

        Support.TestDatabase.Run(connection, statement).Should().Be(0, "no row of the fixture has that x, and the statement ran");
    }
}
