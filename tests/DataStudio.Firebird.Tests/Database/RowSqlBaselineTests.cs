using System.Globalization;
using System.Text;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Marten.Tests.Conventions;

using Statement = DataStudio.Database.Internal.Sql.RowSqlStatement<DataStudio.Firebird.Internal.Sql.FirebirdCellLayout>;

namespace DataStudio.Firebird.Tests.Database;

/// <summary>
/// Every row statement the Firebird module sends, over columns of every kind it tells apart, in one baseline: the text, each parameter as the command carries it (name, type,
/// value) and where the columns are. A change of the kit's builder or of the Firebird dialect is read here as the SQL it moves.
/// </summary>
public class RowSqlBaselineTests
{
    private static readonly FirebirdColumnFacts[] Columns =
    [
        new("ID", FirebirdColumnKind.Exact),
        new("A", FirebirdColumnKind.Exact),
        new("B", FirebirdColumnKind.Text, 20),
        new("C", FirebirdColumnKind.Text, 8, Padded: true),
        new("F", FirebirdColumnKind.Single),
        new("D", FirebirdColumnKind.Double),
        new("BO", FirebirdColumnKind.Boolean),
        new("TS", FirebirdColumnKind.Temporal),
        new("N", FirebirdColumnKind.NoneText, 10),
        new("NC", FirebirdColumnKind.NoneText, 40, Padded: true),
        new("U", FirebirdColumnKind.Uuid, 16, Padded: true),
        new("O", FirebirdColumnKind.Octets, 8),
        new("TB", FirebirdColumnKind.TextBlob),
        new("NTB", FirebirdColumnKind.NoneTextBlob),
        new("BB", FirebirdColumnKind.Blob),
        new("AR", FirebirdColumnKind.Array),
        new("X", FirebirdColumnKind.Other),
        new("lower case", FirebirdColumnKind.Text, 5),
        new("Qu\"ote $", FirebirdColumnKind.Exact),
    ];

    [Fact]
    public void The_row_statements_Firebird_sends_are_pinned()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var all = new StringBuilder();

        try
        {
            Walks(all, Builder(null));
            Filters(all, Builder(null), "filter");
            Filters(all, Builder("WIN1252"), "filter with NoneCharacterSet");
            Cells(all, Builder(null), "cells");
            Rows(all, Builder(null));
            Keys(all, Builder(null), "keys");
            References(all, Builder(null));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        Baseline.Verify("Verify/RowSql_DataStudioFirebird.txt", all.ToString());
    }

    private static (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) Builder(string? noneCharacterSet)
    {
        Dictionary<string, FirebirdColumnFacts> columns = Columns.ToDictionary(static x => x.Name, StringComparer.Ordinal);
        Dictionary<string, FirebirdRelationFacts> facts = new(StringComparer.Ordinal)
        {
            ["T"] = new("T", false, columns),
            ["child table"] = new("child table", false, columns),
        };
        FirebirdRowSqlDialect dialect = new("T", facts, FirebirdNoneText.For(noneCharacterSet, null));

        return (dialect, new RowSqlBuilder<FirebirdCellLayout>(dialect));
    }

    private static TableRowColumnRead Read(string name) => new(name, "as the catalog spells it");

    private static TableRowListSpec Spec(
        TableRowPagingMode paging = TableRowPagingMode.Key,
        IReadOnlyList<string>? key = null,
        bool locator = false,
        string? sort = null,
        bool descending = false,
        TableRowCursor? cursor = null,
        int offset = 0,
        IReadOnlyList<RowFilterTerm>? filter = null,
        IReadOnlyList<TableRowColumnRead>? columns = null,
        TableRowCaps? caps = null,
        IReadOnlyList<string>? tieBreak = null) => new()
    {
        Schema = "main",
        Name = "T",
        Columns = columns ?? [Read("B")],
        Paging = paging,
        KeyColumns = key ?? [],
        SelectLocator = locator,
        SortColumn = sort,
        Descending = descending,
        Cursor = cursor,
        Offset = offset,
        PageSize = 5,
        Filter = filter ?? [],
        TieBreakColumns = tieBreak ?? [],
        Caps = caps ?? TableRowCaps.List,
    };

