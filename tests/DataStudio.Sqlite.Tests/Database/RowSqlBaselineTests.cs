using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Sqlite.Internal.Sql;

using Microsoft.Data.Sqlite;
using SqliteRowStatement = DataStudio.Database.Internal.Sql.RowSqlStatement<DataStudio.Sqlite.Internal.Sql.SqliteCellLayout>;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// Every row statement the SQLite module sends, over a matrix that reaches each branch of its builder, in one baseline: the text, each parameter as the command carries it (name,
/// type, value), where the columns are, and what each refused spec says. Taken before the builder's skeleton moved into the database kit, so that the move is read as "nothing changed".
/// </summary>
public class RowSqlBaselineTests
{
    private static readonly string[] QuartzKey = ["sched_name", "trigger_name", "trigger_group"];

    private static readonly string[] Types =
    [
        "", "INTEGER", "int", "TEXT", "VARCHAR(10)", "CLOB", "BLOB", "REAL", "DOUBLE", "FLOAT", "NUMERIC", "DECIMAL(10,2)", "BOOLEAN", "DATE", "DATETIME", "TIMESTAMP", "JSON", "jsonb",
        "anything",
    ];

    [Fact]
    public void The_row_statements_SQLite_sends_are_pinned()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        string text;

        try
        {
            var all = new StringBuilder();
            Walks(all);
            Cursors(all);
            Sorts(all);
            Filters(all);
            Cells(all);
            Names(all);
            Rows(all);
            KeyReads(all);
            References(all);
            Counts(all);
            Probes(all);
            Refusals(all);
            text = all.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        Baseline.Verify("Verify/RowSql_DataStudioSqlite.txt", text);
    }

    private static TableRowColumnRead Column(string name, string type = "TEXT") => new(name, type);

    private static TableRowListSpec Spec(
        TableRowPagingMode paging = TableRowPagingMode.Key,
        IReadOnlyList<string>? key = null,
        bool locator = false,
        string? sort = null,
        bool descending = false,
        TableRowCursor? cursor = null,
        int offset = 0,
        int pageSize = 5,
        IReadOnlyList<RowFilterTerm>? filter = null,
        IReadOnlyList<string>? tieBreak = null,
        IReadOnlyList<TableRowColumnRead>? columns = null,
        TableRowCaps? caps = null,
        string schema = "main",
        string name = "qrtz_triggers") => new()
    {
        Schema = schema,
        Name = name,
        Columns = columns ?? [Column("a")],
        Paging = paging,
        KeyColumns = key ?? [],
        SelectLocator = locator,
        SortColumn = sort,
        Descending = descending,
        Cursor = cursor,
        Offset = offset,
        PageSize = pageSize,
        Filter = filter ?? [],
        TieBreakColumns = tieBreak ?? [],
        Caps = caps ?? TableRowCaps.List,
    };

    private static RowFilterTerm Term(string column, RowFilterOperator op, string? value = null, bool quoted = false) =>
        new(column, op, value, 0, 0) { ValueQuoted = quoted };

    /// <summary>Every paging mode, key shape, locator switch, sort, direction and kind of cursor.</summary>
    private static void Walks(StringBuilder all)
    {
        IReadOnlyList<string>[] keys = [[], ["id"], ["Sched Name", "trigger_name"], QuartzKey];
        string[] encoded = ["i:1", "t:two", "r:1.5"];

        foreach (TableRowPagingMode paging in new[] { TableRowPagingMode.Offset, TableRowPagingMode.Key, TableRowPagingMode.Locator })
        {
            foreach (IReadOnlyList<string> key in keys)
            {
                foreach (bool locator in new[] { false, true })
                {
                    foreach (string? sort in new[] { null, "next_fire_time" })
                    {
                        foreach (bool descending in new[] { false, true })
                        {
                            foreach (string kind in new[] { "none", "value", "null" })
                            {
                                bool byLocator = paging == TableRowPagingMode.Locator;
                                IReadOnlyList<string> values = byLocator ? ["i:17"] : [.. encoded.Take(key.Count)];
                                TableRowCursor? cursor = kind == "none" ? null : new TableRowCursor(sort, descending, kind == "value" ? "i:17" : null, values, byLocator);

                                string label = "walk paging=" + paging + " key=" + string.Join("|", key) + " locator=" + locator + " sort=" + sort + " descending=" + descending
                                    + " cursor=" + kind;

                                List(all, label, () => Spec(paging, key, locator, sort, descending, cursor, offset: paging == TableRowPagingMode.Offset ? 40 : 0));
                            }
                        }
                    }
                }
            }
        }
    }

