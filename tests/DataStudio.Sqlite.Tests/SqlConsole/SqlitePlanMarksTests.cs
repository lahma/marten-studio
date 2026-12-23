using Microsoft.Data.Sqlite;

using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>
/// The marks of a plan's lines, read from SQLite's own words: fixtures as 3.40.1 printed them and as libraries before 3.36 worded them, and the plans the bundled
/// library gives now.
/// </summary>
public sealed class SqlitePlanMarksTests
{
    private const ConsolePlanMark None = ConsolePlanMark.None;
    private const ConsolePlanMark Full = ConsolePlanMark.FullScan;
    private const ConsolePlanMark Index = ConsolePlanMark.Index;
    private const ConsolePlanMark Sort = ConsolePlanMark.Sort;

    private static ConsolePlanMark[] Marks(params string[] lines) =>
        [.. SqlitePlanMarks.Mark([.. lines.Select(static (text, i) => new ConsolePlanNode(i + 1, 0, text))]).Select(static x => x.Mark)];

    /// <summary>As 3.40.1 printed them.</summary>
    [Theory]
    [InlineData("SCAN t", Full)]
    [InlineData("SCAN t USING COVERING INDEX ix_a", Full)]
    [InlineData("SCAN t USING INDEX ix_a", Full)]
    [InlineData("SCAN t USING INDEX ix_a LEFT-JOIN", Full)]
    [InlineData("SEARCH t USING INTEGER PRIMARY KEY (rowid=?)", Index)]
    [InlineData("SEARCH t USING INDEX ix_a (a=?)", Index)]
    [InlineData("SEARCH s USING AUTOMATIC COVERING INDEX (a=?)", Full)]
    [InlineData("SEARCH s USING AUTOMATIC PARTIAL COVERING INDEX (a=?)", Full)]
    [InlineData("SEARCH s USING AUTOMATIC INDEX (a=?)", Full)]
    [InlineData("SCAN s USING AUTOMATIC COVERING INDEX (a=?)", Full)]
    [InlineData("SEARCH u", None)]
    [InlineData("SCAN CONSTANT ROW", None)]
    [InlineData("SCAN 3 CONSTANT ROWS", None)]
    [InlineData("SCAN 3-ROW VALUES CLAUSE", None)]
    [InlineData("SCAN f VIRTUAL TABLE INDEX 0:M1", None)]
    [InlineData("SCAN f VIRTUAL TABLE INDEX 0:", None)]
    [InlineData("SCAN u LEFT-JOIN", Full)]
    [InlineData("SCAN (subquery-1)", None)]
    [InlineData("SCAN my table", Full)]
    [InlineData("USE TEMP B-TREE FOR ORDER BY", Sort)]
    [InlineData("USE TEMP B-TREE FOR DISTINCT", Sort)]
    [InlineData("USE TEMP B-TREE FOR GROUP BY", Sort)]
    [InlineData("USE TEMP B-TREE FOR RIGHT PART OF ORDER BY", Sort)]
    [InlineData("MULTI-INDEX OR", None)]
    [InlineData("INDEX 1", None)]
    [InlineData("UNION USING TEMP B-TREE", None)]
    [InlineData("COMPOUND QUERY", None)]
    [InlineData("CORRELATED SCALAR SUBQUERY 1", None)]
    [InlineData("BLOOM FILTER ON t (x=?)", None)]
    public void A_line_is_marked_by_its_words(string line, object mark) => Marks(line).Should().Equal((ConsolePlanMark) mark);

    /// <summary>Before 3.36 a line said <c>TABLE</c> and <c>SUBQUERY n</c>.</summary>
    [Theory]
    [InlineData("SCAN TABLE t", Full)]
    [InlineData("SCAN TABLE t AS a", Full)]
    [InlineData("SCAN TABLE t USING COVERING INDEX ix_a", Full)]
    [InlineData("SEARCH TABLE t USING INDEX ix_a (a=?)", Index)]
    [InlineData("SCAN SUBQUERY 1", None)]
    public void An_older_librarys_wording_is_read_too(string line, object mark) => Marks(line).Should().Equal((ConsolePlanMark) mark);

    [Fact]
    public void What_the_plan_makes_itself_is_no_table_to_read_in_full()
    {
        Marks("MATERIALIZE c", "SCAN t USING COVERING INDEX ix_a", "SCAN c").Should().Equal(None, Full, None);
        Marks("MATERIALIZE c", "SCAN c USING INDEX ix_a").Should().Equal(None, None);
        Marks("CO-ROUTINE n", "SETUP", "SCAN CONSTANT ROW", "RECURSIVE STEP", "SCAN n", "SCAN n").Should().Equal(None, None, None, None, None, None);
        Marks("MATERIALIZE s", "SCAN u", "SEARCH s USING INDEX ix_a (a=?)").Should().Equal(None, Full, Index);
        Marks("SCAN c", "MATERIALIZE c").Should().Equal(None, None);

        // A CTE read under an alias cannot be told from a table by its line.
        Marks("MATERIALIZE c", "SCAN d").Should().Equal(None, Full);
    }

    /// <summary>The bundled library's own plans, so that a change of its wording is seen.</summary>
    [Theory]
    [InlineData("select * from t", "F")]
    [InlineData("select a from t", "F")]
    [InlineData("select * from t where id = 1", "I")]
    [InlineData("select * from t where a = 'x'", "I")]
    [InlineData("select * from t order by b", "FS")]
    [InlineData("select distinct b from t", "FS")]
    [InlineData("select b, count(*) from t group by b", "FS")]
    [InlineData("select 1", "")]
    [InlineData("values (1), (2), (3)", "")]
    [InlineData("select * from t join u on u.t = t.id", "FI")]

    // Neither side has an index on what is joined: SQLite builds one for the statement, from the whole of a table.
    [InlineData("select * from t cross join u on u.x = t.b", "FF")]
    [InlineData("with c as materialized (select a from t) select * from c", "F")]
    [InlineData("with recursive n(i) as (select 1 union all select i + 1 from n where i < 3) select * from n", "")]
    [InlineData("select * from f where f match 'x'", "")]
    [InlineData("select * from json_each('[1]')", "")]
    [InlineData("select (select max(x) from u where u.t = t.id) from t", "F")]
    public void The_bundled_librarys_plans_are_marked(string statement, string marks)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        TestDatabase.Execute(connection, "create table t (id integer primary key, a text, b text)");
        TestDatabase.Execute(connection, "create table u (id integer primary key, t integer, x)");
        TestDatabase.Execute(connection, "create index ix_a on t (a)");
        TestDatabase.Execute(connection, "create virtual table f using fts5(body)");

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "explain query plan " + statement;
        List<ConsolePlanNode> nodes = [];

        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                nodes.Add(new ConsolePlanNode(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(3)));
            }
        }

        string seen = string.Concat(SqlitePlanMarks.Mark(nodes).Select(static x => x.Mark switch
        {
            ConsolePlanMark.FullScan => "F",
            ConsolePlanMark.Index => "I",
            ConsolePlanMark.Sort => "S",
            _ => string.Empty,
        }));

        seen.Should().Be(marks, "{0} planned as: {1}", statement, string.Join(" | ", nodes.Select(static x => x.Text)));
    }
}
