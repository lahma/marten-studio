using AngleSharp.Dom;

using Bunit;

using DataStudio.Services;
using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// Replay and discard on the two pages (D55 rule 5, D4, D57): one dead letter's actions (neutral buttons, disabled with a note that names the option, never hidden), the list's checkboxes, its selection bar and its menu of the
/// rare actions, the dialogs (one primary for a replay's confirming button, the danger style only on a discard's), the one sentence of the outcome where the action was, and the circuit's zone in the time boxes. The pages
/// only hide or disable: the service's refusals are in <c>WolverineDeadLetterWritesTests</c>.
/// </summary>
public class WolverineDeadLetterWritePageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private sealed class NoAgent : IWolverineDurabilityParts
    {
        public bool RunsDurabilityAgent => false;
    }

    private static (WolverineShellContext Context, FakeDeadLetters Letters) Rig(bool replay = true, bool discard = true, bool readOnly = false, bool noAgent = false, bool policy = false)
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            options =>
            {
                options.Capabilities = new WolverineCapabilities { ReplayDeadLetters = replay, DiscardDeadLetters = discard };
                options.ReadOnly = readOnly;

                if (policy)
                {
                    options.StoreAuthorizationPolicy = "stores";
                }
            },
            noAgent ? static services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts, NoAgent>()) : null);

        return (context, letters);
    }

    private static IRenderedComponent<WolverineDeadLetter> OpenOne(WolverineShellContext context, Guid id)
    {
        context.Navigate("studio/wolverine/dead-letters/message?id=" + id.ToString("D"));
        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static IRenderedComponent<WolverineDeadLetters> OpenList(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/dead-letters" + query);
        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        // The keys read lands after the list and draws the page again: an interaction starts after it, never across it.
        DeadLetterListPage.WaitForKeys(context, page);

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    private static IElement Button(IRenderedComponent<WolverineDeadLetter> page, string label) =>
        page.FindAll(".ms-page-head-actions button").Single(x => Text(x) == label);

    private static IElement Dialog<T>(IRenderedComponent<T> page) where T : Microsoft.AspNetCore.Components.IComponent => page.Find("dialog[open]");

    // ---------------------------------------------------------------------------------------------------------------------------------- one dead letter

    [Fact]
    public void Replay_and_discard_are_neutral_buttons_among_the_headers_actions_and_neither_is_primary_or_danger()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        foreach (string label in new[] { "Replay", "Discard" })
        {
            IElement button = Button(page, label);
            button.HasAttribute("disabled").Should().BeFalse();
            button.ClassList.Should().Contain("ms-btn").And.NotContain("ms-btn-primary").And.NotContain("ms-btn-danger");
        }

        page.FindAll("dialog").Should().BeEmpty("a dialog is rendered only while it is open");
        page.FindAll(".ms-hint").Should().BeEmpty("no note: nothing is off");
    }

    [Theory]
    [InlineData(false, false, "WolverineModuleOptions.Capabilities.ReplayDeadLetters", "WolverineModuleOptions.Capabilities.DiscardDeadLetters")]
    [InlineData(true, true, "WolverineModuleOptions.ReadOnly", "WolverineModuleOptions.ReadOnly")]
    public void An_action_whose_capability_is_off_is_drawn_disabled_with_a_note_that_names_the_option_never_hidden(bool on, bool readOnly, string replayOption, string discardOption)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(on, on, readOnly);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue();
        Button(page, "Discard").HasAttribute("disabled").Should().BeTrue();
        string[] notes = [.. page.FindAll(".ms-hint-popover").Select(Text)];
        notes.Should().HaveCount(2);
        notes[0].Should().Contain(replayOption);
        notes[1].Should().Contain(discardOption);
        page.FindAll(".ms-hint-button").Select(static x => x.GetAttribute("aria-label")).Should().Equal("About Replay", "About Discard");
    }

    [Fact]
    public void Replay_opens_a_dialog_whose_confirming_button_is_the_one_primary_and_that_says_what_a_replay_is_and_cancel_leaves_everything()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").Click();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay this dead letter?");
        Text(dialog).Should().Contain("Replay marks this dead letter for replay.").And.Contain("moves it back to the inbox").And.Contain("run it again").And.Contain("The studio sends nothing and runs no handler.").And.NotContain("durability agent, so");
        Text(dialog).Should().NotContain("dead letters", "the dialog of one dead letter speaks of one");
        dialog.QuerySelectorAll(".ms-button-primary").Should().ContainSingle().Which.TextContent.Should().Be("Replay");
        dialog.QuerySelectorAll(".ms-button-danger").Should().BeEmpty();
        dialog.QuerySelector("button[data-ms-dialog-focus]")!.TextContent.Should().Be("Cancel", "Cancel takes the focus");

        dialog.QuerySelectorAll("button").Single(static x => x.TextContent == "Cancel").Click();

        page.FindAll("dialog").Should().BeEmpty();
        letters.Writes.Should().BeEmpty();
    }

    [Fact]
    public void A_replay_in_an_application_that_runs_no_durability_agent_says_the_dead_letters_stay_marked_until_one_runs()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(noAgent: true);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").Click();

        Text(Dialog(page)).Should().Contain(WolverineText.NoDurabilityAgentOne).And.Contain("so the dead letter stays marked for replay until an agent runs.");
    }

    [Fact]
    public void Replay_is_off_on_a_dead_letter_already_marked_for_replay_with_the_reason_in_its_title_and_discard_is_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope marked = FakeDeadLetters.Letter(replayable: true);
        DeadLetterEnvelope unmarked = FakeDeadLetters.Letter(replayable: false);
        letters.Items.AddRange([marked, unmarked]);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, marked.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue();
        Button(page, "Replay").GetAttribute("title").Should().Be("This dead letter is already marked for replay.");
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse();
        page.Find(".ms-page-head-actions").TextContent.Should().Contain("This dead letter is already marked for replay.", "the reason is beside the button, as the other disabled reasons are");

        IRenderedComponent<WolverineDeadLetter> other = OpenOne(context, unmarked.Id);

        Button(other, "Replay").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Discard_opens_a_dialog_whose_confirming_button_is_the_only_danger_styled_button_on_the_page()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Discard").Click();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Discard this dead letter?");
        Text(dialog).Should().Contain("Discarding deletes this dead letter from the message store. It cannot be undone.").And.NotContain("dead letters", "the dialog of one dead letter speaks of one");
        dialog.GetAttribute("role").Should().Be("alertdialog");
        page.FindAll(".ms-button-danger, .ms-btn-danger").Should().ContainSingle().Which.TextContent.Should().Be("Discard");
        page.FindAll(".ms-button-primary, .ms-btn-primary").Should().BeEmpty();
    }

    [Fact]
    public void Confirming_a_replay_asks_the_service_and_the_outcome_is_one_sentence_where_the_action_was()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        Button(page, "Replay").Click();

        Dialog(page).QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => page.Find("[aria-label='Outcome of the last action']").TextContent.Trim().Should().Be("Marked 1 dead letter for replay."));
        letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(letter.Id);
        page.FindAll("dialog").Should().BeEmpty();
        page.Find(".ms-page-identity").TextContent.Should().Contain("marked for replay");
    }

    [Fact]
    public void Confirming_a_discard_says_it_is_gone_with_a_link_to_the_list()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        Button(page, "Discard").Click();

        Dialog(page).QuerySelector(".ms-button-danger")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[data-ms-main]")).Should().Contain("This dead letter was discarded."));
        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Discarded 1 dead letter.");
        page.Find("[data-ms-main] a").TextContent.Should().Be("Dead letter queue");
        letters.Items.Should().BeEmpty();
    }

    [Fact]
    public void A_write_the_policy_refuses_is_said_in_one_sentence_and_changes_nothing()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(policy: true);
        using WolverineShellContext owner = context;
        context.Options.WriteAuthorizationPolicy = "write";
        context.Authorization.Allow((policy, _) => policy == "stores");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        Button(page, "Discard").Click();

        Dialog(page).QuerySelector(".ms-button-danger")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be(WolverineText.WriteNotFound));
        letters.Writes.Should().BeEmpty();
        letters.Items.Should().ContainSingle();
    }

    [Fact]
    public void A_long_exception_message_folds_to_one_line_and_opens_whole()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(exceptionMessage: "first line\nsecond line of the message");
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        IElement fold = page.Find("aside details.ms-line-disclosure-datum");
        fold.TextContent.Should().Contain("first line").And.Contain("second line of the message");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- the list

    [Fact]
    public void With_both_capabilities_off_the_list_has_no_checkboxes_and_the_menus_items_are_drawn_disabled_with_their_reason()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(false, false);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());

        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);

        page.FindAll("input[type=checkbox]").Should().BeEmpty();
        IElement[] items = [.. page.FindAll(".ms-menu-item")];
        items.Select(Text).Should().Equal(
            "Replay all matching…Not enabled. A host turns it on with WolverineModuleOptions.Capabilities.ReplayDeadLetters = true.",
            "Discard all matching…Not enabled. A host turns it on with WolverineModuleOptions.Capabilities.DiscardDeadLetters = true.");
        items.Should().OnlyContain(static x => x.GetAttribute("aria-disabled") == "true");

        items[0].Click();
        page.FindAll("dialog").Should().BeEmpty("a disabled item does nothing");
    }

    [Fact]
    public void Selecting_rows_shows_the_bar_and_the_header_checkbox_selects_the_page()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B"), FakeDeadLetters.Letter(messageType: "C")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);

        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("nothing is selected");
        page.FindAll("tbody input[type=checkbox]").Should().HaveCount(3);

        page.FindAll("tbody input[type=checkbox]")[0].Change(true);

        IElement bar = page.Find("[aria-label='Actions on the selected dead letters']");
        bar.QuerySelectorAll("button").Select(Text).Should().Equal("Replay selected (1)", "Discard selected (1)");
        bar.QuerySelectorAll("button").Should().OnlyContain(static x => x.ClassList.Contains("ms-btn") && !x.ClassList.Contains("ms-btn-danger") && !x.ClassList.Contains("ms-btn-primary"));

        page.Find("thead input[type=checkbox]").Change(true);

        page.FindAll("tbody input[type=checkbox]").Should().OnlyContain(static x => x.HasAttribute("checked"));
        page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button").Select(Text).First().Should().Be("Replay selected (3)");
    }

    [Fact]
    public void Replaying_the_selected_rows_sends_their_ids_and_the_list_reloads_with_the_outcome_where_the_bar_was()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope[] rows = [FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B"), FakeDeadLetters.Letter(messageType: "C")];
        letters.Items.AddRange(rows);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        page.FindAll("tbody input[type=checkbox]")[0].Change(true);
        page.FindAll("tbody input[type=checkbox]")[2].Change(true);

        page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal)).Click();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay 2 selected dead letters?");
        dialog.QuerySelectorAll(".ms-button-primary").Should().ContainSingle();
        dialog.QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 2 dead letters for replay."));
        letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().BeEquivalentTo([rows[0].Id, rows[2].Id]);
        page.WaitForAssertion(() => page.FindAll("tbody tr").Count(static x => !x.TextContent.Contains("marked for replay", StringComparison.Ordinal)).Should().Be(1));
        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("the selection was cleared");
    }

    [Fact]
    public void Discarding_all_matching_names_the_store_the_filter_and_the_count_and_only_the_confirming_button_is_danger()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "U")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?type=T");

        page.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Discard all matching", StringComparison.Ordinal)).Click();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Discard all matching dead letters?");
        Text(dialog).Should().Contain("Message store: app/wolverine.").And.Contain("Filter: message type T.").And.Contain("Matching when you opened this: 2 dead letters.").And.Contain("It cannot be undone.");
        page.FindAll(".ms-button-danger").Should().ContainSingle();
        page.FindAll(".ms-btn-danger, .ms-button-primary, .ms-btn-primary").Should().BeEmpty();
        dialog.GetAttribute("role").Should().Be("alertdialog", "a discard cannot be undone");

        // It cannot be undone, so the count is typed: the confirming button does nothing until the phrase matches.
        Text(dialog).Should().Contain("Type discard 2 to confirm.");
        dialog.QuerySelector(".ms-button-danger")!.Click();
        letters.Writes.Should().BeEmpty();
        page.Find("#ms-confirm-input").Input("discard 3");
        page.Find(".ms-button-danger").Click();
        letters.Writes.Should().BeEmpty("a wrong count is no confirmation");
        page.Find("#ms-confirm-input").Input("discard 2");
        page.Find(".ms-button-danger").Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Discarded 2 dead letters."));
        letters.Items.Select(static x => x.MessageType).Should().Equal("U");
    }

    [Fact]
    public void Discarding_one_dead_letter_is_a_plain_danger_confirmation_with_no_phrase_to_type()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Discard").Click();

        IElement dialog = Dialog(page);
        dialog.GetAttribute("role").Should().Be("alertdialog");
        dialog.QuerySelector("#ms-confirm-input").Should().BeNull();
        dialog.QuerySelectorAll(".ms-button-danger").Should().ContainSingle();
    }

    [Fact]
    public void A_replay_is_a_dialog_not_an_alert_and_the_archived_only_view_does_not_offer_to_replay_all_matching()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope archived = FakeDeadLetters.Letter();
        archived.ArchivedAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        letters.Items.Add(archived);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=only");

        IElement replayAll = page.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Replay all matching", StringComparison.Ordinal));

        replayAll.GetAttribute("aria-disabled").Should().Be("true");
        Text(replayAll).Should().Contain("Archived dead letters are left out of a replay: restore them first");
        replayAll.Click();
        page.FindAll("dialog").Should().BeEmpty("a disabled item does nothing");
        page.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Discard all matching", StringComparison.Ordinal)).GetAttribute("aria-disabled").Should().NotBe("true", "a discard's statement honours the filter");
    }

    [Fact]
    public void Replaying_all_matching_under_the_archived_any_view_confirms_the_unarchived_count_and_says_archived_ones_are_skipped()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope archived = FakeDeadLetters.Letter();
        archived.ArchivedAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        letters.Items.AddRange([archived, FakeDeadLetters.Letter(), FakeDeadLetters.Letter()]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=any");

        page.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Replay all matching", StringComparison.Ordinal)).Click();

        IElement dialog = Dialog(page);
        dialog.GetAttribute("role").Should().Be("dialog");
        Text(dialog).Should().Contain("Matching when you opened this: 2 dead letters.").And.Contain("Archived dead letters are left out of a replay: the count is of the dead letters that are not archived.");
        dialog.QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 2 dead letters for replay."));
    }

    [Fact]
    public void A_write_that_may_have_run_says_so_in_one_sentence_and_the_list_reloads()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.Options.QueryTimeout = TimeSpan.FromMilliseconds(200);
        letters.Items.Add(FakeDeadLetters.Letter());
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        letters.BeforeWrite = static () => new TaskCompletionSource().Task;
        int queries = letters.Queries.Count;
        page.FindAll("tbody input[type=checkbox]")[0].Change(true);

        page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal)).Click();
        Dialog(page).QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Replaying may have run: the store did not answer, so it is not known whether it changed the dead letters."), TimeSpan.FromSeconds(10));
        page.WaitForAssertion(() => letters.Queries.Count.Should().BeGreaterThan(queries), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void When_the_matching_count_changed_after_the_dialog_opened_nothing_is_written_and_the_page_says_how_many_there_are_now()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(), FakeDeadLetters.Letter()]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        page.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Replay all matching", StringComparison.Ordinal)).Click();
        letters.Items.Add(FakeDeadLetters.Letter());

        Dialog(page).QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should()
            .Be("The matching dead letters changed since you confirmed: 3 now, 2 confirmed. Review them and confirm again."));
        letters.Writes.Should().BeEmpty();
        Text(page.Find(".ms-fact-line")).Should().Contain("3 dead letters", "the list reloaded to the count now");
    }

    [Fact]
    public void The_time_boxes_read_the_circuits_zone_and_the_address_stays_utc_with_a_z()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(false, false);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());
        context.Services.GetRequiredService<StudioPreferences>().SelectedTimeZoneId = "Europe/Helsinki";

        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?from=2026-12-01T08%3A00Z");

        page.FindAll("form label").Select(static x => x.TextContent).Should().Contain(["Failed from (Europe/Helsinki)", "Failed until (Europe/Helsinki)"]);
        page.Find("#ms-wdl-from").GetAttribute("value").Should().Be("2026-12-01T10:00", "08:00 UTC is 10:00 in Helsinki in December");

        page.Find("#ms-wdl-to").Change("2026-12-02T12:00");

        context.CurrentUri.Should().Contain("from=2026-12-01T08%3A00Z").And.Contain("to=2026-12-02T10%3A00Z");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- WM-7 follow-up: a replay keys on the row, not the filter

    private static DeadLetterEnvelope Archived(string messageType = "Archived.One")
    {
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: messageType);
        letter.ArchivedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

        return letter;
    }

    [Fact]
    public void An_archived_dead_letters_replay_is_drawn_disabled_with_the_reason_and_its_discard_is_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = Archived();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue("Wolverine skips an archived dead letter by id and marks nothing");
        page.Find(".ms-page-head-actions .ms-hint").TextContent.Should().Contain("This dead letter is archived").And.Contain("restore it first");
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Replay_selected_counts_only_the_unarchived_rows_says_how_many_archived_ones_it_skips_and_sends_the_archived_ones_as_such()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope open = FakeDeadLetters.Letter(messageType: "Open.One");
        DeadLetterEnvelope shelved = Archived();
        DeadLetterEnvelope another = Archived("Archived.Two");
        letters.Items.AddRange([open, shelved, another]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=any");
        page.Find("thead input[type=checkbox]").Change(true);

        IElement[] buttons = [.. page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button")];

        buttons.Select(Text).Should().Equal(["Replay selected (1)", "Discard selected (3)"], "an archived row is counted by a discard and not by a replay");
        buttons[0].HasAttribute("disabled").Should().BeFalse();

        buttons[0].Click();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay 1 selected dead letters?");
        Text(dialog).Should().Contain("2 selected dead letters are archived and are left out");
        dialog.QuerySelector(".ms-button-primary")!.Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 1 dead letter for replay."));
        letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(open.Id);
    }

    [Fact]
    public void Replay_selected_is_disabled_with_the_reason_when_every_selected_row_is_archived_and_a_discard_of_them_is_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([Archived(), Archived("Archived.Two")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=only");
        page.Find("thead input[type=checkbox]").Change(true);

        IElement[] buttons = [.. page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button.ms-btn")];

        buttons.Select(Text).Should().Equal("Replay selected (0)", "Discard selected (2)");
        buttons[0].HasAttribute("disabled").Should().BeTrue();
        buttons[1].HasAttribute("disabled").Should().BeFalse();
        page.Find("[aria-label='Actions on the selected dead letters'] .ms-hint").TextContent.Should().Contain("Archived dead letters are left out of a replay");
    }

    [Fact]
    public void Discarding_all_matching_after_a_short_name_was_replaced_writes_the_full_key_and_on_a_view_that_lists_candidates_the_typed_name_and_never_a_suggestion()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "One.Namespace.OnlyHere"), FakeDeadLetters.Letter(messageType: "One.Namespace.OnlyHere"), FakeDeadLetters.Letter(messageType: "A.Both"), FakeDeadLetters.Letter(messageType: "B.Both")]);

        // One key ends the short name: the address and the box hold the full key, and the write is of that key.
        IRenderedComponent<WolverineDeadLetters> single = OpenList(context, "?type=OnlyHere");
        single.WaitForAssertion(() => single.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
        single.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Discard all matching", StringComparison.Ordinal)).Click();
        single.Find("#ms-confirm-input").Input("discard 2");
        single.Find(".ms-button-danger").Click();

        single.WaitForAssertion(() => letters.Writes.Should().ContainSingle());
        letters.Writes[0].Query.MessageType.Should().Be("One.Namespace.OnlyHere");

        // Several keys end it: they are listed, and a write of the view is of the text in the address, not of a key the page suggested.
        IRenderedComponent<WolverineDeadLetters> several = OpenList(context, "?type=Both");
        several.FindAll("ul.ms-wm-suggestions a").Should().HaveCount(2);
        several.FindAll(".ms-menu-item").Single(static x => x.TextContent.StartsWith("Discard all matching", StringComparison.Ordinal)).Click();
        several.Find("#ms-confirm-input").Input("discard 0");
        several.Find(".ms-button-danger").Click();

        several.WaitForAssertion(() => letters.Writes.Should().HaveCount(2));
        letters.Writes[1].Query.MessageType.Should().Be("Both");
        letters.Items.Select(static x => x.MessageType).Should().BeEquivalentTo("A.Both", "B.Both");
    }
}
