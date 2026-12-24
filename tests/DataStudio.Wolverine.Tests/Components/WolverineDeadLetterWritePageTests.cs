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
/// Replay and discard on the two pages (D55 rule 5, D4, D57): one dead letter's actions (neutral buttons, disabled with a note that names the option, never hidden), the list's checkboxes and its selection bar, the
/// dialogs (one primary for a replay's confirming button, the danger style only on a discard's), the one sentence of the outcome where the action was, and the circuit's zone in the time boxes. The pages
/// only hide or disable: the service's refusals are in <c>WolverineDeadLetterWritesTests</c>.
/// </summary>
public class WolverineDeadLetterWritePageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    /// <summary>A store that is exclusively the tenant <c>red</c>'s.</summary>
    private const string Red = "wolverinedb://postgresql/localhost/red/wolverine";

    private sealed class NoAgent : IWolverineDurabilityParts
    {
        public bool RunsDurabilityAgent => false;
    }

    private static (WolverineShellContext Context, FakeDeadLetters Letters) Rig(bool replay = true, bool discard = true, bool readOnly = false, bool noAgent = false, bool policy = false, bool redsOwn = false)
    {
        IMessageStore store = redsOwn ? FakeMessageStore.Make(Red, MessageStoreRole.Tenant, "red") : FakeMessageStore.Make(Main);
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

    /// <summary>The open confirmation, waited for: a test that holds the write open cannot await the click that starts it.</summary>
    private static IElement Dialog<T>(IRenderedComponent<T> page) where T : Microsoft.AspNetCore.Components.IComponent => page.WaitForElement("dialog[open]");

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
    public async Task Replay_opens_a_dialog_whose_confirming_button_is_the_one_primary_and_that_says_what_a_replay_is_and_cancel_leaves_everything()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        await Button(page, "Replay").ClickAsync();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay this dead letter?");
        Text(dialog).Should().Contain("Replay marks this dead letter for replay.").And.Contain("moves it back to the inbox").And.Contain("run it again").And.Contain("The studio sends nothing and runs no handler.").And.NotContain("durability agent, so");
        Text(dialog).Should().NotContain("dead letters", "the dialog of one dead letter speaks of one");
        dialog.QuerySelectorAll(".ms-btn-primary").Should().ContainSingle().Which.TextContent.Should().Be("Replay");
        dialog.QuerySelectorAll(".ms-btn-danger").Should().BeEmpty();
        dialog.QuerySelector("button[data-ms-dialog-focus]")!.TextContent.Should().Be("Cancel", "Cancel takes the focus");

        await dialog.QuerySelectorAll("button").Single(static x => x.TextContent == "Cancel").ClickAsync();

        page.FindAll("dialog").Should().BeEmpty();
        letters.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_replay_in_an_application_that_runs_no_durability_agent_says_the_dead_letters_stay_marked_until_one_runs()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(noAgent: true);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        await Button(page, "Replay").ClickAsync();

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
    public async Task Discard_opens_a_dialog_whose_confirming_button_is_the_only_danger_styled_button_on_the_page()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        await Button(page, "Discard").ClickAsync();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Discard this dead letter?");
        Text(dialog).Should().Contain("Discarding deletes this dead letter from the message store. It cannot be undone.").And.NotContain("dead letters", "the dialog of one dead letter speaks of one");
        dialog.GetAttribute("role").Should().Be("alertdialog");
        page.FindAll(".ms-btn-danger").Should().ContainSingle().Which.TextContent.Should().Be("Discard");
        page.FindAll(".ms-btn-primary").Should().BeEmpty();
    }

    [Fact]
    public async Task Confirming_a_replay_asks_the_service_and_the_outcome_is_one_sentence_where_the_action_was()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        await Button(page, "Replay").ClickAsync();

        await Dialog(page).QuerySelector(".ms-btn-primary")!.ClickAsync();

        page.WaitForAssertion(() => page.Find("[aria-label='Outcome of the last action']").TextContent.Trim().Should().Be("Marked 1 dead letter for replay."));
        letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(letter.Id);
        page.FindAll("dialog").Should().BeEmpty();
        page.Find(".ms-page-identity").TextContent.Should().Contain("marked for replay");
    }

    [Fact]
    public async Task Confirming_a_discard_says_it_is_gone_with_a_link_to_the_list()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        await Button(page, "Discard").ClickAsync();

        await Dialog(page).QuerySelector(".ms-btn-danger")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[data-ms-main]")).Should().Contain("This dead letter was discarded."));
        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Discarded 1 dead letter.");
        page.Find("[data-ms-main] a").TextContent.Should().Be("Dead letter queue");
        letters.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task A_write_the_policy_refuses_after_the_page_drew_it_enabled_is_said_in_one_sentence_and_changes_nothing()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(policy: true);
        using WolverineShellContext owner = context;
        context.Options.WriteAuthorizationPolicy = "write";
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        // The host's answer changes between the page's question and the click: the service's question is the real one.
        context.Authorization.Allow(static (policy, _) => policy == "stores");
        await Button(page, "Discard").ClickAsync();

        await Dialog(page).QuerySelector(".ms-btn-danger")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be(WolverineText.WriteNotFound));
        letters.Writes.Should().BeEmpty();
        letters.Items.Should().ContainSingle();
    }

    /// <summary>A visitor the write policy lets use <paramref name="allowed" /> and nothing else; every store and dead letter is theirs to read.</summary>
    private static (WolverineShellContext Context, FakeDeadLetters Letters) RigFor(params string[] allowed)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(policy: true);
        context.Options.WriteAuthorizationPolicy = "write";
        context.Authorization.Allow((policy, resource) => policy == "stores" || allowed.Contains(resource.Capability, StringComparer.Ordinal));

        return (context, letters);
    }

    /// <summary>What the page's own questions left behind: no write in the audit entries and no refusal in the log. The opening of a dead letter is the one entry a page may leave.</summary>
    private static void NothingWasAuditedAsAWrite(WolverineShellContext context)
    {
        context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().NotContain(static x => x.Capability != null || x.Outcome != StudioActionOutcome.Succeeded, "asking up front is no attempt");
        context.Log.Entries.Should().NotContain(static x => x.EventId.Id == 9702 || x.EventId.Id == 9703);
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("ReplayDeadLetters", false, true)]
    [InlineData("DiscardDeadLetters", true, false)]
    public void An_action_the_write_policy_refuses_the_visitor_is_drawn_disabled_with_a_note_about_their_account_and_asking_is_not_audited(string? allowed, bool replayRefused, bool discardRefused)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigFor(allowed is null ? [] : [allowed]);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: "red");
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().Be(replayRefused);
        Button(page, "Replay").GetAttribute("title").Should().Be(replayRefused ? "Your account may not replay dead letters here." : null);
        Button(page, "Discard").HasAttribute("disabled").Should().Be(discardRefused);
        Button(page, "Discard").GetAttribute("title").Should().Be(discardRefused ? "Your account may not discard dead letters here." : null);
        string[] expected =
        [
            .. replayRefused ? new[] { "Your account may not replay dead letters here." } : [],
            .. discardRefused ? new[] { "Your account may not discard dead letters here." } : [],
        ];
        page.FindAll(".ms-page-head-actions .ms-hint-popover").Select(Text).Should().Equal(expected, "the reason is beside the button too, for a visitor with no pointer, and it names no store, tenant or option");
        context.Authorization.Calls.Where(static x => x.Policy == "write").Select(static x => x.Resource).Should().Equal(
            [new WolverineStoreResource(Main, "red", "ReplayDeadLetters"), new WolverineStoreResource(Main, "red", "DiscardDeadLetters")],
            "the question is the one the service asks: the dead letter's own tenant, each capability by its name");
        NothingWasAuditedAsAWrite(context);
    }

    /// <summary>A visitor whose policies answer for the tenant <c>red</c> alone, in the store that is exclusively red's.</summary>
    private static (WolverineShellContext Context, FakeDeadLetters Letters) RigForRed()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(policy: true, redsOwn: true);
        context.Options.WriteAuthorizationPolicy = "write";
        context.Authorization.Allow(static resource => resource.TenantId == "red");

        return (context, letters);
    }

    private static readonly string RedsAddress = "mstore=" + Uri.EscapeDataString(Red) + "&mtenant=red";

    [Fact]
    public void A_visitor_with_access_to_one_tenant_may_act_on_a_dead_letter_of_the_store_that_is_that_tenants_own()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigForRed();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        context.Navigate("studio/wolverine/dead-letters/message?" + RedsAddress + "&id=" + letter.Id.ToString("D"));
        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();
        page.WaitForAssertion(() => page.FindAll(".ms-page-head-actions button").Select(Text).Should().Contain("Replay"));

        Button(page, "Replay").HasAttribute("disabled").Should().BeFalse();
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse();
        context.Authorization.Calls.Where(static x => x.Policy == "write").Select(static x => x.Resource).Should().Equal(
            [new WolverineStoreResource(Red, "red", "ReplayDeadLetters"), new WolverineStoreResource(Red, "red", "DiscardDeadLetters")],
            "a dead letter with no tenant of its own is the store's one tenant's");
    }

    [Fact]
    public async Task A_confirmation_closes_when_the_page_goes_on_to_another_dead_letter()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope first = FakeDeadLetters.Letter(messageType: "Orders.First");
        DeadLetterEnvelope second = FakeDeadLetters.Letter(messageType: "Orders.Second");
        letters.Items.AddRange([first, second]);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, first.Id);
        await Button(page, "Discard").ClickAsync();
        Dialog(page).Should().NotBeNull();
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        letters.Before = () => read.Task;

        context.Navigate("studio/wolverine/dead-letters/message?id=" + second.Id.ToString("D"));

        page.WaitForAssertion(() => page.FindAll("dialog").Should().BeEmpty("it asked about the first, and the address is the second's while that one is read"));
        read.SetResult();
        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Second"));
        page.FindAll("dialog").Should().BeEmpty();
    }

    /// <summary>
    /// The visitor goes on while the first dead letter is still being read: the first is drawn, with live buttons, while the second is read, and a confirmation opened then would confirm the second.
    /// </summary>
    [Fact]
    public async Task A_confirmation_closes_when_a_load_that_waited_for_another_lands_under_it()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope first = FakeDeadLetters.Letter(messageType: "Orders.First");
        DeadLetterEnvelope second = FakeDeadLetters.Letter(messageType: "Orders.Second");
        letters.Items.AddRange([first, second]);
        TaskCompletionSource readFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource readSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        letters.Before = () => letters.Lookups[^1] == first.Id ? readFirst.Task : readSecond.Task;
        context.Navigate("studio/wolverine/dead-letters/message?id=" + first.Id.ToString("D"));
        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();
        Polling.Until(() => letters.Lookups.Count == 1, "the first read to start");
        context.Navigate("studio/wolverine/dead-letters/message?id=" + second.Id.ToString("D"));

        readFirst.SetResult();
        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.First"));
        Polling.Until(() => letters.Lookups.Count == 2, "the second read to start");
        await Button(page, "Discard").ClickAsync();
        Text(Dialog(page)).Should().Contain(first.Id.ToString("D"));
        readSecond.SetResult();

        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Second"));
        page.FindAll("dialog").Should().BeEmpty("a confirmation of the first must never discard the second");
        letters.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Discard", "Discarded 1 dead letter.")]
    [InlineData("Replay", "Marked 1 dead letter for replay.")]
    public async Task A_write_that_ends_after_the_page_went_on_to_another_dead_letter_leaves_that_one_on_the_page(string action, string outcome)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope first = FakeDeadLetters.Letter(messageType: "Orders.First");
        DeadLetterEnvelope second = FakeDeadLetters.Letter(messageType: "Orders.Second");
        letters.Items.AddRange([first, second]);
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        letters.BeforeWrite = () => written.Task;
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, first.Id);
        await Button(page, action).ClickAsync();
        Task confirmed = Dialog(page).QuerySelector(".ms-btn-primary, .ms-btn-danger")!.ClickAsync();
        Polling.Until(() => letters.Writes.Count == 1, "the write to start");

        context.Navigate("studio/wolverine/dead-letters/message?id=" + second.Id.ToString("D"));
        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Second"));
        written.SetResult();
        await confirmed;

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be(outcome));
        page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Second");
        page.FindAll(".ms-chip").Should().NotContain(static x => x.TextContent == WolverineText.ChipReplayable, "the second was not marked");
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void A_dead_letter_opened_after_a_refused_one_on_the_same_page_has_its_own_answer()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigFor();
        using WolverineShellContext owner = context;
        context.Authorization.Allow(static (policy, resource) => policy == "stores" || resource.TenantId == "blue");
        DeadLetterEnvelope red = FakeDeadLetters.Letter(messageType: "Orders.Red", tenant: "red");
        DeadLetterEnvelope blue = FakeDeadLetters.Letter(messageType: "Orders.Blue", tenant: "blue");
        letters.Items.AddRange([red, blue]);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, red.Id);
        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue();

        context.Navigate("studio/wolverine/dead-letters/message?id=" + blue.Id.ToString("D"));

        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Blue"));
        Button(page, "Replay").HasAttribute("disabled").Should().BeFalse();
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void A_capability_that_is_off_asks_no_write_policy_and_its_note_still_names_the_option()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(replay: false, policy: true);
        using WolverineShellContext owner = context;
        context.Options.WriteAuthorizationPolicy = "write";
        context.Authorization.Allow(static (policy, _) => policy == "stores");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").GetAttribute("title").Should().Contain("WolverineModuleOptions.Capabilities.ReplayDeadLetters");
        Button(page, "Discard").GetAttribute("title").Should().Be(WolverineText.DiscardRefusedByPolicy);
        context.Authorization.Calls.Where(static x => x.Policy == "write").Should().ContainSingle().Which.Resource.Capability.Should().Be("DiscardDeadLetters");
    }

    [Fact]
    public void An_archived_dead_letter_tells_a_refused_visitor_about_their_account_and_not_to_restore_it()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigFor();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = Archived();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").GetAttribute("title").Should().Be(WolverineText.ReplayRefusedByPolicy, "restoring it would not let this visitor replay it");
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_lists_only_write_is_on_the_rows_selected_so_its_header_offers_none_and_with_both_capabilities_off_there_is_no_checkbox(bool on)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(on, on);
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "T"), FakeDeadLetters.Letter(messageType: "T")]);

        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?type=T");

        page.FindAll("tbody input[type=checkbox]").Should().HaveCount(on ? 2 : 0);
        page.FindAll(".ms-page-head-actions button").Select(Text).Should().Equal("Refresh", "About this page");
        page.FindAll(".ms-menu-item").Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("ReplayDeadLetters", false, true)]
    [InlineData("DiscardDeadLetters", true, false)]
    public async Task The_selection_bar_draws_what_the_write_policy_refuses_the_visitor_disabled_with_a_note_about_their_account_and_asking_is_not_audited(string? allowed, bool replayRefused, bool discardRefused)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigFor(allowed is null ? [] : [allowed]);
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A", tenant: "red"), FakeDeadLetters.Letter(messageType: "B")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);

        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);

        IElement bar = page.Find("[aria-label='Actions on the selected dead letters']");
        IElement[] buttons = [.. bar.QuerySelectorAll("button.ms-btn")];
        buttons.Select(Text).Should().Equal("Replay selected (1)", "Discard selected (1)");
        buttons.Select(static x => x.HasAttribute("disabled")).Should().Equal(replayRefused, discardRefused);
        buttons.Select(static x => x.GetAttribute("title")).Should().Equal(
            replayRefused ? "Your account may not replay dead letters here." : null,
            discardRefused ? "Your account may not discard dead letters here." : null);
        bar.QuerySelectorAll(".ms-hint-popover").Select(Text).Should().Equal(buttons.Select(static x => x.GetAttribute("title")).OfType<string>(), "the reason is beside the button too");
        context.Authorization.Calls.Where(static x => x.Policy == "write").Select(static x => x.Resource).Should().Equal(
            [new WolverineStoreResource(Main, null, "ReplayDeadLetters"), new WolverineStoreResource(Main, null, "DiscardDeadLetters")],
            "the question is the one the service asks for selected rows, once per read of the list and never per row");
        NothingWasAuditedAsAWrite(context);
    }

    [Fact]
    public async Task A_visitor_with_access_to_one_tenant_may_act_on_the_rows_of_the_store_that_is_that_tenants_own()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigForRed();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?" + RedsAddress);

        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);

        page.FindAll("[aria-label='Actions on the selected dead letters'] button.ms-btn").Select(static x => x.HasAttribute("disabled")).Should().Equal(false, false);
        context.Authorization.Calls.Where(static x => x.Policy == "write").Select(static x => x.Resource).Should().Equal(
            [new WolverineStoreResource(Red, "red", "ReplayDeadLetters"), new WolverineStoreResource(Red, "red", "DiscardDeadLetters")],
            "the rows are asked about with the access the list's own read found");
    }

    [Fact]
    public async Task A_confirmation_closes_when_the_list_goes_on_to_another_view()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);
        await page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Discard", StringComparison.Ordinal)).ClickAsync();
        Dialog(page).Should().NotBeNull();
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        letters.Before = () => read.Task;

        context.Navigate("studio/wolverine/dead-letters?type=B");

        page.WaitForAssertion(() => page.FindAll("dialog").Should().BeEmpty("it asked about rows of the other view, and the address is this one's while it is read"));
        read.SetResult();
        page.WaitForAssertion(() => page.FindAll("tbody tr").Should().ContainSingle());
        page.FindAll("dialog").Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("?group=type")]
    public void A_list_with_nothing_to_select_asks_no_write_policy(string query)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = RigFor();
        using WolverineShellContext owner = context;

        if (query.Length > 0)
        {
            letters.Items.Add(FakeDeadLetters.Letter());
        }

        OpenList(context, query);

        context.Authorization.Calls.Should().NotContain(static x => x.Policy == "write");
    }

    [Fact]
    public async Task Selecting_rows_shows_the_bar_and_the_header_checkbox_selects_the_page()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B"), FakeDeadLetters.Letter(messageType: "C")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);

        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("nothing is selected");
        page.FindAll("tbody input[type=checkbox]").Should().HaveCount(3);

        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);

        IElement bar = page.Find("[aria-label='Actions on the selected dead letters']");
        bar.QuerySelectorAll("button").Select(Text).Should().Equal("Replay selected (1)", "Discard selected (1)");
        bar.QuerySelectorAll("button").Should().OnlyContain(static x => x.ClassList.Contains("ms-btn") && !x.ClassList.Contains("ms-btn-danger") && !x.ClassList.Contains("ms-btn-primary"));

        await page.Find("thead input[type=checkbox]").ChangeAsync(true);

        page.FindAll("tbody input[type=checkbox]").Should().OnlyContain(static x => x.HasAttribute("checked"));
        page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button").Select(Text).First().Should().Be("Replay selected (3)");
    }

    [Fact]
    public async Task Replaying_the_selected_rows_sends_their_ids_and_the_list_reloads_with_the_outcome_where_the_bar_was()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope[] rows = [FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B"), FakeDeadLetters.Letter(messageType: "C")];
        letters.Items.AddRange(rows);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);
        await page.FindAll("tbody input[type=checkbox]")[2].ChangeAsync(true);

        await page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal)).ClickAsync();

        IElement dialog = Dialog(page);
        dialog.GetAttribute("role").Should().Be("dialog", "a replay can be repeated, so it is no alert");
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay 2 selected dead letters?");
        dialog.QuerySelectorAll(".ms-btn-primary").Should().ContainSingle();
        await dialog.QuerySelector(".ms-btn-primary")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 2 dead letters for replay."));
        letters.Writes.Select(static x => x.Operation).Should().Equal("Replay");
        letters.Writes.Single().Query.MessageIds.Should().BeEquivalentTo([rows[0].Id, rows[2].Id]);
        page.WaitForAssertion(() => page.FindAll("tbody tr").Count(static x => !x.TextContent.Contains("marked for replay", StringComparison.Ordinal)).Should().Be(1));
        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("the selection was cleared");
    }

    [Fact]
    public async Task Discarding_the_selected_rows_is_an_alert_with_a_danger_button_that_discards_those_rows_and_no_other()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope[] rows = [FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B"), FakeDeadLetters.Letter(messageType: "C")];
        letters.Items.AddRange(rows);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);
        await page.FindAll("tbody input[type=checkbox]")[2].ChangeAsync(true);

        await page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Discard", StringComparison.Ordinal)).ClickAsync();

        IElement dialog = Dialog(page);
        dialog.GetAttribute("role").Should().Be("alertdialog", "a discard cannot be undone");
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Discard 2 selected dead letters?");
        dialog.QuerySelectorAll(".ms-btn-primary").Should().BeEmpty();
        dialog.QuerySelectorAll(".ms-btn-danger").Should().ContainSingle();
        await dialog.QuerySelector(".ms-btn-danger")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Discarded 2 dead letters."));
        letters.Writes.Select(static x => x.Operation).Should().Equal("Discard");
        letters.Writes.Single().Query.MessageIds.Should().BeEquivalentTo([rows[0].Id, rows[2].Id]);
        letters.Items.Should().ContainSingle().Which.Id.Should().Be(rows[1].Id);
        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("the selection was cleared");
    }

    [Fact]
    public async Task Discarding_one_dead_letter_is_a_plain_danger_confirmation_with_no_phrase_to_type()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        await Button(page, "Discard").ClickAsync();

        IElement dialog = Dialog(page);
        dialog.GetAttribute("role").Should().Be("alertdialog");
        dialog.QuerySelector("#ms-confirm-input").Should().BeNull();
        dialog.QuerySelectorAll(".ms-btn-danger").Should().ContainSingle();
    }

    [Fact]
    public async Task A_write_that_may_have_run_says_so_in_one_sentence_and_the_list_reloads()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.Options.QueryTimeout = TimeSpan.FromMilliseconds(200);
        letters.Items.Add(FakeDeadLetters.Letter());
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);
        letters.BeforeWrite = static () => new TaskCompletionSource().Task;
        int queries = letters.Queries.Count;
        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);

        await page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal)).ClickAsync();
        await Dialog(page).QuerySelector(".ms-btn-primary")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Replaying may have run: the store did not answer, so it is not known whether it changed the dead letters."), TimeSpan.FromSeconds(10));
        page.WaitForAssertion(() => letters.Queries.Count.Should().BeGreaterThan(queries), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task The_time_boxes_read_the_circuits_zone_and_the_address_stays_utc_with_a_z()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(false, false);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());
        context.Services.GetRequiredService<StudioPreferences>().SelectedTimeZoneId = "Europe/Helsinki";

        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?from=2026-12-01T08%3A00Z");

        page.FindAll("form label").Select(static x => x.TextContent).Should().Contain(["Failed from (Europe/Helsinki)", "Failed until (Europe/Helsinki)"]);
        page.Find("#ms-wdl-from").GetAttribute("value").Should().Be("2026-12-01T10:00", "08:00 UTC is 10:00 in Helsinki in December");

        await page.Find("#ms-wdl-to").ChangeAsync("2026-12-02T12:00");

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
    public async Task Replay_selected_counts_only_the_unarchived_rows_says_how_many_archived_ones_it_skips_and_sends_the_archived_ones_as_such()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope open = FakeDeadLetters.Letter(messageType: "Open.One");
        DeadLetterEnvelope shelved = Archived();
        DeadLetterEnvelope another = Archived("Archived.Two");
        letters.Items.AddRange([open, shelved, another]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=any");
        await page.Find("thead input[type=checkbox]").ChangeAsync(true);

        IElement[] buttons = [.. page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button")];

        buttons.Select(Text).Should().Equal(["Replay selected (1)", "Discard selected (3)"], "an archived row is counted by a discard and not by a replay");
        buttons[0].HasAttribute("disabled").Should().BeFalse();

        await buttons[0].ClickAsync();

        IElement dialog = Dialog(page);
        dialog.QuerySelector("h3")!.TextContent.Should().Be("Replay 1 selected dead letters?");
        Text(dialog).Should().Contain("2 selected dead letters are archived and are left out");
        await dialog.QuerySelector(".ms-btn-primary")!.ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 1 dead letter for replay."));
        letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(open.Id);
    }

    [Fact]
    public async Task Replay_selected_is_disabled_with_the_reason_when_every_selected_row_is_archived_and_a_discard_of_them_is_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([Archived(), Archived("Archived.Two")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?archived=only");
        await page.Find("thead input[type=checkbox]").ChangeAsync(true);

        IElement[] buttons = [.. page.Find("[aria-label='Actions on the selected dead letters']").QuerySelectorAll("button.ms-btn")];

        buttons.Select(Text).Should().Equal("Replay selected (0)", "Discard selected (2)");
        buttons[0].HasAttribute("disabled").Should().BeTrue();
        buttons[1].HasAttribute("disabled").Should().BeFalse();
        page.Find("[aria-label='Actions on the selected dead letters'] .ms-hint").TextContent.Should().Contain("Archived dead letters are left out of a replay");
    }
}
