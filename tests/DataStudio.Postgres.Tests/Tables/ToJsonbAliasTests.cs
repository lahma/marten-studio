using System.Text.RegularExpressions;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// REVIEW-FK-4 R1 (#181): <c>to_jsonb(s)</c> reads a column the version's view may not have, by name - <c>last_idx_scan</c>, <c>stats_reset</c>,
/// <c>total_vacuum_time</c>. In PostgreSQL a name in <c>to_jsonb(s)</c> binds to a column called <c>s</c> before a relation aliased <c>s</c>, so a CTE column
/// named like the statistics row's alias turns the whole row into a single value and every named read into null, on every version, with no error.
/// </summary>
public sealed partial class ToJsonbAliasTests
{
    public static TheoryData<string> Statements =>
    [
        nameof(HealthTableQueries.TablesSql),
        nameof(HealthTableQueries.IndexesSql),
        nameof(HealthTableQueries.RelationalTablesSql),
        nameof(HealthTableQueries.UndeclaredTablesSql),
        nameof(HealthTableQueries.SoftDeleteSql),
        nameof(HealthTableQueries.AutovacuumScoresSql),
    ];

    private static string Sql(string name) => name switch
    {
        nameof(HealthTableQueries.TablesSql) => HealthTableQueries.TablesSql,
        nameof(HealthTableQueries.IndexesSql) => HealthTableQueries.IndexesSql,
        nameof(HealthTableQueries.RelationalTablesSql) => HealthTableQueries.RelationalTablesSql,
        nameof(HealthTableQueries.UndeclaredTablesSql) => HealthTableQueries.UndeclaredTablesSql,
        nameof(HealthTableQueries.SoftDeleteSql) => HealthTableQueries.SoftDeleteSql,
        nameof(HealthTableQueries.AutovacuumScoresSql) => HealthTableQueries.AutovacuumScoresSql,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    [GeneratedRegex(@"to_jsonb\((\w+)\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ToJsonbArgument();

    /// <summary>The problems with every <c>to_jsonb</c> argument of <paramref name="sql" />: an alias a column also carries, or one no relation binds.</summary>
    internal static IReadOnlyList<string> Problems(string sql)
    {
        List<string> problems = [];

        foreach (string alias in ToJsonbArgument().Matches(sql).Select(static x => x.Groups[1].Value).Distinct(StringComparer.Ordinal))
        {
            string name = Regex.Escape(alias);

            // `expr as s` names a column (a CTE's or the final select's); `... as kc(a, b)` names a relation's columns and is not one.
            if (Regex.IsMatch(sql, @"\bas\s+" + name + @"\b(?!\s*\()", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
            {
                problems.Add("to_jsonb(" + alias + ") reads a column alias: a name in it binds to that column, never to the relation aliased " + alias + ".");
            }

            // A relation alias: `from|join|, [schema.]relation [as] s`, or a subquery's `) [as] s`.
            if (!Regex.IsMatch(sql, @"(?:\b(?:from|join)\s+[\w.]+|,\s*[\w.]+|\))\s+(?:as\s+)?" + name + @"\b(?!\s*\()", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
            {
                problems.Add("to_jsonb(" + alias + ") names no relation alias.");
            }
        }

        return problems;
    }

    [Theory]
    [MemberData(nameof(Statements))]
    public void Every_to_jsonb_argument_is_a_relation_alias_and_never_a_column_alias(string name)
    {
        Problems(Sql(name)).Should().BeEmpty();
    }

    [Fact]
    public void The_index_read_reads_the_statistics_row_through_to_jsonb_of_its_own_alias()
    {
        Regex.Count(HealthTableQueries.IndexesSql, @"to_jsonb\(s\)").Should().BeGreaterThan(0);
        HealthTableQueries.IndexesSql.Should().Contain("pg_stat_user_indexes s on s.indexrelid = i.oid").And.Contain("pg_current_snapshot() as snapshot");
    }

    [Fact]
    public void The_scanner_finds_the_shadowing_it_guards_against()
    {
        // The statement at f2f5c5014: the snapshot's column was called s, beside the statistics row's alias s.
        string shadowed = HealthTableQueries.IndexesSql.Replace("pg_current_snapshot() as snapshot", "pg_current_snapshot() as s", StringComparison.Ordinal);

        Problems(shadowed).Should().ContainSingle().Which.Should().Contain("to_jsonb(s) reads a column alias");
        Problems("select to_jsonb(x) from pg_catalog.pg_class x").Should().BeEmpty();
        Problems("select to_jsonb(y) from pg_catalog.pg_class x").Should().ContainSingle().Which.Should().Contain("names no relation alias");
    }
}
