using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Tests;

/// <summary>Every kind of value of <c>RDB$TRIGGER_TYPE</c> a server writes, decoded.</summary>
public class FirebirdTriggerTypeTests
{
    private static readonly string[] Actions = ["INSERT", "UPDATE", "DELETE"];

    /// <summary>Every trigger of a table there can be: one to three different actions in any order, before or after, with Firebird's own number for it.</summary>
    public static TheoryData<long, string> TableTriggers()
    {
        TheoryData<long, string> data = [];

        foreach (int[] actions in Orders())
        {
            for (int phase = 0; phase <= 1; phase++)
            {
                long value = phase;

                for (int slot = 0; slot < actions.Length; slot++)
                {
                    value |= (long) (actions[slot] + 1) << (1 + (2 * slot));
                }

                data.Add(value - 1, (phase == 0 ? "BEFORE " : "AFTER ") + string.Join(" OR ", actions.Select(x => Actions[x])));
            }
        }

        return data;
    }

    private static IEnumerable<int[]> Orders()
    {
        for (int a = 0; a < 3; a++)
        {
            yield return [a];

            for (int b = 0; b < 3; b++)
            {
                if (b == a)
                {
                    continue;
                }

                yield return [a, b];

                for (int c = 0; c < 3; c++)
                {
                    if (c != a && c != b)
                    {
                        yield return [a, b, c];
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(TableTriggers))]
    public void A_table_trigger_is_its_moment_and_its_actions_in_order(long type, string clause)
    {
        FirebirdTriggerType decoded = FirebirdTriggerType.Decode(type);

        decoded.Clause.Should().Be(clause);
        decoded.OnTable.Should().BeTrue();
    }

    [Fact]
    public void There_are_thirty_table_triggers_and_the_six_simple_ones_have_the_numbers_the_documentation_gives()
    {
        TableTriggers().Should().HaveCount(30);

        new long[] { 1, 2, 3, 4, 5, 6 }.Select(static x => FirebirdTriggerType.Decode(x).Clause)
            .Should().Equal("BEFORE INSERT", "AFTER INSERT", "BEFORE UPDATE", "AFTER UPDATE", "BEFORE DELETE", "AFTER DELETE");
    }

    [Theory]
    [InlineData(8192, "ON CONNECT")]
    [InlineData(8193, "ON DISCONNECT")]
    [InlineData(8194, "ON TRANSACTION START")]
    [InlineData(8195, "ON TRANSACTION COMMIT")]
    [InlineData(8196, "ON TRANSACTION ROLLBACK")]
    public void A_database_trigger_is_its_moment(long type, string clause)
    {
        FirebirdTriggerType decoded = FirebirdTriggerType.Decode(type);

        decoded.Clause.Should().Be(clause);
        decoded.OnTable.Should().BeFalse();
    }

    [Theory]
    [InlineData(1, "CREATE TABLE")]
    [InlineData(2, "ALTER TABLE")]
    [InlineData(3, "DROP TABLE")]
    [InlineData(4, "CREATE PROCEDURE")]
    [InlineData(5, "ALTER PROCEDURE")]
    [InlineData(6, "DROP PROCEDURE")]
    [InlineData(7, "CREATE FUNCTION")]
    [InlineData(8, "ALTER FUNCTION")]
    [InlineData(9, "DROP FUNCTION")]
    [InlineData(10, "CREATE TRIGGER")]
    [InlineData(11, "ALTER TRIGGER")]
    [InlineData(12, "DROP TRIGGER")]
    [InlineData(16, "CREATE EXCEPTION")]
    [InlineData(17, "ALTER EXCEPTION")]
    [InlineData(18, "DROP EXCEPTION")]
    [InlineData(19, "CREATE VIEW")]
    [InlineData(20, "ALTER VIEW")]
    [InlineData(21, "DROP VIEW")]
    [InlineData(22, "CREATE DOMAIN")]
    [InlineData(23, "ALTER DOMAIN")]
    [InlineData(24, "DROP DOMAIN")]
    [InlineData(25, "CREATE ROLE")]
    [InlineData(26, "ALTER ROLE")]
    [InlineData(27, "DROP ROLE")]
    [InlineData(28, "CREATE INDEX")]
    [InlineData(29, "ALTER INDEX")]
    [InlineData(30, "DROP INDEX")]
    [InlineData(31, "CREATE SEQUENCE")]
    [InlineData(32, "ALTER SEQUENCE")]
    [InlineData(33, "DROP SEQUENCE")]
    [InlineData(34, "CREATE USER")]
    [InlineData(35, "ALTER USER")]
    [InlineData(36, "DROP USER")]
    [InlineData(37, "CREATE COLLATION")]
    [InlineData(38, "DROP COLLATION")]
    [InlineData(39, "ALTER CHARACTER SET")]
    [InlineData(40, "CREATE PACKAGE")]
    [InlineData(41, "ALTER PACKAGE")]
    [InlineData(42, "DROP PACKAGE")]
    [InlineData(43, "CREATE PACKAGE BODY")]
    [InlineData(44, "DROP PACKAGE BODY")]
    [InlineData(45, "CREATE MAPPING")]
    [InlineData(46, "ALTER MAPPING")]
    [InlineData(47, "DROP MAPPING")]
    public void A_DDL_trigger_names_the_statement_of_its_bit_before_and_after(int bit, string statement)
    {
        FirebirdTriggerType.Decode(0x4000 | (1L << bit)).Clause.Should().Be("BEFORE " + statement);
        FirebirdTriggerType.Decode(0x4000 | (1L << bit) | 1).Clause.Should().Be("AFTER " + statement);
    }

    [Fact]
    public void A_DDL_trigger_of_several_statements_names_each_and_one_of_all_says_any()
    {
        FirebirdTriggerType.Decode(0x4000 | (1L << 1) | (1L << 3)).Clause.Should().Be("BEFORE CREATE TABLE OR DROP TABLE");

        // What a server keeps for ANY DDL STATEMENT: every bit but the two that mark the kind.
        FirebirdTriggerType.Decode(0x7FFFFFFFFFFFDFFEL).Clause.Should().Be("BEFORE ANY DDL STATEMENT");
        FirebirdTriggerType.Decode(0x7FFFFFFFFFFFDFFFL).Clause.Should().Be("AFTER ANY DDL STATEMENT");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(8197)]
    [InlineData(0x4000)]
    [InlineData(0x6000)]
    public void A_number_no_server_writes_is_unknown_and_not_an_error(long type) =>
        FirebirdTriggerType.Decode(type).Events.Should().Equal(FirebirdTriggerType.Unknown);
}