    private static void Walks(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder)
    {
        IReadOnlyList<string>[] keys = [["ID"], ["B", "C"], ["A", "D", "Qu\"ote $"]];
        Dictionary<string, string> value = new(StringComparer.Ordinal)
        {
            ["ID"] = "17", ["B"] = "o'brien", ["C"] = "", ["A"] = "170141183460469231731687303715884105727", ["D"] = "0.1", ["Qu\"ote $"] = "2.50",
        };

        foreach (IReadOnlyList<string> key in keys)
        {
            foreach (string? sort in new[] { null, "TS" })
            {
                foreach (bool descending in new[] { false, true })
                {
                    foreach (string kind in new[] { "none", "value", "null" })
                    {
                        if (sort is null && kind == "null")
                        {
                            continue;
                        }

                        TableRowCursor? cursor = kind == "none"
                            ? null
                            : new TableRowCursor(sort, descending, kind == "value" && sort is not null ? "2026-12-23 10:00:00.0000" : null, [.. key.Select(x => value[x])]);
                        string label = "walk key=" + string.Join("|", key) + " sort=" + sort + " descending=" + descending + " cursor=" + kind;

                        Write(all, label, () => builder.Sql.BuildList(Spec(key: key, sort: sort, descending: descending, cursor: cursor)));
                    }
                }
            }
        }

        Write(all, "walk by locator, first page", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Locator, locator: true)));
        Write(all, "walk by locator, next page", () => builder.Sql.BuildList(
            Spec(TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["x'0100000003000000'"], IsLocator: true))));
        Write(all, "walk by locator, filtered", () => builder.Sql.BuildList(
            Spec(TableRowPagingMode.Locator, locator: true, filter: [Term("ID", RowFilterOperator.GreaterThan, "1")])));
        Write(all, "offset page of a keyless table, tie-break", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, offset: 40, sort: "TS", tieBreak: ["A", "B"])));
        Write(all, "offset page of a view with nothing to order by", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset)));
    }

    private static RowFilterTerm Term(string column, RowFilterOperator op, string? value = null) => new(column, op, value, 0, 0);

    private static void Filters(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder, string label)
    {
        foreach (RowFilterOperator op in Enum.GetValues<RowFilterOperator>())
        {
            Write(all, label + " " + op, () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, filter: [Term("B", op, "5")])));
        }

        foreach (string column in new[] { "F", "D", "BO", "TS", "N", "U", "O", "lower case" })
        {
            string value = column switch { "F" or "D" => "1.5", "U" => "6f9619ff-8b86-d011-b42d-00c04fc964ff", "O" => "x'0AFF'", "N" => "ä", _ => "true" };

            Write(all, label + " equal " + column, () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, filter: [Term(column, RowFilterOperator.Equal, value)])));
        }

        foreach (string column in new[] { "A", "C", "N", "NTB" })
        {
            Write(all, label + " contains " + column, () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, filter: [Term(column, RowFilterOperator.Contains, "ä")])));
        }

        Write(all, label + " equal N, a value the set may not write", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, filter: [Term("N", RowFilterOperator.Equal, "Ω")])));
        Write(all, label + " a number that is none", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, filter: [Term("D", RowFilterOperator.Equal, "1,5")])));
    }

    private static void Cells(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder, string label)
    {
        TableRowColumnRead[] columns = [.. Columns.Select(static x => Read(x.Name))];

        Write(all, label + " every kind, list caps", () => builder.Sql.BuildList(Spec(TableRowPagingMode.Offset, columns: columns)));
        Write(all, label + " every kind as a key", () => builder.Sql.BuildList(Spec(key: [.. Columns.Select(static x => x.Name)], columns: [])));

        foreach (FirebirdColumnFacts column in Columns)
        {
            Write(all, label + " one cell " + column.Name, () => builder.Sql.BuildCell("main", "T", Read(column.Name), ["ID"], ["1"], null, 100));
        }
    }

    private static void Rows(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder)
    {
        Write(all, "row by key", () => builder.Sql.BuildRow("main", "T", [Read("B")], ["ID", "B"], ["1", "x"], null, TableRowCaps.Detail));
        Write(all, "key read", () => builder.Sql.BuildKeyRead("main", "T", ["ID"], ["1"], ["B", "U", "N"]));
        Write(all, "key read with nothing to compare", () => builder.Sql.BuildKeyRead("main", "T", ["ID"], ["1"], []));
        Write(all, "key read by a locator, which opens no row", () => builder.Sql.BuildKeyRead("main", "T", [], [], ["B"], "x'00'"));
    }

    private static void Keys(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder, string label)
    {
        foreach (string column in new[] { "ID", "B", "C", "F", "D", "BO", "TS", "N", "NC", "U", "O" })
        {
            string value = column switch
            {
                "F" or "D" => "1.5",
                "U" => "x'000102030405060708090A0B0C0D0E0F'",

                // As many bytes as the column holds: longer is refused rather than bound.
                "O" => "x'0001020304050607'",
                "N" or "NC" => "x'C4D6'",
                _ => "v",
            };

            Write(all, label + " by " + column, () => builder.Sql.BuildRow("main", "T", [], [column], [value], null, TableRowCaps.Detail));
        }
    }

    private static void References(StringBuilder all, (FirebirdRowSqlDialect Dialect, RowSqlBuilder<FirebirdCellLayout> Sql) builder)
    {
        Write(all, "exists", () => builder.Sql.BuildExists("main", "child table", ["B", "C"], ["1", "2"]));
        Write(all, "inbound count", () => builder.Sql.BuildInboundCount("main", "child table", ["ID"], ["1"], 1001));
        Write(all, "count", () => builder.Sql.BuildCount("main", "T", [], 1001));
        Write(all, "count filtered", () => builder.Sql.BuildCount("main", "T", [Term("B", RowFilterOperator.Contains, "a")], 1001));
        Write(all, "probe", () => builder.Dialect.Probe("T", 100_000));
    }

    private static void Write(StringBuilder all, string label, Func<Statement> build)
    {
        all.Append("== ").Append(label).Append('\n');

        try
        {
            Statement statement = build();
            all.Append(statement.Sql).Append('\n');

            foreach (RowSqlParameter parameter in statement.Parameters)
            {
                string value = parameter.Value is byte[] bytes ? "x'" + Convert.ToHexString(bytes) + "'" : Convert.ToString(parameter.Value, CultureInfo.InvariantCulture)!;
                all.Append("  @").Append(parameter.Name).Append(' ').Append(parameter.Value.GetType().Name).Append(' ').Append(value).Append('\n');
            }

            RowSqlLayout<FirebirdCellLayout> layout = statement.Layout;
            all.Append("  key=[").AppendJoin(',', layout.KeyOrdinals).Append("] sort=").Append(layout.SortOrdinal).Append(" locator=").Append(layout.LocatorOrdinal)
                .Append(" values=[").AppendJoin(',', layout.ValueOrdinals).Append("] cells=[")
                .AppendJoin(',', layout.Cells.Select(static x => x.Value + (x.Length < 0 ? string.Empty : "/" + x.Length.ToString(CultureInfo.InvariantCulture)))).Append("]\n");
        }
        catch (ArgumentException exception)
        {
            all.Append("  refused: ").Append(exception.Message).Append('\n');
        }
    }
}
