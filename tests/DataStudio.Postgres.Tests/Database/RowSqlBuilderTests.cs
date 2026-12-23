using System.Globalization;
using System.Text.RegularExpressions;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// The database kit's row statements under a dialect of no engine's (<see cref="RowSqlBuilder{TCell}" />): what the two modules' dialects have no reason to reach. A composite key
/// without row values is compared column by column, and here that predicate is evaluated, with SQL's three-valued logic, against every position of a small table and compared with the
/// order the statement asks for. What each module sends is pinned by its own baseline (<c>RowSqlBaselineTests</c>).
/// </summary>
public partial class RowSqlBuilderTests
{
    private static readonly string[] Three = ["a", "b", "c"];

    private static readonly RowSqlBuilder<string> Expanded = new(new FakeDialect(rowValues: false));

    [Fact]
    public void A_key_of_two_is_led_by_a_bound_on_its_first_column()
    {
        Where(Expanded.BuildList(Spec(["a", "b"], cursor: new TableRowCursor(null, false, null, ["1", "2"]))))
            .Should().Be("""t."a" >= @k1 and (t."a" > @k1 or (t."a" = @k1 and t."b" > @k2))""");

        Where(Expanded.BuildList(Spec(["a", "b"], descending: true, cursor: new TableRowCursor(null, true, null, ["1", "2"]))))
            .Should().Be("""t."a" <= @k1 and (t."a" < @k1 or (t."a" = @k1 and t."b" < @k2))""");
    }

    [Fact]
    public void A_key_of_three_after_a_sort_column_stays_ascending()
    {
        const string past = """t."a" >= @k1 and (t."a" > @k1 or (t."a" = @k1 and t."b" > @k2) or (t."a" = @k1 and t."b" = @k2 and t."c" > @k3))""";

        Where(Expanded.BuildList(Spec(Three, sort: "s", descending: true, cursor: new TableRowCursor("s", true, "1", ["1", "2", "3"]))))
            .Should().Be("""(t."s" < @s or t."s" is null or (t."s" = @s and """ + past + "))");

        Where(Expanded.BuildList(Spec(Three, sort: "s", cursor: new TableRowCursor("s", false, null, ["1", "2", "3"]))))
            .Should().Be("""(t."s" is null and """ + past + ")");
    }

    [Fact]
    public void An_engine_with_row_values_compares_the_key_as_one_and_a_single_column_needs_neither()
    {
        var rows = new RowSqlBuilder<string>(new FakeDialect(rowValues: true));

        Where(rows.BuildList(Spec(Three, cursor: new TableRowCursor(null, false, null, ["1", "2", "3"]))))
            .Should().Be("""(t."a", t."b", t."c") > (@k1, @k2, @k3)""");

        Where(Expanded.BuildList(Spec(["a"], cursor: new TableRowCursor(null, false, null, ["1"]))))
            .Should().Be("""t."a" > @k1""");
    }

    [Theory]
    [InlineData(2, null, false)]
    [InlineData(2, null, true)]
    [InlineData(2, "s", false)]
    [InlineData(2, "s", true)]
    [InlineData(3, null, false)]
    [InlineData(3, null, true)]
    [InlineData(3, "s", false)]
    [InlineData(3, "s", true)]
    public void From_every_position_the_expanded_predicate_keeps_exactly_the_rows_after_it(int width, string? sort, bool descending)
    {
        string[] key = Three[..width];
        List<Dictionary<string, int?>> table = Table(key);
        List<Dictionary<string, int?>> ordered = Order(table, key, sort, descending);

        for (int position = 0; position < ordered.Count; position++)
        {
            Dictionary<string, int?> row = ordered[position];
            var cursor = new TableRowCursor(
                sort,
                descending,
                sort is null ? null : row[sort]?.ToString(CultureInfo.InvariantCulture),
                [.. key.Select(column => row[column]!.Value.ToString(CultureInfo.InvariantCulture))]);

            RowSqlStatement<string> statement = Expanded.BuildList(Spec(key, sort, descending, cursor));
            var parameters = statement.Parameters.Where(static x => x.Kind == RowSqlParameterKind.Key).ToDictionary(static x => "@" + x.Name, static x => (int) x.Value);
            string predicate = Where(statement);

            IEnumerable<Dictionary<string, int?>> kept = ordered.Where(candidate => new Predicate(predicate, candidate, parameters).Holds());

            kept.Should().Equal(ordered.Skip(position + 1), "from position " + position.ToString(CultureInfo.InvariantCulture) + " with " + predicate);
        }
    }