    private static void Cursors(StringBuilder all)
    {
        List(all, "cursor another sort", () => Spec(key: QuartzKey, sort: "next_fire_time", cursor: new TableRowCursor("calendar_name", false, "t:x", ["t:s", "t:t", "t:g"])));
        List(all, "cursor another direction", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, true, null, ["t:s", "t:t", "t:g"])));
        List(all, "cursor short key", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, false, null, ["t:s"])));
        List(all, "cursor long key", () => Spec(key: ["id"], cursor: new TableRowCursor(null, false, null, ["i:1", "i:2"])));
        List(all, "cursor locator on a key walk", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, false, null, ["i:1"], IsLocator: true)));
        List(all, "cursor key on a locator walk", () => Spec(TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["i:1"])));
        List(all, "cursor locator with two values", () => Spec(TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["i:1", "i:2"], IsLocator: true)));
        List(all, "cursor sort value with no sort", () => Spec(key: ["id"], cursor: new TableRowCursor(null, false, "t:ignored", ["i:1"])));
        List(all, "cursor every class", () => Spec(key: ["a", "b", "c"], sort: "s", cursor: new TableRowCursor("s", false, "b:0AFF", ["n:", "r:2.5", "t:"])));
        List(all, "cursor key that is not one", () => Spec(key: ["id"], cursor: new TableRowCursor(null, false, null, ["junk"])));
        List(all, "cursor sort value that is not one", () => Spec(key: ["id"], sort: "s", cursor: new TableRowCursor("s", false, "junk", ["i:1"])));
        List(all, "cursor sort column is a key column", () => Spec(key: ["a", "b"], sort: "b", cursor: new TableRowCursor("b", false, "i:2", ["i:1", "i:2"])));
    }

    private static void Sorts(StringBuilder all)
    {
        foreach (bool descending in new[] { false, true })
        {
            foreach (string? sort in new[] { null, "a", "z" })
            {
                string label = "view sort=" + sort + " descending=" + descending;

                List(all, label + " no tie-break", () => Spec(TableRowPagingMode.Offset, sort: sort, descending: descending));
                List(all, label + " tie-break a b", () => Spec(TableRowPagingMode.Offset, sort: sort, descending: descending, tieBreak: ["a", "b"]));
                List(all, label + " tie-break only the sort", () => Spec(TableRowPagingMode.Offset, sort: sort, descending: descending, tieBreak: ["a"]));
            }
        }

        List(all, "tie-break beside a key: the key orders", () => Spec(TableRowPagingMode.Offset, key: ["id"], sort: "z", tieBreak: ["a", "b"]));
        List(all, "tie-break beside a locator: the locator orders", () => Spec(TableRowPagingMode.Offset, locator: true, sort: "z", tieBreak: ["a", "b"]));
        List(all, "offset zero", () => Spec(TableRowPagingMode.Offset, key: ["id"]));
        List(all, "offset max, page of one", () => Spec(TableRowPagingMode.Offset, key: ["id"], offset: DatabaseBrowserLimits.MaxOffset, pageSize: 1));
        List(all, "page of the largest int", () => Spec(key: ["id"], pageSize: int.MaxValue));
        List(all, "an unknown paging mode with a key", () => Spec((TableRowPagingMode) 99, key: ["id"]));
        List(all, "an unknown paging mode with nothing to order by", () => Spec((TableRowPagingMode) 99));
    }

    private static void Filters(StringBuilder all)
    {
        RowFilterOperator[] operators = Enum.GetValues<RowFilterOperator>();

        foreach (RowFilterOperator op in operators)
        {
            foreach ((string? value, bool quoted) in new (string?, bool)[]
            {
                ("5", false), ("5", true), ("007", false), ("1.5", false), ("1e3", false), ("x'0AFF'", false), ("x'0AFF'", true), ("o'brien", false), (string.Empty, true), (null, false),
            })
            {
                string label = "filter " + op + " value=" + (value ?? "(null)") + " quoted=" + quoted;

                List(all, label, () => Spec(TableRowPagingMode.Offset, filter: [Term("Weird Col", op, value, quoted)]));
            }
        }

        RowFilterTerm[] every = [.. operators.Select((op, i) => Term("c" + i.ToString(CultureInfo.InvariantCulture), op, "v" + i.ToString(CultureInfo.InvariantCulture)))];

        List(all, "filter every operator at once, with a cursor", () => Spec(key: QuartzKey, sort: "next_fire_time", cursor: new TableRowCursor("next_fire_time", false, "i:1", ["t:s", "t:t", "t:g"]), filter: every));
        List(all, "filter an unknown operator", () => Spec(filter: [Term("a", (RowFilterOperator) 99, "1")]));
    }

    private static void Cells(StringBuilder all)
    {
        TableRowColumnRead[] columns = [.. Types.Select((type, i) => Column("c" + i.ToString(CultureInfo.InvariantCulture), type))];
        TableRowCaps custom = new(10, 20, 30);

        List(all, "cells every type, list caps", () => Spec(TableRowPagingMode.Offset, columns: columns));
        List(all, "cells every type, detail caps", () => Spec(TableRowPagingMode.Offset, columns: columns, caps: TableRowCaps.Detail));
        List(all, "cells json first, custom caps", () => Spec(key: ["id"], columns: [Column("j1", "JSON"), Column("t"), Column("j2", "JSON")], caps: custom));
        List(all, "cells none", () => Spec(key: ["id"], columns: []));
        List(all, "cells none and no key, offset", () => Spec(TableRowPagingMode.Offset, columns: []));
        List(all, "cells caps at the largest int", () => Spec(TableRowPagingMode.Offset, columns: [Column("t"), Column("j", "JSON")], caps: new TableRowCaps(int.MaxValue, int.MaxValue, int.MaxValue)));

        foreach (string type in Types)
        {
            TableRowColumnRead column = Column("Body", type);

            Statement(all, "cell by key, " + type, () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", column, ["id"], ["i:1"], null, 100));
            Statement(all, "cell by locator, " + type, () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", column, [], [], "i:5", 100));
        }

        Statement(all, "cell by a composite key", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", Column("v"), QuartzKey, ["t:a", "i:2", "n:"], null, 1));
        Statement(all, "cell at the largest cap", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", Column("v"), ["id"], ["i:1"], null, int.MaxValue));
    }

    private static void Names(StringBuilder all)
    {
        List(all, "names with spaces and capitals", () => Spec(
            schema: "My Schema",
            name: "Order Items",
            key: ["Order Id", "LINE"],
            sort: "Weird Col",
            columns: [Column("Weird Col"), Column("select", "JSON"), Column("Ünï ñ", "BLOB")],
            cursor: new TableRowCursor("Weird Col", false, "t:x", ["i:1", "i:2"]),
            filter: [Term("From Where", RowFilterOperator.Contains, "x")]));

        foreach (string bad in new[] { "a\"b", "a\0b", "a\nb", "", " " })
        {
            string shown = Escape(bad);

            List(all, "bad schema '" + shown + "'", () => Spec(schema: bad, key: ["id"]));
            List(all, "bad relation '" + shown + "'", () => Spec(name: bad, key: ["id"]));
            List(all, "bad column '" + shown + "'", () => Spec(columns: [Column(bad)], key: ["id"]));
            List(all, "bad key column '" + shown + "'", () => Spec(key: [bad]));
            List(all, "bad sort column '" + shown + "'", () => Spec(key: ["id"], sort: bad));
            List(all, "bad filter column '" + shown + "'", () => Spec(key: ["id"], filter: [Term(bad, RowFilterOperator.IsNull)]));
            Statement(all, "row bad relation '" + shown + "'", () => SqliteRowQueryBuilder.Builder.BuildRow("main", bad, [], ["id"], ["i:1"], null, TableRowCaps.Detail));
            Statement(all, "exists bad column '" + shown + "'", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "t1", [bad], ["i:1"]));
            Statement(all, "count bad relation '" + shown + "'", () => SqliteRowQueryBuilder.Builder.BuildCount("main", bad, [], 1));
            Statement(all, "probe bad relation '" + shown + "'", () => SqliteRowQueryBuilder.BuildProbe("main", bad, 1));
        }
    }

    private static void Rows(StringBuilder all)
    {
        TableRowColumnRead[] columns = [.. Types.Select((type, i) => Column("c" + i.ToString(CultureInfo.InvariantCulture), type))];

        Statement(all, "row by one key, detail caps", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", columns, ["id"], ["i:1"], null, TableRowCaps.Detail));
        Statement(all, "row by two keys, list caps", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], ["x", "Y y"], ["i:1", "t:2"], null, TableRowCaps.List));
        Statement(all, "row by three keys", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a", "JSON")], QuartzKey, ["t:a", "r:2.5", "b:00"], null, TableRowCaps.Detail));
        Statement(all, "row by a key, a locator ignored", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], ["id"], ["i:1"], "i:5", TableRowCaps.Detail));
        Statement(all, "row by locator", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a"), Column("b", "BLOB")], [], [], "i:5", TableRowCaps.Detail));
        Statement(all, "row with no columns", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [], ["id"], ["i:1"], null, TableRowCaps.Detail));
        Statement(all, "row with no key and no locator", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], [], [], null, TableRowCaps.Detail));
        Statement(all, "row with a value short", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], ["x", "y"], ["i:1"], null, TableRowCaps.Detail));
        Statement(all, "row by a key that is not one", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], ["id"], ["junk"], null, TableRowCaps.Detail));
        Statement(all, "row by a locator that is not one", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [Column("a")], [], [], "junk", TableRowCaps.Detail));
        Statement(all, "row with null columns", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", null!, ["id"], ["i:1"], null, TableRowCaps.Detail));
        Statement(all, "row with null caps", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [], ["id"], ["i:1"], null, null!));
        Statement(all, "row with null key columns", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [], null!, ["i:1"], null, TableRowCaps.Detail));
        Statement(all, "row with null key values", () => SqliteRowQueryBuilder.Builder.BuildRow("main", "t1", [], ["id"], null!, null, TableRowCaps.Detail));
        Statement(all, "cell with no key and no locator", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", Column("a"), [], [], null, 10));
        Statement(all, "cell with a value short", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", Column("a"), ["x", "y"], ["i:1"], null, 10));
        Statement(all, "cell with a cap of zero", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", Column("a"), ["id"], ["i:1"], null, 0));
        Statement(all, "cell with a null column", () => SqliteRowQueryBuilder.Builder.BuildCell("main", "t1", null!, ["id"], ["i:1"], null, 10));
    }

    private static void KeyReads(StringBuilder all)
    {
        Statement(all, "key read one key", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["id"], ["i:1"], ["a", "B b"]));
        Statement(all, "key read two keys, nothing wanted", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["x", "y"], ["i:1", "i:2"], []));
        Statement(all, "key read three keys", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", QuartzKey, ["t:a", "t:b", "t:c"], ["a"]));
        Statement(all, "key read by locator", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", [], [], ["a"], "i:5"));
        Statement(all, "key read by locator, nothing wanted", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", [], [], [], "i:5"));
        Statement(all, "key read by a key, a locator ignored", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["id"], ["i:1"], [], "i:5"));
        Statement(all, "key read with no key and no locator", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", [], [], ["a"]));
        Statement(all, "key read with a value short", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["x", "y"], ["i:1"], ["a"]));
        Statement(all, "key read with null wanted", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["id"], ["i:1"], null!));
        Statement(all, "key read with null key columns", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", null!, ["i:1"], []));
        Statement(all, "key read with null key values", () => SqliteRowQueryBuilder.Builder.BuildKeyRead("main", "t1", ["id"], null!, []));
    }

    private static void References(StringBuilder all)
    {
        (string[] Columns, string[] Values)[] shapes = [(["id"], ["i:1"]), (["x", "Y y"], ["i:1", "t:2"]), (QuartzKey, ["t:a", "r:1.5", "n:"])];

        foreach ((string[] columns, string[] values) in shapes)
        {
            string label = " over " + columns.Length.ToString(CultureInfo.InvariantCulture);

            Statement(all, "exists" + label, () => SqliteRowQueryBuilder.Builder.BuildExists("Legacy", "Customer Credit", columns, values));
            Statement(all, "inbound count" + label, () => SqliteRowQueryBuilder.Builder.BuildInboundCount("Legacy", "Customer Credit", columns, values, DatabaseBrowserLimits.InboundCap));
        }

        Statement(all, "exists with no column", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "t1", [], []));
        Statement(all, "exists with a value short", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "t1", ["x", "y"], ["i:1"]));
        Statement(all, "exists with null columns", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "t1", null!, ["i:1"]));
        Statement(all, "exists with null values", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "t1", ["id"], null!));
        Statement(all, "exists with a bad relation and no column", () => SqliteRowQueryBuilder.Builder.BuildExists("main", "a\"b", [], []));
        Statement(all, "inbound count with no column", () => SqliteRowQueryBuilder.Builder.BuildInboundCount("main", "t1", [], [], DatabaseBrowserLimits.InboundCap));
        Statement(all, "inbound count with a bad relation and no column", () => SqliteRowQueryBuilder.Builder.BuildInboundCount("main", "a\"b", [], [], DatabaseBrowserLimits.InboundCap));
    }

    private static void Counts(StringBuilder all)
    {
        Statement(all, "count the relation", () => SqliteRowQueryBuilder.Builder.BuildCount("main", "Big Table", [], 1000));
        Statement(all, "count filtered", () => SqliteRowQueryBuilder.Builder.BuildCount("main", "Big Table", [Term("a", RowFilterOperator.Equal, "1"), Term("b", RowFilterOperator.IsNull), Term("c", RowFilterOperator.Contains, "x")], 1000));
        Statement(all, "count filtered, cap past an int", () => SqliteRowQueryBuilder.Builder.BuildCount("main", "t1", [Term("a", RowFilterOperator.Equal, "1")], 5_000_000_000L));
        Statement(all, "count filtered, cap of zero", () => SqliteRowQueryBuilder.Builder.BuildCount("main", "t1", [Term("a", RowFilterOperator.Equal, "1")], 0));
        Statement(all, "count with a null filter", () => SqliteRowQueryBuilder.Builder.BuildCount("main", "t1", null!, 1));
    }

    private static void Probes(StringBuilder all)
    {
        foreach (long threshold in new[] { -1L, 0L, 100_000L, 5_000_000_000L })
        {
            Statement(all, "probe " + threshold.ToString(CultureInfo.InvariantCulture), () => SqliteRowQueryBuilder.BuildProbe("main", "Big Table", threshold));
        }
    }

    private static void Refusals(StringBuilder all)
    {
        List(all, "refused: a null spec", () => null!);
        List(all, "refused: a page of none", () => Spec(pageSize: 0));
        List(all, "refused: a negative offset", () => Spec(offset: -1));
        List(all, "refused: an offset past the cap", () => Spec(offset: DatabaseBrowserLimits.MaxOffset + 1));
        List(all, "refused: keyset with no key", () => Spec());
        List(all, "refused: locator paging that does not read the locator", () => Spec(TableRowPagingMode.Locator));
        List(all, "refused: a cursor for an offset page", () => Spec(TableRowPagingMode.Offset, cursor: new TableRowCursor(null, false, null, ["i:1"])));
    }

    private static void List(StringBuilder all, string label, Func<TableRowListSpec> spec) => Statement(all, label, () => SqliteRowQueryBuilder.Builder.BuildList(spec()));

    private static void Statement(StringBuilder all, string label, Func<SqliteRowStatement> build)
    {
        all.Append("== ").Append(label).Append('\n');

        SqliteRowStatement statement;

        try
        {
            statement = build();
        }
        catch (Exception exception)
        {
            all.Append("throws ").Append(exception.GetType().Name);

            if (exception is ArgumentException argument)
            {
                all.Append(" (").Append(argument.ParamName).Append(')');
            }

            all.Append(": ").Append(Escape(exception.Message)).Append("\n\n");
            return;
        }

        all.Append(statement.Sql).Append("\n--\n");

        using SqliteConnection connection = new();
        using SqliteCommand command = statement.CreateCommand(connection);
        command.CommandText.Should().Be(statement.Sql);

        foreach (SqliteParameter parameter in command.Parameters)
        {
            all.Append(parameter.ParameterName).Append(' ').Append(parameter.SqliteType).Append(' ').Append(Value(parameter.Value)).Append('\n');
        }

        all.Append("names: ").Append(string.Join(", ", statement.ParameterNames)).Append('\n');
        all.Append("bound: ").Append(string.Join(", ", statement.BoundText.Select(static x => x is null ? "(null)" : "'" + Escape(x) + "'"))).Append('\n');

        var layout = statement.Layout;

        all.Append("layout: keys=[").Append(string.Join(", ", layout.KeyColumns)).Append("] at=[").Append(Ordinals(layout.KeyOrdinals))
            .Append("] sort=").Append(layout.SortOrdinal).Append(" locator=").Append(layout.LocatorOrdinal)
            .Append(" values=[").Append(Ordinals(layout.ValueOrdinals)).Append("]\n");

        foreach (var cell in layout.Cells)
        {
            all.Append("cell ").Append(cell.Column).Append(" '").Append(cell.Type).Append("' type=").Append(cell.TypeOrdinal)
                .Append(" value=").Append(cell.ValueOrdinal).Append(" length=").Append(cell.LengthOrdinal).Append(" real=").Append(cell.RealOrdinal).Append('\n');
        }

        all.Append('\n');
    }

    private static string Ordinals(IReadOnlyList<int> ordinals) => string.Join(", ", ordinals.Select(static x => x.ToString(CultureInfo.InvariantCulture)));

    private static string Value(object? value) => value switch
    {
        null => "(null)",
        byte[] bytes => "Byte[] " + Convert.ToHexString(bytes),
        _ => value.GetType().Name + " '" + Escape(Convert.ToString(value, CultureInfo.InvariantCulture)!) + "'",
    };

    /// <summary>One line of the baseline: an exception's message carries the platform's own line ending, which is read as one.</summary>
    private static string Escape(string text) => text.ReplaceLineEndings("\n").Replace("\0", "\\0", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
