using AngleSharp.Dom;

using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Marten.Tests.Database;
using DataStudio.Marten.Tests.Support;
using DataStudio.StoreKit.Components.Pages.Documents;

using Microsoft.AspNetCore.Components.Web;

using ListPage = DataStudio.StoreKit.Components.Pages.Documents.Documents;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// A key pressed on a focused row that the row does nothing for draws no table again (920-R): the shell's script moves the focus on the arrows, Home and End by
/// itself, and a letter changes nothing on screen, so the render after each of them was a round trip for nothing. Every key and event the row acts on renders
/// as before. Counted on the component's own <c>RenderCount</c>, for the documents list's table and for the database browser's row grid.
/// </summary>
public class RowKeyRenderTests
{
    private static IRenderedComponent<ListPage> RenderDocuments(DocumentsComponentContext context, bool selectable)
    {
        if (selectable)
        {
            context.WithAllCapabilities();
        }

        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer", softDeleted: true)]);
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("id-1"), FakeDocuments.Row("id-2"), FakeDocuments.Row("id-3")]);

        context.Navigate("studio/marten/documents/customer");
        return context.Render<ListPage>(parameters => parameters.Add(x => x.Alias, "customer"));
    }

    private static async Task PressAsync(IElement row, string key, bool ctrl = false) =>
        await row.KeyDownAsync(new KeyboardEventArgs { Key = key, CtrlKey = ctrl });

    // ----------------------------------------------------------------------------------------------
    // The documents list's table
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("a")]
    [InlineData("ArrowDown")]
    [InlineData("ArrowUp")]
    [InlineData("Home")]
    [InlineData("End")]
    [InlineData("Tab")]
    [InlineData("Enter")]
    public async Task A_key_the_documents_row_ignores_draws_the_table_no_more(string key)
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: true);
        var table = page.FindComponent<DocumentTable>();
        int before = table.RenderCount;

        await PressAsync(page.FindAll("tr.ms-doc-row")[0], key);

        table.RenderCount.Should().Be(before, $"{key} changes nothing on a document row, so nothing is drawn again");
    }

    [Fact]
    public async Task The_letter_x_on_a_row_with_no_selection_column_draws_nothing()
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: false);
        var table = page.FindComponent<DocumentTable>();
        int before = table.RenderCount;

        await PressAsync(page.FindAll("tr.ms-doc-row")[0], "x");

        table.RenderCount.Should().Be(before);
        page.FindAll(".ms-doc-bulk-bar").Should().BeEmpty();
    }

    [Fact]
    public async Task Space_on_a_document_row_toggles_its_preview_and_draws()
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: false);
        var table = page.FindComponent<DocumentTable>();
        int before = table.RenderCount;

        await PressAsync(page.FindAll("tr.ms-doc-row")[0], " ");

        table.RenderCount.Should().BeGreaterThan(before);
        page.FindAll("tr.ms-doc-row")[0].QuerySelector(".ms-doc-expander")!.GetAttribute("aria-expanded").Should().Be("true");
    }

    [Fact]
    public async Task The_letter_x_selects_a_document_row_when_the_table_is_selectable_and_draws()
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: true);
        var table = page.FindComponent<DocumentTable>();
        int before = table.RenderCount;

        await PressAsync(page.FindAll("tr.ms-doc-row")[1], "x");

        table.RenderCount.Should().BeGreaterThan(before);
        page.Find(".ms-doc-bulk-count").TextContent.Trim().Should().Be("1 selected");
    }

    [Fact]
    public async Task A_click_in_the_documents_table_still_draws_it()
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: false);
        var table = page.FindComponent<DocumentTable>();
        int before = table.RenderCount;

        await page.Find("tr.ms-doc-row .ms-doc-expander").ClickAsync(new MouseEventArgs());

        table.RenderCount.Should().BeGreaterThan(before);
        page.FindAll("tr.ms-doc-row")[0].QuerySelector(".ms-doc-expander")!.GetAttribute("aria-expanded").Should().Be("true");
    }

    [Fact]
    public async Task A_key_the_row_ignores_draws_nothing_and_the_next_event_still_draws()
    {
        using var context = new DocumentsComponentContext();
        var page = RenderDocuments(context, selectable: false);
        var table = page.FindComponent<DocumentTable>();

        await PressAsync(page.FindAll("tr.ms-doc-row")[0], "a");
        int afterIgnored = table.RenderCount;

        await PressAsync(page.FindAll("tr.ms-doc-row")[0], " ");

        table.RenderCount.Should().BeGreaterThan(afterIgnored, "the skip belongs to the one event that asked for it");
    }

    // ----------------------------------------------------------------------------------------------
    // The database browser's row grid
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("a", false)]
    [InlineData("ArrowDown", false)]
    [InlineData("ArrowUp", false)]
    [InlineData("Home", false)]
    [InlineData("End", false)]
    [InlineData("Tab", false)]
    [InlineData(" ", true)]
    [InlineData("Spacebar", true)]
    [InlineData("Enter", true)]
    public async Task A_key_the_grid_row_ignores_draws_the_grid_no_more(string key, bool withModifier)
    {
        await using var context = await RowUiData.ContextAsync();
        var tab = RowUiData.RenderTab(context);
        var grid = tab.FindComponent<RowGrid>();
        int before = grid.RenderCount;

        await PressAsync(tab.FindAll("tr.ms-row-item")[0], key, ctrl: withModifier);

        grid.RenderCount.Should().Be(before, $"{key}{(withModifier ? " with Ctrl" : string.Empty)} does nothing on a row of the grid");
        tab.FindAll("tr.ms-row-preview-row").Should().BeEmpty();
    }

    [Fact]
    public async Task Enter_on_a_grid_row_with_no_link_draws_nothing()
    {
        await using var context = await RowUiData.ContextAsync();
        context.TableRows.Page = RowUiData.Keyless();
        var tab = RowUiData.RenderTab(context, schema: "legacy", name: "audit_log");
        var grid = tab.FindComponent<RowGrid>();
        int before = grid.RenderCount;

        await PressAsync(tab.FindAll("tr.ms-row-item")[0], "Enter");

        grid.RenderCount.Should().Be(before, "a row of a relation with no key has no page to open");
    }

    [Fact]
    public async Task Space_on_a_grid_row_opens_it_in_place_and_draws()
    {
        await using var context = await RowUiData.ContextAsync();
        var tab = RowUiData.RenderTab(context);
        var grid = tab.FindComponent<RowGrid>();
        int before = grid.RenderCount;

        await PressAsync(tab.FindAll("tr.ms-row-item")[0], " ");

        grid.RenderCount.Should().BeGreaterThan(before);
        tab.FindAll("tr.ms-row-preview-row").Should().ContainSingle();
    }

    [Fact]
    public async Task Enter_on_a_grid_row_with_a_link_navigates()
    {
        await using var context = await RowUiData.ContextAsync();
        var tab = RowUiData.RenderTab(context);

        await PressAsync(tab.FindAll("tr.ms-row-item")[0], "Enter");

        context.CurrentUri.Should().Contain("postgres/database/row?schema=quartz&name=qrtz_triggers");
    }

    [Fact]
    public async Task A_click_in_the_grid_still_draws_it()
    {
        await using var context = await RowUiData.ContextAsync();
        var tab = RowUiData.RenderTab(context);
        var grid = tab.FindComponent<RowGrid>();
        int before = grid.RenderCount;

        await tab.Find("tr.ms-row-item button.ms-row-expander").ClickAsync(new MouseEventArgs());

        grid.RenderCount.Should().BeGreaterThan(before);
        tab.FindAll("tr.ms-row-preview-row").Should().ContainSingle();
    }
}