    [Fact]
    public void The_order_the_table_is_compared_with_is_the_one_the_statement_asks_for()
    {
        Expanded.BuildList(Spec(Three, sort: "s", descending: true)).Sql.Should().Contain("""order by t."s" desc nulls last, t."a", t."b", t."c" """.TrimEnd());
        Expanded.BuildList(Spec(Three, sort: "s")).Sql.Should().Contain("""order by t."s" asc nulls last, t."a", t."b", t."c" """.TrimEnd());
        Expanded.BuildList(Spec(Three, descending: true)).Sql.Should().Contain("""order by t."a" desc, t."b" desc, t."c" desc""");

        // The table has a NULL sort value, ties in the sort and every key once, so a walk over it meets every branch.
        List<Dictionary<string, int?>> table = Table(Three);
        table.Should().HaveCount(27);
        table.Count(static x => x["s"] is null).Should().BeGreaterThan(1);
        table.Count(static x => x["s"] == 1).Should().BeGreaterThan(1);
        table.GroupBy(static x => (x["s"], x["a"], x["b"])).Should().Contain(static x => x.Count() > 1, "rows that tie on the sort and on the first two columns differ in the last");
    }

    [Fact]
    public void Every_value_a_statement_compares_with_a_column_is_written_as_the_dialect_compares_it()
    {
        var cast = new RowSqlBuilder<string>(new CastingDialect());

        Where(cast.BuildList(Spec(["a", "b"], sort: "s", cursor: new TableRowCursor("s", false, "1", ["1", "2"]), filter: [new("f", RowFilterOperator.LessThan, "5", 0, 0)])))
            .Should().Be("""t."f" < as(T.f, @f1)""" + "\n" + """  and (t."s" > as(T.s, @s) or t."s" is null or (t."s" = as(T.s, @s) and t."a" >= as(T.a, @k1) and (t."a" > as(T.a, @k1) or (t."a" = as(T.a, @k1) and t."b" > as(T.b, @k2)))))""");

        cast.BuildRow("x", "T", [], ["a", "b"], ["1", "2"], null, TableRowCaps.Detail).Sql.Should().Contain("""where t."a" = as(T.a, @k1)""" + "\n" + """  and t."b" = as(T.b, @k2)""");
        cast.BuildExists("x", "P", ["a"], ["1"]).Sql.Should().Contain("""p."a" = as(P.a, @v1)""");
        cast.BuildInboundCount("x", "C", ["a"], ["1"], 5).Sql.Should().Contain("""c."a" = as(C.a, @v1)""");
        cast.BuildCount("x", "T", [new("f", RowFilterOperator.Equal, "5", 0, 0)], 5).Sql.Should().Contain("""t."f" = as(T.f, @f1)""");
        cast.BuildRow("x", "T", [], [], [], "9", TableRowCaps.Detail).Sql.Should().Contain("where t.loc = locator(T, @c)\n");

        // What is searched for is text, compared with no column.
        cast.BuildCount("x", "T", [new("f", RowFilterOperator.Contains, "5", 0, 0)], 5).Sql.Should().Contain("""holds(t."f", @f1)""");
    }

    private static TableRowListSpec Spec(
        IReadOnlyList<string> key,
        string? sort = null,
        bool descending = false,
        TableRowCursor? cursor = null,
        IReadOnlyList<RowFilterTerm>? filter = null) => new()
    {
        Schema = "x",
        Name = "T",
        Columns = [],
        Paging = TableRowPagingMode.Key,
        KeyColumns = key,
        SortColumn = sort,
        Descending = descending,
        Cursor = cursor,
        PageSize = 5,
        Filter = filter ?? [],
    };

    /// <summary>The text of a statement's <c>where</c>, up to the order.</summary>
    private static string Where(RowSqlStatement<string> statement)
    {
        int start = statement.Sql.IndexOf("\nwhere ", StringComparison.Ordinal) + "\nwhere ".Length;
        int end = statement.Sql.IndexOf("\norder by ", StringComparison.Ordinal);

        return statement.Sql[start..end];
    }

    /// <summary>Every key of three values a column, each with a sort value that is 1, 2 or NULL: neighbours in the last key column share one, so a tie is broken by every column.</summary>
    private static List<Dictionary<string, int?>> Table(IReadOnlyList<string> key)
    {
        List<Dictionary<string, int?>> rows = [new(StringComparer.Ordinal)];

        foreach (string column in key)
        {
            rows = [.. rows.SelectMany(row => Enumerable.Range(1, 3).Select(value => new Dictionary<string, int?>(row, StringComparer.Ordinal) { [column] = value }))];
        }

        for (int i = 0; i < rows.Count; i++)
        {
            int spread = (i / 2) % 3;
            rows[i]["s"] = spread == 0 ? null : spread;
        }

        return rows;
    }

