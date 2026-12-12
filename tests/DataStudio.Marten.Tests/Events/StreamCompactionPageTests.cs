using AngleSharp.Dom;

using Bunit;

using DataStudio.StoreKit.Components.Pages.Events;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Events;
using DataStudio.Marten.Tests.Components;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// F3 on Stream detail: where the Compact section appears, the capability and the write policy beside it,
/// what the dialog says, and that what was typed - not the page's own copy of the id - reaches the service.
/// </summary>
/// <remarks>
/// None of this is the enforcement. <c>EventDataService.CompactStreamAsync</c> refuses on the capability,
/// the write policy and the typed confirmation regardless of what was drawn (hard rule 5), which
/// <c>CapabilityGatingMatrixTests</c> and <c>StreamCompactionLiveTests</c> are about.
/// </remarks>
public class StreamCompactionPageTests
{
    private const string WritePolicy = "MartenWriter";
    private const string StreamId = "11111111-1111-1111-1111-111111111111";

    /// <summary>The "More actions" menu's second item (UX3-DETAIL-STORE): Compact… is drawn whenever the plan has something to say, and says why on its second line when it cannot be used.</summary>
    private const string CompactButton = "#ms-stream-more-item-1";
    private const string CompactDetail = CompactButton + " .ms-menu-item-detail";
    private const string ConfirmButton = ".ms-confirm-actions button.ms-button-danger";

    /// <summary>A refused item is aria-disabled, and selecting it opens no dialog and runs no compaction.</summary>
    private static async Task AssertRefusedAsync(IRenderedComponent<StreamDetail> page, StudioComponentContext context)
    {
        page.Find(CompactButton).GetAttribute("aria-disabled").Should().Be("true");

        await page.Find(CompactButton).ClickAsync(new());

        page.FindAll(".ms-confirm-dialog").Should().BeEmpty("a refused item opens no dialog");
        context.EventData.Compactions.Should().BeEmpty();
    }

