using AngleSharp.Dom;

using Bunit;


using DataStudio.Services.Json;

using DetailPage = DataStudio.StoreKit.Components.Pages.Documents.DocumentDetail;
using DetailModel = DataStudio.StoreKit.Services.Documents.DocumentDetail;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// M5: Marten's own preview of a save (9.53+) in the edit flow - a section beside the round trip, and a save Marten
/// disagrees with or refuses held at the dialog the way a lossy one is.
/// </summary>
/// <remarks>
/// The verdicts are fed in through the fake write service, so these hold at every Marten; what Marten itself answers is
/// <c>StoreEditPreviewTests</c>' and the live tests'.
/// </remarks>
public class MartenPreviewDialogTests
{
    private const string Id = "8f1d5a6e-0000-0000-0000-000000000001";
    private const string Stored = """{"Name":"Customer 01"}""";
    private const string Edited = """{"Name":"Customer 02"}""";

    [Fact]
    public async Task A_save_Marten_agrees_with_goes_straight_through()
    {
        using DocumentsComponentContext context = Context(new StorePreviewCheck
        {
            Verdict = StorePreviewVerdict.Agrees,
            StoreJson = Edited,
        });

        IRenderedComponent<DetailPage> page = await EditAsync(context);
        await page.Find(".ms-editor-save").ClickAsync();

        context.Writes.CallsTo("SaveAsync").Should().ContainSingle("agreement is not something to stop and read");
        page.FindAll(".ms-write-preview").Should().BeEmpty();
    }

    /// <summary>
    /// A refusal from Marten's own preview, held at the dialog with Marten's own words, and saved only after the confirm.
    /// </summary>
    [Fact]
    public async Task A_save_Marten_refuses_opens_the_dialog_first_and_saves_only_after_the_confirm()
    {
        using DocumentsComponentContext context = Context(new StorePreviewCheck
        {
            Verdict = StorePreviewVerdict.Refused,
            Reason = "ArgumentException: The id in the JSON does not match the requested id 'x'.",
        });

        IRenderedComponent<DetailPage> page = await EditAsync(context);
        await page.Find(".ms-editor-save").ClickAsync();

        context.Writes.CallsTo("SaveAsync").Should().BeEmpty("a save Marten would refuse is read before it is made");

        IElement section = page.Find(".ms-write-preview-store");
        section.GetAttribute("data-verdict").Should().Be("Refused");
        section.QuerySelector(".ms-write-preview-title")!.TextContent.Trim().Should().Be("What Marten's own preview keeps");
        section.QuerySelector(".ms-alert-warning")!.TextContent.Should().Contain("does not match the requested id");

        IElement confirm = page.FindAll(".ms-write-preview-actions button")[1];
        confirm.ClassList.Should().Contain("ms-btn-danger");
        await confirm.ClickAsync();

        context.Writes.CallsTo("SaveAsync").Should().ContainSingle()
            .Which.AcknowledgeDrops.Should().BeFalse("nothing was dropped; the confirm acknowledged Marten's warning, not a loss");
    }

    [Fact]
    public async Task A_disagreement_shows_where_the_two_differ()
    {
        const string martenKeeps = """{"Name":"Customer 03"}""";

        using DocumentsComponentContext context = Context(new StorePreviewCheck
        {
            Verdict = StorePreviewVerdict.Disagrees,
            StoreJson = martenKeeps,
            Differences = RoundTripDiffer.Diff(Edited, martenKeeps),
        });

        IRenderedComponent<DetailPage> page = await EditAsync(context);
        await page.Find(".ms-editor-save").ClickAsync();

        context.Writes.CallsTo("SaveAsync").Should().BeEmpty();

        IElement section = page.Find(".ms-write-preview-store");
        section.GetAttribute("data-verdict").Should().Be("Disagrees");
        section.TextContent.Should().Contain("keeps something different from the round trip above");
        section.TextContent.Should().Contain("Customer 03");
    }

    /// <summary>For a store that offers no preview the section is one quiet line, and nothing is held.</summary>
    [Fact]
    public async Task A_store_with_no_preview_gets_one_quiet_line_and_holds_nothing()
    {
        const string line = "This store does not offer Marten's own preview of a save.";

        using DocumentsComponentContext context = Context(new StorePreviewCheck
        {
            Verdict = StorePreviewVerdict.Unavailable,
            Reason = line,
        });

        IRenderedComponent<DetailPage> page = await EditAsync(context);
        await page.Find(".ms-editor-preview").ClickAsync();

        IElement section = page.Find(".ms-write-preview-store");
        section.QuerySelector(".ms-muted")!.TextContent.Trim().Should().Be(line);
        section.QuerySelectorAll(".ms-alert").Should().BeEmpty();
        page.FindAll(".ms-write-preview-actions button")[1].ClassList.Should().Contain("ms-btn-primary");
    }

    private static DocumentsComponentContext Context(StorePreviewCheck check)
    {
        var context = new DocumentsComponentContext();
        context.WithAllCapabilities();
        context.Data.Detail = DocumentDetailResult.Ok(Detail());
        context.Writes.Preview = FakeDocumentWriteService.Ready(Stored, Edited) with { StoreCheck = check };
        context.JSInterop.Setup<string?>("martenStudio.json.readValue", _ => true).SetResult(Edited);
        return context;
    }

    private static async Task<IRenderedComponent<DetailPage>> EditAsync(DocumentsComponentContext context)
    {
        context.Navigate($"studio/marten/documents/customer/doc?id={Id}");
        IRenderedComponent<DetailPage> page = context.Render<DetailPage>(parameters => parameters.Add(x => x.Alias, "customer"));
        await page.Find(".ms-doc-edit-btn").ClickAsync();
        return page;
    }

    private static DetailModel Detail() => new()
    {
        Alias = "customer",
        Id = Id,
        Json = Stored,
        TextBytes = 22,
        StoredBytes = 22,
        Columns =
        [
            new PhysicalColumnValue("id", Id, PhysicalColumnRole.Identity),
            new PhysicalColumnValue("data", null, PhysicalColumnRole.Data),
            new PhysicalColumnValue("mt_version", "00000000-0000-0000-0000-000000000001", PhysicalColumnRole.Metadata),
        ],
        TableName = "\"studio_sample\".\"mt_doc_customer\"",
        ClrType = typeof(MartenPreviewDialogTests),
        IsRegistered = true,
        IdColumnType = DocumentIdColumnType.Uuid,
    };
}