    /// <summary>The table as <c>s asc|desc nulls last, key</c>, or as the key alone in the asked direction.</summary>
    private static List<Dictionary<string, int?>> Order(List<Dictionary<string, int?>> table, IReadOnlyList<string> key, string? sort, bool descending)
    {
        List<Dictionary<string, int?>> ordered = [.. table];

        ordered.Sort((left, right) =>
        {
            if (sort is not null)
            {
                int bySort = (left[sort], right[sort]) switch
                {
                    (null, null) => 0,
                    (null, _) => 1,
                    (_, null) => -1,
                    ({ } l, { } r) => descending ? r.CompareTo(l) : l.CompareTo(r),
                };

                if (bySort != 0)
                {
                    return bySort;
                }
            }

            foreach (string column in key)
            {
                int byKey = left[column]!.Value.CompareTo(right[column]!.Value);

                if (byKey != 0)
                {
                    return sort is null && descending ? -byKey : byKey;
                }
            }

            return 0;
        });

        return ordered;
    }

    /// <summary>
    /// A <c>where</c> evaluated over one row as SQL evaluates it: <c>and</c> binds tighter than <c>or</c>, a comparison with NULL is unknown, and only a true row is kept. It reads
    /// what the builder writes for a keyset and refuses anything else.
    /// </summary>
    private sealed partial class Predicate(string text, Dictionary<string, int?> row, Dictionary<string, int> parameters)
    {
        private readonly string[] tokens = [.. Token().Matches(text).Select(static x => x.Value)];
        private int next;

        [GeneratedRegex("""t\."[^"]+"|@\w+|<=|>=|<>|[()=<>]|\w+|\S""", RegexOptions.CultureInvariant)]
        private static partial Regex Token();

        public bool Holds()
        {
            bool? value = Or();
            next.Should().Be(tokens.Length, "every token of " + text + " is read");

            return value == true;
        }

        private bool? Or()
        {
            bool? value = And();

            while (Take("or"))
            {
                value |= And();
            }

            return value;
        }

        private bool? And()
        {
            bool? value = Term();

            while (Take("and"))
            {
                value &= Term();
            }

            return value;
        }

        private bool? Term()
        {
            if (Take("("))
            {
                bool? inner = Or();
                Take(")").Should().BeTrue("a bracket of " + text + " closes");
                return inner;
            }

            int? left = Operand();

            if (Take("is"))
            {
                bool not = Take("not");
                Take("null").Should().BeTrue();
                return (left is null) != not;
            }

            string comparison = tokens[next++];
            int? right = Operand();

            if (left is null || right is null)
            {
                return null;
            }

            return comparison switch
            {
                "=" => left == right,
                "<" => left < right,
                ">" => left > right,
                "<=" => left <= right,
                ">=" => left >= right,
                _ => throw new InvalidOperationException(comparison + " is not a comparison of a keyset: " + text),
            };
        }

        private int? Operand()
        {
            string token = tokens[next++];

            return token.StartsWith('@')
                ? parameters[token]
                : row[token.StartsWith("t.\"", StringComparison.Ordinal) ? token[3..^1] : throw new InvalidOperationException(token + " is no operand: " + text)];
        }

        private bool Take(string token)
        {
            if (next < tokens.Length && string.Equals(tokens[next], token, StringComparison.Ordinal))
            {
                next++;
                return true;
            }

            return false;
        }
    }

    /// <summary>An engine of no one's: quoted names, keys that are integers, and words that name nothing.</summary>
    private class FakeDialect(bool rowValues) : RowSqlDialect<string>
    {
        public override string LocatorName => "locator";

        public override string LocatorExpression => Alias + ".loc";

        public override string LocatorSelect => Alias + ".loc";

        public override bool OpensRowsByLocator => false;

        public override bool HasRowValues => rowValues;

        public override string OneRowEnd => "one";

        public override string Quote(string name) => "\"" + name + "\"";

        public override string KeyText(string expression) => expression;

        public override string Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps) => column.Name;

        public override string WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap) => column.Name;

        public override object BindKey(string value) => int.Parse(value, CultureInfo.InvariantCulture);

        public override object BindFilter(string value, bool quoted) => value;

        public override string Contains(string column, string parameter) => "holds(" + column + ", " + parameter + ")";

        public override string PageEnd(RowSqlParameters parameters, long rows, int? offset) => "page " + parameters.Add("limit", RowSqlParameterKind.BigCount, rows);

        public override string BoundedEnd(string parameter) => "page " + parameter;
    }

    /// <summary>An engine that must say what type a value is compared as, written here as <c>as(relation.column, @p)</c>.</summary>
    private sealed class CastingDialect() : FakeDialect(rowValues: false)
    {
        public override string Compared(RowSqlRelation relation, string column, string parameter) => "as(" + relation.Name + "." + column + ", " + parameter + ")";

        public override string ComparedLocator(RowSqlRelation relation, string parameter) => "locator(" + relation.Name + ", " + parameter + ")";
    }
}
