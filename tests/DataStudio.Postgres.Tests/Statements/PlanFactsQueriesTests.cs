using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Tests.Statements;

/// <summary>The facts read's statements hold no backslash (REVIEW-PL-1 B1, #185).</summary>
public class PlanFactsQueriesTests
{
    [Fact]
    public void No_statement_of_the_facts_read_holds_a_backslash()
    {
        // In an ordinary string literal a backslash is an escape when standard_conforming_strings is off, and the three patterns that
        // read an expression index's stored tree then fail to compile ("parentheses () not balanced"): bracket expressions only.
        PlanFactsQueries.Statements.Should().NotBeEmpty();

        foreach (string statement in PlanFactsQueries.Statements)
        {
            statement.Should().NotContain("\\", "a pattern is written with [(], [{], [0-9] and [A-Za-z0-9_]: " + statement[..Math.Min(60, statement.Length)]);
        }
    }
}
