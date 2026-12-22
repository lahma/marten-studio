using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// The host's replay gate and audit sink on the two pages (#254, D57): the page asks the gates up front, once per read, for the message types it shows, and draws Replay disabled, with the reason as its title, for a type one refuses (a gate
/// that throws reads as refused); the service's own question, before a replay runs, is the real one, and its refusal and an audit sink's failure are each one sentence where the action was.
/// </summary>
public class WolverineHostPolicyPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Why = "it calls the payment provider";

    private static (WolverineShellContext Context, FakeDeadLetters Letters, ScriptedReplayGate Gate, RecordingAuditSink Sink) Rig()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        ScriptedReplayGate gate = new() { Answer = static type => type == "Payments.ChargeCard" ? WolverineReplayVerdict.Refuse(Why) : WolverineReplayVerdict.Allow() };
        RecordingAuditSink sink = new();
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            static options => options.Capabilities = WolverineCapabilities.All(),
            services =>
            {
                services.AddSingleton<IWolverineReplayGate>(gate);
                services.AddSingleton<IWolverineAuditSink>(sink);
            });

        return (context, letters, gate, sink);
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

    [Fact]
    public void Replay_is_disabled_for_a_message_type_a_gate_refuses_with_the_reason_as_its_title_and_discard_is_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope refused = FakeDeadLetters.Letter(messageType: "Payments.ChargeCard");
        DeadLetterEnvelope allowed = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        letters.Items.AddRange([refused, allowed]);

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, refused.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue();
        Button(page, "Replay").GetAttribute("title").Should().Be($"The application's replay policy refuses ChargeCard ({Why}).");
        page.Find(".ms-page-head-actions").TextContent.Should().Contain(Why, "the reason is beside the button, as the other disabled reasons are");
        Button(page, "Discard").HasAttribute("disabled").Should().BeFalse("a discard is never gated");
        WolverineReplayQuestion asked = gate.Asked.Should().ContainSingle("asked once per page read").Which;
        (asked.MessageType, asked.Resource.TenantId, asked.Resource.Capability).Should().Be(("Payments.ChargeCard", null, "ReplayDeadLetters"));

        Button(OpenOne(context, allowed.Id), "Replay").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void A_visitor_the_write_policy_refuses_is_told_so_and_no_gate_is_asked_as_the_service_would_not()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;
        context.Options.WriteAuthorizationPolicy = "write";
        context.Authorization.Allow(static resource => resource.Capability != "ReplayDeadLetters");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Payments.ChargeCard");
        letters.Items.Add(letter);

        Button(OpenOne(context, letter.Id), "Replay").GetAttribute("title").Should().Be(WolverineText.ReplayRefusedByPolicy);

        IRenderedComponent<WolverineDeadLetters> list = OpenList(context);
        list.FindAll("tbody input[type=checkbox]")[0].Change(true);
        list.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal)).GetAttribute("title").Should().Be(WolverineText.ReplayRefusedByPolicy);
        gate.Asked.Should().BeEmpty();
    }

    [Fact]
    public void A_gate_that_throws_reads_as_refused_on_the_page_and_the_page_writes_no_9706()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        letters.Items.Add(letter);
        gate.Answer = static _ => throw new InvalidOperationException("down");

        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        Button(page, "Replay").HasAttribute("disabled").Should().BeTrue();
        Button(page, "Replay").GetAttribute("title").Should().Contain(WolverineText.ReplayGateFailedReason);
        context.Log.Entries.Should().NotContain(static x => x.EventId.Id == 9706, "the page asks on every read, and the service's own question is the one that is written");
    }

    [Fact]
    public void Replay_selected_is_disabled_when_the_selection_holds_a_type_a_gate_refuses_and_only_for_it()
    {
        (WolverineShellContext context, FakeDeadLetters letters, _, _) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder"), FakeDeadLetters.Letter(messageType: "Payments.ChargeCard")]);
        IRenderedComponent<WolverineDeadLetters> page = OpenList(context);

        // A selection of the allowed row replays; one that adds the refused row does not.
        IReadOnlyList<IElement> boxes = page.FindAll("tbody input[type=checkbox]");
        string[] rows = [.. page.FindAll("tbody tr").Select(static x => x.TextContent)];
        int allowedAt = rows.ToList().FindIndex(static x => x.Contains("PlaceOrder", StringComparison.Ordinal));
        int refusedAt = rows.ToList().FindIndex(static x => x.Contains("ChargeCard", StringComparison.Ordinal));

        boxes[allowedAt].Change(true);
        IElement replay = page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal));
        replay.HasAttribute("disabled").Should().BeFalse();

        page.FindAll("tbody input[type=checkbox]")[refusedAt].Change(true);
        replay = page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Replay", StringComparison.Ordinal));
        replay.HasAttribute("disabled").Should().BeTrue();
        replay.GetAttribute("title").Should().Contain("ChargeCard").And.Contain(Why);
        page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Discard", StringComparison.Ordinal)).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void The_audit_notice_of_one_opening_is_not_kept_when_the_same_page_opens_another_dead_letter()
    {
        (WolverineShellContext context, FakeDeadLetters letters, _, RecordingAuditSink sink) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope first = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        DeadLetterEnvelope second = FakeDeadLetters.Letter(messageType: "Orders.Cancel");
        letters.Items.AddRange([first, second]);
        sink.Behaviour = static () => throw new InvalidOperationException("audit store down");
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, first.Id);
        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be(WolverineText.AuditRecordFailed);

        // The sink recovers, and the same component is taken to another dead letter: its opening was recorded, so it says nothing.
        sink.Behaviour = null;
        context.Navigate("studio/wolverine/dead-letters/message?id=" + second.Id.ToString("D"));

        page.WaitForAssertion(() => page.Find(".ms-detail-type").TextContent.Should().Contain("Orders.Cancel"));
        page.FindAll("[aria-label='Outcome of the last action']").Should().BeEmpty("the notice was about the first opening");
    }

    [Fact]
    public void A_page_with_no_rows_and_no_groups_asks_no_gate_even_for_a_type_the_filter_names()
    {
        (WolverineShellContext context, _, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;

        OpenList(context, "?type=Payments.ChargeCard");

        gate.Asked.Should().BeEmpty();
    }

    [Fact]
    public void A_grouped_view_asks_no_gate_because_nothing_in_it_can_be_replayed()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "Payments.ChargeCard"), FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder")]);

        IRenderedComponent<WolverineDeadLetters> page = OpenList(context, "?group=type");

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(2, "the groups are drawn");
        gate.Asked.Should().BeEmpty();
    }

    /// <summary>
    /// A load that waited for an earlier one runs while the page is visible: until the last of its answers is in, the page keeps the rows and the answers it has.
    /// </summary>
    [Fact]
    public void The_list_keeps_its_rows_until_the_answers_for_the_next_ones_are_in()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, _) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "Orders.First"), FakeDeadLetters.Letter(messageType: "Payments.ChargeCard")]);
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        letters.Before = () => read.Task;
        gate.AnswerAsync = async (question, _) =>
        {
            if (question.MessageType == "Payments.ChargeCard")
            {
                await answered.Task;
            }

            return gate.Answer(question.MessageType);
        };
        context.Navigate("studio/wolverine/dead-letters?type=Orders.First");
        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();
        Polling.Until(() => letters.Queries.Count == 1, "the first read to start");
        context.Navigate("studio/wolverine/dead-letters?type=Payments.ChargeCard");

        read.SetResult();
        Polling.Until(() => gate.Asked.Any(static x => x.MessageType == "Payments.ChargeCard"), "the second load to ask the gate");
        page.WaitForAssertion(() => page.FindAll("tbody input[type=checkbox]").Should().ContainSingle());
        page.Find("tbody input[type=checkbox]").Change(true);

        page.Find("tbody").TextContent.Should().Contain("First").And.NotContain("ChargeCard", "its answers are not in, so its row would be drawn with those of the other view");

        // Waited for: a load is under way, and bUnit's Change and Click only queue the event.
        page.WaitForElement("[aria-label='Actions on the selected dead letters']");
        page.FindAll("[aria-label='Actions on the selected dead letters'] button").Single(static x => x.TextContent.StartsWith("Discard", StringComparison.Ordinal)).Click();
        page.WaitForElement("dialog[open]");
        answered.SetResult();

        page.WaitForAssertion(() => page.Find("tbody").TextContent.Should().Contain("ChargeCard"));
        page.FindAll("dialog").Should().BeEmpty("a confirmation opened over the rows of the other view closes with them");
        page.FindAll("[aria-label='Actions on the selected dead letters']").Should().BeEmpty("what was selected is not on the page any more");
        DeadLetterListPage.WaitForKeys(context, page);
        page.Find("tbody input[type=checkbox]").Change(true);
        page.WaitForElement("[aria-label='Actions on the selected dead letters'] button.ms-btn").GetAttribute("title").Should().Contain(Why);
    }

    [Fact]
    public void A_replay_a_gate_refuses_after_the_page_drew_it_enabled_is_one_sentence_naming_the_type_and_the_reason_and_writes_nothing()
    {
        (WolverineShellContext context, FakeDeadLetters letters, ScriptedReplayGate gate, RecordingAuditSink sink) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        letters.Items.Add(letter);
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);
        Button(page, "Replay").HasAttribute("disabled").Should().BeFalse();

        // The host's policy changes between the page's question and the click: the service's question is the real one.
        gate.Answer = static _ => WolverineReplayVerdict.Refuse(Why);
        Button(page, "Replay").Click();
        page.Find("dialog[open] .ms-btn-primary").Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be($"Nothing was replayed: the application's replay policy refuses PlaceOrder ({Why})."));
        letters.Writes.Should().BeEmpty();
        sink.Records.Select(static x => (x.Action, x.Outcome)).Should().Equal((WolverineAuditAction.Open, WolverineAuditOutcome.Succeeded), (WolverineAuditAction.Replay, WolverineAuditOutcome.Refused));
    }

    [Fact]
    public void A_replay_that_ran_when_the_audit_sink_failed_says_both_in_one_sentence()
    {
        (WolverineShellContext context, FakeDeadLetters letters, _, RecordingAuditSink sink) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        letters.Items.Add(letter);
        sink.Behaviour = static () => throw new InvalidOperationException("audit store down");
        IRenderedComponent<WolverineDeadLetter> page = OpenOne(context, letter.Id);

        // Opening the dead letter was told to the failing sink too: it did not hide the page, and the page says once that the record could not be written.
        sink.Records.Should().ContainSingle().Which.Action.Should().Be(WolverineAuditAction.Open);
        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be(WolverineText.AuditRecordFailed);
        Button(page, "Replay").Click();
        page.Find("dialog[open] .ms-btn-primary").Click();

        page.WaitForAssertion(() => Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 1 dead letter for replay. The application's audit record could not be written."));
        letters.Writes.Should().ContainSingle();
    }
}
