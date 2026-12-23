using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Postgres.Internal.Sql;

using Npgsql;
using TableRowStatement = DataStudio.Database.Internal.Sql.RowSqlStatement<DataStudio.Postgres.Internal.Sql.TableRowCellLayout>;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// Every row statement the Postgres module sends, over a matrix that reaches each branch of its builder, in one baseline: the text, each parameter as the command carries it (name, wire
/// type, value), where the columns are, and what each refused spec says. Taken before the builder's skeleton moved into the database kit, so that the move is read as "nothing changed".
/// </summary>
public class RowSqlBaselineTests
{
    private static readonly string[] QuartzKey = ["sched_name", "trigger_name", "trigger_group"];

    private static readonly string[] Types =
    [
        "smallint", "integer", "bigint", "real", "double precision", "boolean", "uuid", "oid", "timestamp without time zone", "timestamp with time zone",
        "timestamp(3) without time zone", "date", "time without time zone", "time with time zone", "interval", "interval day to second", "numeric", "numeric(10,2)", "money",
        "bytea", "json", "jsonb", "text", "TEXT", "character varying(20)", "mood", "integer[]", "text[]", "numeric(10,2)[]", "tsvector", "",
    ];

    [Fact]
    public void The_row_statements_Postgres_sends_are_pinned()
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
            Refusals(all);
            text = all.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        Baseline.Verify("Verify/RowSql_DataStudioPostgres.txt", text);
    }

    private static TableRowColumnRead Column(string name, string type = "text") => new(name, type);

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
        string schema = "quartz",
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
                                IReadOnlyList<string> values = byLocator ? ["(3,17)"] : [.. key.Select(static (_, i) => "v" + (i + 1).ToString(CultureInfo.InvariantCulture))];
                                TableRowCursor? cursor = kind == "none" ? null : new TableRowCursor(sort, descending, kind == "value" ? "17" : null, values, byLocator);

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
        List(all, "cursor another sort", () => Spec(key: QuartzKey, sort: "next_fire_time", cursor: new TableRowCursor("calendar_name", false, "x", ["s", "t", "g"])));
        List(all, "cursor another direction", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, true, null, ["s", "t", "g"])));
        List(all, "cursor short key", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, false, null, ["s"])));
        List(all, "cursor long key", () => Spec(key: ["id"], cursor: new TableRowCursor(null, false, null, ["1", "2"])));
        List(all, "cursor locator on a key walk", () => Spec(key: QuartzKey, cursor: new TableRowCursor(null, false, null, ["(0,1)"], IsLocator: true)));
        List(all, "cursor key on a locator walk", () => Spec(TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["1"])));
        List(all, "cursor locator with two values", () => Spec(TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["(0,1)", "(0,2)"], IsLocator: true)));
        List(all, "cursor sort value with no sort", () => Spec(key: ["id"], cursor: new TableRowCursor(null, false, "ignored", ["1"])));
        List(all, "cursor empty strings", () => Spec(key: ["id"], sort: "s", cursor: new TableRowCursor("s", false, string.Empty, [string.Empty])));
        List(all, "cursor sort column is a key column", () => Spec(key: ["a", "b"], sort: "b", cursor: new TableRowCursor("b", false, "2", ["1", "2"])));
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
        List(all, "offset max, page of one", () => Spec(TableRowPagingMode.Offset, key: ["id"], offset: TableRowQueryBuilder.MaxOffset, pageSize: 1));
        List(all, "page of the largest int", () => Spec(key: ["id"], pageSize: int.MaxValue));
        List(all, "an unknown paging mode with a key", () => Spec((TableRowPagingMode) 99, key: ["id"]));
        List(all, "an unknown paging mode with nothing to order by", () => Spec((TableRowPagingMode) 99));
    }

    private static void Filters(StringBuilder all)
    {
        RowFilterOperator[] operators = Enum.GetValues<RowFilterOperator>();

        foreach (RowFilterOperator op in operators)
        {
            foreach ((string? value, bool quoted) in new (string?, bool)[] { ("5", false), ("007", true), ("o'brien", false), (string.Empty, true), (null, false) })
            {
                string label = "filter " + op + " value=" + (value ?? "(null)") + " quoted=" + quoted;

                List(all, label, () => Spec(TableRowPagingMode.Offset, filter: [Term("Weird Col", op, value, quoted)]));
            }
        }

        RowFilterTerm[] every = [.. operators.Select((op, i) => Term("c" + i.ToString(CultureInfo.InvariantCulture), op, "v" + i.ToString(CultureInfo.InvariantCulture)))];

        List(all, "filter every operator at once, with a cursor", () => Spec(key: QuartzKey, sort: "next_fire_time", cursor: new TableRowCursor("next_fire_time", false, "1", ["s", "t", "g"]), filter: every));
        List(all, "filter an unknown operator", () => Spec(filter: [Term("a", (RowFilterOperator) 99, "1")]));
    }

    private static void Cells(StringBuilder all)
    {
        TableRowColumnRead[] columns = [.. Types.Select((type, i) => Column("c" + i.ToString(CultureInfo.InvariantCulture), type))];
        TableRowCaps custom = new(10, 20, 30);

        List(all, "cells every type, list caps", () => Spec(TableRowPagingMode.Offset, columns: columns));
        List(all, "cells every type, detail caps", () => Spec(TableRowPagingMode.Offset, columns: columns, caps: TableRowCaps.Detail));
        List(all, "cells two json and two binary, custom caps", () => Spec(key: ["id"], columns: [Column("j1", "json"), Column("b1", "bytea"), Column("j2", "jsonb"), Column("b2", "bytea"), Column("t")], caps: custom));
        List(all, "cells none", () => Spec(key: ["id"], columns: []));
        List(all, "cells none and no key, offset", () => Spec(TableRowPagingMode.Offset, columns: []));
        List(all, "cells text cap overflows", () => Spec(TableRowPagingMode.Offset, caps: new TableRowCaps(int.MaxValue, 1, 1)));
        List(all, "cells json cap overflows", () => Spec(TableRowPagingMode.Offset, columns: [Column("j", "json")], caps: new TableRowCaps(1, int.MaxValue, 1)));

        foreach (string type in Types)
        {
            TableRowColumnRead column = Column("Body", type);

            Statement(all, "cell by key, " + type, () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", column, ["id"], ["1"], null, 100));
            Statement(all, "cell by locator, " + type, () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", column, [], [], "(0,1)", 100));
        }

        Statement(all, "cell by a composite key", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("v", "jsonb"), QuartzKey, ["a", "b", "c"], null, 1));
        Statement(all, "cell text cap overflows", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("v"), ["id"], ["1"], null, int.MaxValue));
        Statement(all, "cell binary at the largest cap", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("v", "bytea"), ["id"], ["1"], null, int.MaxValue));
    }

    private static void Names(StringBuilder all)
    {
        List(all, "names with spaces and capitals", () => Spec(
            schema: "My Schema",
            name: "Order Items",
            key: ["Order Id", "LINE"],
            sort: "Weird Col",
            columns: [Column("Weird Col"), Column("select", "json"), Column("Ünï ñ", "bytea")],
            cursor: new TableRowCursor("Weird Col", false, "x", ["1", "2"]),
            filter: [Term("From Where", RowFilterOperator.Contains, "x")]));

        foreach (string bad in new[] { "a\"b", "a\0b", "", " " })
        {
            string shown = Escape(bad);

            List(all, "bad schema '" + shown + "'", () => Spec(schema: bad, key: ["id"]));
            List(all, "bad relation '" + shown + "'", () => Spec(name: bad, key: ["id"]));
            List(all, "bad column '" + shown + "'", () => Spec(columns: [Column(bad)], key: ["id"]));
            List(all, "bad key column '" + shown + "'", () => Spec(key: [bad]));
            List(all, "bad sort column '" + shown + "'", () => Spec(key: ["id"], sort: bad));
            List(all, "bad filter column '" + shown + "'", () => Spec(key: ["id"], filter: [Term(bad, RowFilterOperator.IsNull)]));
            Statement(all, "row bad relation '" + shown + "'", () => TableRowQueryBuilder.Builder.BuildRow("s", bad, [], ["id"], ["1"], null, TableRowCaps.Detail));
            Statement(all, "exists bad column '" + shown + "'", () => TableRowQueryBuilder.Builder.BuildExists("s", "t1", [bad], ["1"]));
            Statement(all, "count bad relation '" + shown + "'", () => TableRowQueryBuilder.Builder.BuildCount("s", bad, [], 1));
        }
    }

    private static void Rows(StringBuilder all)
    {
        TableRowColumnRead[] columns = [.. Types.Select((type, i) => Column("c" + i.ToString(CultureInfo.InvariantCulture), type))];

        Statement(all, "row by one key, detail caps", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", columns, ["id"], ["1"], null, TableRowCaps.Detail));
        Statement(all, "row by two keys, list caps", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a")], ["x", "Y y"], ["1", "2"], null, TableRowCaps.List));
        Statement(all, "row by three keys", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a", "json")], QuartzKey, ["a", "b", "c"], null, TableRowCaps.Detail));
        Statement(all, "row by a key, a locator ignored", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a")], ["id"], ["1"], "(0,1)", TableRowCaps.Detail));
        Statement(all, "row by locator", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a"), Column("b", "bytea")], [], [], "(0,1)", TableRowCaps.Detail));
        Statement(all, "row with no columns", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [], ["id"], ["1"], null, TableRowCaps.Detail));
        Statement(all, "row with no key and no locator", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a")], [], [], null, TableRowCaps.Detail));
        Statement(all, "row with a value short", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [Column("a")], ["x", "y"], ["1"], null, TableRowCaps.Detail));
        Statement(all, "row with null columns", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", null!, ["id"], ["1"], null, TableRowCaps.Detail));
        Statement(all, "row with null caps", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [], ["id"], ["1"], null, null!));
        Statement(all, "row with null key columns", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [], null!, ["1"], null, TableRowCaps.Detail));
        Statement(all, "row with null key values", () => TableRowQueryBuilder.Builder.BuildRow("s", "t1", [], ["id"], null!, null, TableRowCaps.Detail));
        Statement(all, "cell with no key and no locator", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("a"), [], [], null, 10));
        Statement(all, "cell with a value short", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("a"), ["x", "y"], ["1"], null, 10));
        Statement(all, "cell with a cap of zero", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", Column("a"), ["id"], ["1"], null, 0));
        Statement(all, "cell with a null column", () => TableRowQueryBuilder.Builder.BuildCell("s", "t1", null!, ["id"], ["1"], null, 10));
    }

    private static void KeyReads(StringBuilder all)
    {
        Statement(all, "key read one key", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", ["id"], ["1"], ["a", "B b"]));
        Statement(all, "key read two keys, nothing wanted", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", ["x", "y"], ["1", "2"], []));
        Statement(all, "key read three keys", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", QuartzKey, ["a", "b", "c"], ["a"]));
        Statement(all, "key read with no key", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", [], [], ["a"]));
        Statement(all, "key read with a value short", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", ["x", "y"], ["1"], ["a"]));
        Statement(all, "key read with null wanted", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", ["id"], ["1"], null!));
        Statement(all, "key read with null key columns", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", null!, ["1"], []));
        Statement(all, "key read with null key values", () => TableRowQueryBuilder.Builder.BuildKeyRead("s", "t1", ["id"], null!, []));
    }

    private static void References(StringBuilder all)
    {
        (string[] Columns, string[] Values)[] shapes = [(["id"], ["1"]), (["x", "Y y"], ["1", "2"]), (QuartzKey, ["a", "b", "c"])];

        foreach ((string[] columns, string[] values) in shapes)
        {
            string label = " over " + columns.Length.ToString(CultureInfo.InvariantCulture);

            Statement(all, "exists" + label, () => TableRowQueryBuilder.Builder.BuildExists("Legacy", "Customer Credit", columns, values));
            Statement(all, "inbound count" + label, () => TableRowQueryBuilder.Builder.BuildInboundCount("Legacy", "Customer Credit", columns, values, TableRowQueryBuilder.InboundCap));
        }

        Statement(all, "inbound count cap of zero", () => TableRowQueryBuilder.Builder.BuildInboundCount("s", "t1", ["id"], ["1"], 0));
        Statement(all, "inbound count cap of five", () => TableRowQueryBuilder.Builder.BuildInboundCount("s", "t1", ["id"], ["1"], 5));
        Statement(all, "exists with no column", () => TableRowQueryBuilder.Builder.BuildExists("s", "t1", [], []));
        Statement(all, "exists with a value short", () => TableRowQueryBuilder.Builder.BuildExists("s", "t1", ["x", "y"], ["1"]));
        Statement(all, "exists with null columns", () => TableRowQueryBuilder.Builder.BuildExists("s", "t1", null!, ["1"]));
        Statement(all, "exists with null values", () => TableRowQueryBuilder.Builder.BuildExists("s", "t1", ["id"], null!));
        Statement(all, "exists with a bad relation and no column", () => TableRowQueryBuilder.Builder.BuildExists("s", "a\"b", [], []));
        Statement(all, "inbound count with no column", () => TableRowQueryBuilder.Builder.BuildInboundCount("s", "t1", [], [], TableRowQueryBuilder.InboundCap));
        Statement(all, "inbound count with a bad relation and no column", () => TableRowQueryBuilder.Builder.BuildInboundCount("s", "a\"b", [], [], TableRowQueryBuilder.InboundCap));
    }

    private static void Counts(StringBuilder all)
    {
        Statement(all, "count the relation", () => TableRowQueryBuilder.Builder.BuildCount("s", "Big Table", [], 1000));
        Statement(all, "count filtered", () => TableRowQueryBuilder.Builder.BuildCount("s", "Big Table", [Term("a", RowFilterOperator.Equal, "1"), Term("b", RowFilterOperator.IsNull), Term("c", RowFilterOperator.Contains, "x")], 1000));
        Statement(all, "count filtered, cap past an int", () => TableRowQueryBuilder.Builder.BuildCount("s", "t1", [Term("a", RowFilterOperator.Equal, "1")], 5_000_000_000L));
        Statement(all, "count filtered, cap of zero", () => TableRowQueryBuilder.Builder.BuildCount("s", "t1", [Term("a", RowFilterOperator.Equal, "1")], 0));
        Statement(all, "count with a null filter", () => TableRowQueryBuilder.Builder.BuildCount("s", "t1", null!, 1));
    }

    private static void Refusals(StringBuilder all)
    {
        List(all, "refused: a null spec", () => null!);
        List(all, "refused: a page of none", () => Spec(pageSize: 0));
        List(all, "refused: a negative offset", () => Spec(offset: -1));
        List(all, "refused: an offset past the cap", () => Spec(offset: TableRowQueryBuilder.MaxOffset + 1));
        List(all, "refused: keyset with no key", () => Spec());
        List(all, "refused: locator paging that does not read the locator", () => Spec(TableRowPagingMode.Locator));
        List(all, "refused: a cursor for an offset page", () => Spec(TableRowPagingMode.Offset, cursor: new TableRowCursor(null, false, null, ["1"])));
    }

    private static void List(StringBuilder all, string label, Func<TableRowListSpec> spec) => Statement(all, label, () => TableRowQueryBuilder.Builder.BuildList(spec()));

    private static void Statement(StringBuilder all, string label, Func<TableRowStatement> build)
    {
        all.Append("== ").Append(label).Append('\n');

        TableRowStatement statement;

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

        using NpgsqlCommand command = statement.CreateCommand(null!, null!, 30);
        command.CommandText.Should().Be(statement.Sql);

        foreach (NpgsqlParameter parameter in command.Parameters)
        {
            all.Append(parameter.ParameterName).Append(' ').Append(parameter.NpgsqlDbType).Append(' ').Append(Value(parameter.Value)).Append('\n');
        }

        all.Append("names: ").Append(string.Join(", ", statement.ParameterNames)).Append('\n');
        all.Append("bound: ").Append(string.Join(", ", statement.BoundText.Select(static x => x is null ? "(null)" : "'" + Escape(x) + "'"))).Append('\n');

        var layout = statement.Layout;

        all.Append("layout: keys=[").Append(string.Join(", ", layout.KeyColumns)).Append("] at=[").Append(Ordinals(layout.KeyOrdinals))
            .Append("] sort=").Append(layout.SortOrdinal).Append(" locator=").Append(layout.LocatorOrdinal)
            .Append(" values=[").Append(Ordinals(layout.ValueOrdinals)).Append("]\n");

        foreach (var cell in layout.Cells)
        {
            all.Append("cell ").Append(cell.Column).Append(" '").Append(cell.Type).Append("' ").Append(cell.Shape)
                .Append(" value=").Append(cell.ValueOrdinal).Append(" length=").Append(cell.LengthOrdinal).Append('\n');
        }

        all.Append('\n');
    }

    private static string Ordinals(IReadOnlyList<int> ordinals) => string.Join(", ", ordinals.Select(static x => x.ToString(CultureInfo.InvariantCulture)));

    private static string Value(object? value) =>
        value is null ? "(null)" : value.GetType().Name + " '" + Escape(Convert.ToString(value, CultureInfo.InvariantCulture)!) + "'";

    /// <summary>One line of the baseline: an exception's message carries the platform's own line ending, which is read as one.</summary>
    private static string Escape(string text) => text.ReplaceLineEndings("\n").Replace("\0", "\\0", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