    [Fact]
    public async Task A_stream_the_plan_does_not_offer_says_why_where_the_button_would_be()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactButton).TextContent.Should().Contain("Compact…");
        page.Find(CompactDetail).TextContent.Should().Be(
            "Compact is offered for streams of a known aggregate type; this stream has none.",
            "the fake's default plan is an untyped stream");
        await AssertRefusedAsync(page, context);
    }

    [Theory]
    [InlineData(nameof(CompactionUnavailableReason.Archived), "archived")]
    [InlineData(nameof(CompactionUnavailableReason.AggregateNotRegistered), "single-stream projection")]
    [InlineData(nameof(CompactionUnavailableReason.AggregateAmbiguous), "More than one registered aggregate")]
    [InlineData(nameof(CompactionUnavailableReason.NothingToFold), "nothing to fold")]
    [InlineData(nameof(CompactionUnavailableReason.AggregateHidden), "configured not to show")]
    public async Task Every_reason_a_stream_is_not_offered_has_its_sentence_on_the_page(string reasonName, string fragment)
    {
        var reason = Enum.Parse<CompactionUnavailableReason>(reasonName);
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = CompactionPlan.NotOffered(MartenStoreText.Instance, StreamId, reason);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().Be(StreamCompactionRules.Explain(MartenStoreText.Instance, reason)).And.Contain(fragment);
        await AssertRefusedAsync(page, context);
    }

    [Fact]
    public async Task An_offered_stream_says_what_compacting_does_and_not_why_it_cannot()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().StartWith("Fold this stream into one Compacted<OrderSummary> snapshot");
    }

    [Fact]
    public async Task An_offered_stream_shows_the_section_with_a_live_button()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().Contain("Compacted<OrderSummary>");
        page.Find(CompactDetail).TextContent.Should().NotBe(WritePolicyRefusal.For(StudioCapability.CompactStreams));
    }

    [Fact]
    public async Task With_the_capability_off_the_section_names_the_option_rather_than_offering_a_button()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().Contain("MartenOptions.Capabilities.CompactStreams");
        await AssertRefusedAsync(page, context);
    }

    /// <summary>Disabled and not hidden, the same rule Archive keeps: the studio can, the account may not.</summary>
    [Fact]
    public async Task A_visitor_the_write_policy_refuses_sees_the_button_disabled_and_why()
    {
        using StudioComponentContext context = await ContextAsync(static resource => resource.Capability is null);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().Be(WritePolicyRefusal.For(StudioCapability.CompactStreams));
        await AssertRefusedAsync(page, context);
    }

    /// <summary>
    /// One write at a time: while a compaction runs, Compact… is refused and selecting it opens no dialog, so a second confirm cannot start a second
    /// audited compaction on the same stream, and the first run's end does not clear a flag the second set.
    /// </summary>
    [Fact]
    public async Task Compact_is_refused_while_a_compaction_runs_and_exactly_one_compaction_is_recorded()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.EventData.CompactionGate = gate;

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });

        // Not awaited: the confirm's handler is the compaction, which waits on the gate.
        Task compacting = page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() => page.Find(CompactButton).GetAttribute("aria-disabled").Should().Be("true", "a compaction is running"));
        page.Find(CompactButton + " .ms-menu-item-label").TextContent.Trim().Should().Be("Compacting…");

        await page.Find(CompactButton).ClickAsync(new());
        page.FindAll(".ms-confirm-dialog").Should().BeEmpty("a refused item opens no dialog");

        gate.SetResult();
        await compacting;

        context.EventData.Compactions.Should().Equal(StreamId + "/" + StreamId + "/3");
    }

    /// <summary>A plan whose read failed is still an item: it is drawn, refused, and its second line is the failure.</summary>
    [Fact]
    public async Task A_plan_that_could_not_be_read_is_an_item_whose_second_line_is_the_failure()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        CompactionPlan failed = CompactionPlan.Failed(StreamId, new EventDataError("the compaction read failed: connection refused", null, false));
        context.EventData.CompactionPlans[StreamId] = failed;

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactButton).TextContent.Should().Contain("Compact…");
        page.Find(CompactDetail).TextContent.Should().Be(failed.Explanation).And.Contain("connection refused");
        await AssertRefusedAsync(page, context);
    }

    [Fact]
    public async Task On_a_conjoined_store_with_no_tenant_picked_the_button_waits_for_the_tenant()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream(tenantId: "acme");
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, tenantId: "acme", needsTenant: true);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(CompactDetail).TextContent.Should().Contain("tenant acme");
        await AssertRefusedAsync(page, context);
    }

    /// <summary>
    /// What the dialog says is <see cref="StreamCompactionRules.WhatHappens" />, sentence for sentence - and
    /// the button stays dead until the stream's own id has been typed out.
    /// </summary>
    [Fact]
    public async Task The_dialog_says_what_compaction_does_and_waits_for_the_id()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        CompactionPlan plan = FakeEventDataService.Offered(StreamId, version: 3, tagTables: true);
        context.EventData.CompactionPlans[StreamId] = plan;

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());

        // The accessible name is the native <dialog>'s (1.2-A11Y); the panel inside is only its look.
        IElement dialog = page.Find("dialog.ms-modal");
        dialog.GetAttribute("aria-label").Should().Be("Compact this stream?");
        dialog.QuerySelector(".ms-confirm-dialog").Should().NotBeNull();

        page.FindAll(".ms-compact-fact").Select(static x => x.TextContent)
            .Should().Equal(StreamCompactionRules.WhatHappens(MartenStoreText.Instance, plan));

        // The sentence that stood on the page about what compaction does is the dialog's now.
        string.Join(' ', page.Find(".ms-stream-compact-note").TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries)).Should().Contain("Compaction folds this stream's 3 events into one Compacted<OrderSummary> snapshot")
            .And.Contain("nothing here can undo it.");

        page.Find(ConfirmButton).IsBlocked().Should().BeTrue();

        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = "not-the-id" });
        page.Find(ConfirmButton).IsBlocked().Should().BeTrue();
    }

    /// <summary>
    /// The service checks the typed text again, and that check only means something if the text it gets came
    /// out of the input box - so what reaches the fake is what was typed, trimmed, not the page's copy.
    /// </summary>
    [Fact]
    public async Task What_was_typed_travels_to_the_service()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = "  " + StreamId + " " });
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() => context.EventData.Compactions.Should().Equal(StreamId + "/" + StreamId + "/3"));
    }

    /// <summary>
    /// What runs is bounded by what the dialog described: the plan's version travels with the typed id, so an
    /// event appended while the dialog was open is not folded into something nobody read.
    /// </summary>
    [Fact]
    public async Task The_version_the_dialog_described_travels_to_the_service()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 7);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() => context.EventData.Compactions.Should().Equal(StreamId + "/" + StreamId + "/7"));
    }

    /// <summary>The plan is made from the page's own read of the stream, not a second read of the same row.</summary>
    [Fact]
    public async Task The_plan_is_made_from_the_stream_the_page_already_read()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        StreamState stream = Stream();
        context.EventData.StreamStates[StreamId] = stream;

        Render(context);

        context.EventData.CompactionDescriptions.Should().ContainSingle().Which.Should().BeSameAs(stream);
    }

    [Fact]
    public async Task A_refused_compaction_is_shown_on_the_page_and_not_only_in_a_toast()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);
        context.EventData.MutationFailure = new InvalidOperationException(StreamCompactionRules.TaggedStreamRefused(MartenStoreText.Instance, "mt_event_tag_customer"));

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() =>
            page.Find(".ms-error-alert").TextContent.Should().Contain("mt_event_tag_customer"));
    }

    /// <summary>
    /// B1. A failure after the confirmation can come after a save, so the page reads the stream again rather
    /// than go on showing events that may be gone - and the message stays on screen even when the reloaded
    /// stream is no longer offered for compaction, which is exactly what a compaction that did happen leaves.
    /// </summary>
    [Fact]
    public async Task A_failure_after_the_confirmation_reloads_the_stream_and_keeps_its_message()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);
        context.EventData.MutationFailure = new InvalidOperationException("Nothing was compacted: mt_streams.compacted_version is still 0.");

        IRenderedComponent<StreamDetail> page = Render(context);
        context.EventData.CompactionDescriptions.Should().ContainSingle();

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        context.EventData.CompactionPlans.Remove(StreamId);
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() => context.EventData.CompactionDescriptions.Should().HaveCount(2, "the page read the stream again"));
        page.Find(".ms-error-alert").TextContent.Should().Contain("Nothing was compacted");
        page.Find(CompactDetail).TextContent.Should().Be(
            "Compact is offered for streams of a known aggregate type; this stream has none.",
            "the reloaded stream is not offered, and its result is still shown");
    }

    /// <summary>
    /// What happened is the service's read-back, not "compacted" - on a skipping store it can be a compaction
    /// through an earlier version than the dialog's, and the page says which.
    /// </summary>
    [Fact]
    public async Task A_compaction_shows_what_the_service_read_back()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 5);
        context.EventData.CompactionOutcome =
            "compacted through version 4 into one Compacted<Order> event, not through version 5: version 5 is a skipped event";

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        context.EventData.CompactionPlans.Remove(StreamId);
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() =>
            page.Find(".ms-stream-compact-outcome").TextContent.Should().Be(
                "Stream " + StreamId + " is compacted through version 4 into one Compacted<Order> event, not through version 5: "
                + "version 5 is a skipped event."));
        context.EventData.CompactionDescriptions.Should().HaveCount(2);
        page.FindAll(".ms-error-alert").Should().BeEmpty();
    }

    /// <summary>
    /// A save whose result could not be read back is neither a success nor a refusal: a warning that says
    /// "saved, not confirmed", never the error alert, and the page reloads.
    /// </summary>
    [Fact]
    public async Task A_compaction_that_could_not_be_confirmed_is_a_warning_and_not_an_error()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId);
        context.EventData.MutationFailure = new StreamCompactionUnconfirmedException(
            StreamCompactionRules.Unconfirmed("the stream could not be read back - connection refused"));

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() =>
            page.Find(".ms-stream-compact-unconfirmed").TextContent.Should().StartWith("Compaction was saved, not confirmed"));
        page.Find(".ms-stream-compact-unconfirmed").ClassList.Should().Contain("ms-alert-warning");
        page.FindAll(".ms-error-alert").Should().BeEmpty();
        context.EventData.CompactionDescriptions.Should().HaveCount(2);
    }

    // ------------------------------------------------------------------------------------------------
    // 1.1-CMP: a stream that folds to nothing, said before the click
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Marten 9.57 leaves a stream its own aggregate deleted as it is. The dialog folds the stream through its version when it
    /// opens, says so, and the Compact button stays dead even once the id is typed - its title names the reason.
    /// </summary>
    [Fact]
    public async Task A_stream_that_folds_to_nothing_says_so_and_cannot_be_confirmed()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        context.EventData.CompactionFolds[StreamId] = CompactionFold.ToNothing(3);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());

        page.WaitForAssertion(() => page.Find(".ms-compact-fold-nothing").TextContent.Trim().Should().Be(
            "The events through version 3 fold to no OrderSummary: the stream was deleted by its own aggregate. "
            + "Marten leaves such a stream as it is, so there is nothing to compact."));
        context.EventData.CompactionFoldChecks.Should().Equal(StreamId + "/3");

        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });

        IElement confirm = page.Find(ConfirmButton);
        confirm.IsBlocked().Should().BeTrue("a stream Marten would leave alone is not offered for confirmation");
        confirm.GetAttribute("title").Should().Be(StreamCompactionRules.NothingToCompact(MartenStoreText.Instance, "OrderSummary", 3));
        context.EventData.Compactions.Should().BeEmpty();
    }

    /// <summary>The plan reloads while the dialog is open: a fold answer for another version says nothing about this one.</summary>
    [Fact]
    public async Task A_fold_answer_for_another_version_than_the_dialogs_blocks_nothing()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        context.EventData.CompactionFolds[StreamId] = CompactionFold.ToNothing(2);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });

        context.EventData.CompactionFoldChecks.Should().Equal(StreamId + "/3");
        page.FindAll(".ms-compact-fold").Should().BeEmpty("the answer was for version 2, the dialog is about version 3");
        IElement confirm = page.Find(ConfirmButton);
        confirm.IsBlocked().Should().BeFalse();
        confirm.HasAttribute("title").Should().BeFalse();
    }

    [Fact]
    public async Task A_stream_that_folds_to_an_aggregate_has_no_fold_note_and_a_live_button_once_the_id_is_typed()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });

        page.FindAll(".ms-compact-fold").Should().BeEmpty();
        IElement confirm = page.Find(ConfirmButton);
        confirm.IsBlocked().Should().BeFalse();
        confirm.HasAttribute("title").Should().BeFalse();
    }

    /// <summary>A fold that cannot be run is a sentence, not a refusal: the compaction is still offered and the result says what happened.</summary>
    [Fact]
    public async Task A_fold_that_could_not_be_run_says_so_and_still_offers_the_compaction()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        context.EventData.CompactionFolds[StreamId] = CompactionFold.NotChecked(3, "it took longer than the studio's query timeout of 30 s");

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());

        page.WaitForAssertion(() => page.Find(".ms-compact-fold-unchecked").TextContent.Should()
            .Contain("could not check in advance").And.Contain("30 s").And.Contain("Marten leaves the stream as it is"));

        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        page.Find(ConfirmButton).IsBlocked().Should().BeFalse();
    }

    /// <summary>While the fold runs the button is dead, so a confirmation cannot race the answer.</summary>
    [Fact]
    public async Task The_button_waits_for_the_fold()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        context.EventData.CompactionFoldGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IRenderedComponent<StreamDetail> page = Render(context);

        // Not awaited: the click's handler is the fold, which waits on the gate, and the dialog is already drawn.
        Task opening = page.Find(CompactButton).ClickAsync(new());

        page.WaitForAssertion(() => page.Find(".ms-compact-fold").TextContent.Should().Contain("Checking whether the events through version 3"));
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        page.Find(ConfirmButton).IsBlocked().Should().BeTrue();

        context.EventData.CompactionFoldGate.SetResult();
        await opening;

        page.WaitForAssertion(() =>
        {
            page.FindAll(".ms-compact-fold").Should().BeEmpty();
            page.Find(ConfirmButton).IsBlocked().Should().BeFalse();
        });
    }

    /// <summary>The outcome of a stream Marten left alone is a success with nothing compacted: it is shown as the outcome, not as an error.</summary>
    [Fact]
    public async Task A_compaction_Marten_left_alone_is_shown_as_an_outcome_and_not_an_error()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.CompactionPlans[StreamId] = FakeEventDataService.Offered(StreamId, version: 3);
        context.EventData.CompactionOutcome = StreamCompactionRules.LeftAloneOutcome(MartenStoreText.Instance, "OrderSummary", 3);

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.Find(CompactButton).ClickAsync(new());
        await page.Find(".ms-confirm-dialog input").InputAsync(new() { Value = StreamId });
        await page.Find(ConfirmButton).ClickAsync(new());

        page.WaitForAssertion(() => page.Find(".ms-stream-compact-outcome").TextContent.Should()
            .StartWith("Stream " + StreamId + " is left as it is: nothing was compacted.")
            .And.Contain("fold to no OrderSummary"));
        page.FindAll(".ms-error-alert").Should().BeEmpty();
    }

    // ------------------------------------------------------------------------------------------------
    // Tags on the timeline
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_timeline_event_shows_its_tags_each_linking_to_the_feed_filtered_by_it()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1) with { Tags = [new EventTag("customer", "acme-1")] }], 1, false)
        {
            TagLoad = EventTagLoad.Loaded,
        });

        IRenderedComponent<StreamDetail> page = Render(context);

        IElement chip = page.Find(".ms-event-tag-chip");
        chip.QuerySelector(".ms-event-meta-key")!.TextContent.Should().Be("customer");
        chip.QuerySelector("a")!.GetAttribute("href").Should().Contain("marten/events/feed").And.Contain("tag=customer%3Dacme-1");
        page.FindAll(".ms-event-tags-note").Should().BeEmpty();
    }

    [Fact]
    public async Task Deferred_tags_are_offered_and_loaded_on_request()
    {
        using StudioComponentContext context = await ContextAsync(static _ => true);
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage([FakeEventDataService.Event(1)], 1, false)
        {
            TagLoad = EventTagLoad.Deferred(EventTagText.Deferred("mt_event_tag_customer", 10_000)),
        });
        context.EventData.TagRead = new EventTagRead([new EventTagRow(1, null, new EventTag("customer", "acme-1"))]);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(".ms-event-tags-note").TextContent.Should().Contain("mt_event_tag_customer");
        page.FindAll(".ms-event-tag-chip").Should().BeEmpty("nothing is read until the visitor asks");

        await page.Find(".ms-event-tags-load").ClickAsync(new());

        page.WaitForAssertion(() => page.FindAll(".ms-event-tag-chip").Should().ContainSingle());
        context.EventData.TagReads.Should().ContainSingle().Which.Should().Equal(1L);
        page.FindAll(".ms-event-tags-note").Should().BeEmpty();
    }

    // ------------------------------------------------------------------------------------------------

    private static StreamState Stream(string? tenantId = null) =>
        new(
            StreamId,
            Exists: true,
            "order_summary",
            3,
            new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 14, 9, 0, 0, TimeSpan.Zero),
            false,
            tenantId);

    private static IRenderedComponent<StreamDetail> Render(StudioComponentContext context)
    {
        context.Navigate("studio/marten/events/streams/s?id=" + StreamId);
        return context.Render<StreamDetail>();
    }

    private static async Task<StudioComponentContext> ContextAsync(Func<MartenStoreResource, bool> rule)
    {
        StudioComponentContext context = new();
        context.WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = WritePolicy;
        context.AuthorizationService.Allow(rule);

        await context.ReadyAsync();
        return context;
    }
}
