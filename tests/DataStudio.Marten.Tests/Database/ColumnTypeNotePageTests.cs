using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using DetailPage = DataStudio.Database.Components.Pages.Database.RowDetail;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// CT-1 on screen: a column's type note is one badge after its type - on the Columns tab, in the Rows tab's header and preview list, and in
/// row detail - and a column the studio knows nothing more about has none. The type text itself is unchanged.
/// </summary>
public class ColumnTypeNotePageTests
{
    private static readonly ColumnTypeNote V7 = new("v7", "Version 7, time-ordered: a title for the test.");

    private static readonly ColumnTypeNote AnyLength = new("any length", "No length is declared: a title for the test.");

    [Fact]
    public void The_Columns_tab_draws_the_note_after_the_type_and_only_where_there_is_one()
    {
        using var context = new StudioComponentContext();

        DatabaseObjectDetail detail = new(
            null,
            [
                new DatabaseColumnInfo("id", 1, "uuid", false, "uuidv7()", DatabaseIdentityKind.None, false, true, null, true) { TypeNote = V7 },
                new DatabaseColumnInfo("email", 2, "character varying", true, null, DatabaseIdentityKind.None, false, true, null, true) { TypeNote = AnyLength },
                new DatabaseColumnInfo("name", 3, "character varying(40)", true, null, DatabaseIdentityKind.None, false, true, null, true),
            ],
            null, [], [], [], [], [], [], DatabaseAccessState.Unknown, DatabaseRefusal.None, null);

        var tab = context.Render<ObjectColumnsTab>(parameters => parameters.Add(x => x.Detail, detail));

        var cells = tab.FindAll(".ms-db-cell-type");
        cells.Should().HaveCount(3);

        var idBadge = cells[0].QuerySelector(".ms-db-badge")!;
        idBadge.TextContent.Should().Be("v7");
        idBadge.GetAttribute("title").Should().Be(V7.Title);
        cells[0].TextContent.Should().StartWith("uuid");

        cells[1].QuerySelector(".ms-db-badge")!.TextContent.Should().Be("any length");
        cells[1].QuerySelector(".ms-db-badge")!.GetAttribute("title").Should().Be(AnyLength.Title);

        cells[2].QuerySelectorAll(".ms-db-badge").Should().BeEmpty("a declared length needs no note");
        cells[2].TextContent.Trim().Should().Be("character varying(40)");
    }

    private static TableRowPage Page() => new()
    {
        Schema = "app",
        Name = "people",
        Kind = DatabaseObjectKind.Table,
        RowKey = new DatabaseRowKey(DatabaseRowKeySource.PrimaryKey, "people_pkey", ["id"]),
        Columns =
        [
            new TableRowColumn("id", 1, "uuid", false, true, true, SqlCellKind.Text, 1, [], IndexVerdictLevel.Green, string.Empty, null) { TypeNote = V7 },
            new TableRowColumn("email", 2, "character varying", true, true, true, SqlCellKind.Text, null, [], IndexVerdictLevel.Green, string.Empty, null) { TypeNote = AnyLength },
            new TableRowColumn("name", 3, "character varying(40)", true, true, true, SqlCellKind.Text, null, [], IndexVerdictLevel.Green, string.Empty, null),
        ],
        Rows =
        [
            new TableRow(
                new Dictionary<string, string> { ["id"] = "0194f6c2-0000-7000-8000-000000000001" },
                null,
                [
                    new SqlCell("0194f6c2-0000-7000-8000-000000000001", SqlCellKind.Text, false, 36),
                    new SqlCell("a@example.test", SqlCellKind.Text, false, 14),
                    new SqlCell("A", SqlCellKind.Text, false, 1),
                ]),
        ],
    };

    [Fact]
    public async Task The_Rows_tab_header_draws_the_same_badge_beside_the_type()
    {
        using var context = new StudioComponentContext();
        await context.ReadyAsync();

        var grid = context.Render<RowGrid>(parameters => parameters
            .Add(x => x.Model, (object?) Page())
            .Add(x => x.Schema, "app")
            .Add(x => x.Name, "people"));

        var meta = grid.FindAll(".ms-row-col-meta");
        meta.Should().HaveCount(3);

        meta[0].QuerySelector(".ms-row-col-type")!.TextContent.Should().Be("uuid");
        meta[0].QuerySelector(".ms-db-badge")!.TextContent.Should().Be("v7");
        meta[0].QuerySelector(".ms-db-badge")!.GetAttribute("title").Should().Be(V7.Title);
        meta[1].QuerySelector(".ms-db-badge")!.TextContent.Should().Be("any length");
        meta[2].QuerySelector(".ms-row-col-type")!.TextContent.Should().Be("character varying(40)");
        meta[2].QuerySelectorAll(".ms-db-badge").Should().BeEmpty();
    }

    /// <summary>The Rows tab's "every column of this row" preview list is a fourth place the badge is drawn.</summary>
    [Fact]
    public async Task The_Rows_tabs_preview_list_draws_the_badge_beside_the_type()
    {
        using var context = new StudioComponentContext();
        await context.ReadyAsync();

        var grid = context.Render<RowGrid>(parameters => parameters
            .Add(x => x.Model, (object?) Page())
            .Add(x => x.Schema, "app")
            .Add(x => x.Name, "people"));

        grid.FindAll(".ms-row-preview").Should().BeEmpty("no row is open yet");
        await grid.FindAll("button.ms-row-expander")[0].ClickAsync();

        var names = grid.FindAll(".ms-row-preview-name");
        names.Should().HaveCount(3);

        names[0].QuerySelector(".ms-row-col-type")!.TextContent.Should().Be("uuid");
        names[0].QuerySelector(".ms-db-badge")!.TextContent.Should().Be("v7");
        names[0].QuerySelector(".ms-db-badge")!.GetAttribute("title").Should().Be(V7.Title);
        names[1].QuerySelector(".ms-db-badge")!.TextContent.Should().Be("any length");
        names[2].QuerySelectorAll(".ms-db-badge").Should().BeEmpty();
    }

    [Fact]
    public async Task Row_detail_draws_the_badge_after_the_type()
    {
        await using var context = await RowUiData.ContextAsync();

        TableRowDetail detail = FakeTableRows.Detail();
        List<TableRowColumn> columns = [.. detail.Columns];
        columns[0] = columns[0] with { TypeNote = V7 };
        context.TableRows.Detail = detail with { Columns = columns };

        context.Navigate(
            "studio/postgres/database/row?schema=quartz&name=qrtz_triggers&key.sched_name=QuartzScheduler&key.trigger_name=trigger-00&key.trigger_group=DEFAULT");

        var page = context.Render<DetailPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-row-kv-row").Should().NotBeEmpty());

        var rows = page.FindAll(".ms-row-kv-row");
        rows[0].QuerySelector(".ms-row-kv-type")!.TextContent.Should().Be(columns[0].Type);
        rows[0].QuerySelector(".ms-row-kv-key .ms-db-badge")!.TextContent.Should().Be("v7");
        rows[0].QuerySelector(".ms-row-kv-key .ms-db-badge")!.GetAttribute("title").Should().Be(V7.Title);
        rows[1].QuerySelectorAll(".ms-row-kv-key .ms-db-badge").Should().BeEmpty();
    }
}
