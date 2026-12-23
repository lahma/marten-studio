using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// A replay the application wants confirmed, on the two pages (#314, D57): the dead letter's page asks for the lines when Replay is pressed, shows them in its dialog and keeps the dialog's Replay blocked until they are there and the box is
/// ticked; the list replays no selection that includes one, and says where to go. The endpoint a row was received at tells it apart from a row of the same type (#315).
/// </summary>
public class WolverineConfirmedReplayPageTests
{
    private const string Why = "it cancels whatever the device runs now";
    private const string Cancel = "Devices.CancelProgram";
    private const string Bar = "[aria-label='Actions on the selected dead letters'] button";

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, ScriptedReplayGate Gate, ScriptedReplayConfirmation Confirmation, RecordingAuditSink Sink) : IDisposable
    {
        public DeadLetterEnvelope Add(string messageType = Cancel, string endpoint = "local://devices/")
        {
            DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: messageType, endpoint: endpoint);
            Letters.Items.Add(letter);

            return letter;
        }

        public IRenderedComponent<WolverineDeadLetter> Open(Guid id)
        {
            Context.Navigate("studio/wolverine/dead-letters/message?id=" + id.ToString("D"));
            IRenderedComponent<WolverineDeadLetter> page = Context.Render<WolverineDeadLetter>();
            page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

            return page;
        }

        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(Action<IServiceCollection>? more = null)
    {
        IMessageStore store = FakeMessageStore.Make("wolverinedb://postgresql/localhost/app/wolverine");
        ScriptedReplayGate gate = new() { Answer = static type => type == Cancel ? WolverineReplayVerdict.Confirm(Why) : WolverineReplayVerdict.Allow() };
        ScriptedReplayConfirmation confirmation = new() { Lines = ["The device runs program 7.", "<b>Started</b> by bob."] };
        RecordingAuditSink sink = new();
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            static options => options.Capabilities = WolverineCapabilities.All(),
            services =>
            {
                services.AddSingleton<IWolverineReplayGate>(gate);
                services.AddSingleton<IWolverineReplayConfirmation>(confirmation);
                services.AddSingleton<IWolverineAuditSink>(sink);
                more?.Invoke(services);
            });

        return new Rig(context, FakeMessageStore.DeadLettersOf(store), gate, confirmation, sink);
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    private static IElement Replay(IRenderedComponent<WolverineDeadLetter> page) => page.FindAll(".ms-page-head-actions button").Single(static x => Text(x) == "Replay");

    private static IElement Confirm(IRenderedComponent<WolverineDeadLetter> page) => page.Find("dialog[open] .ms-btn-primary");

    [Fact]
    public async Task Replay_shows_why_and_the_lines_and_runs_only_once_the_box_is_ticked()
    {
        using Rig rig = MakeRig();
        TaskCompletionSource<IReadOnlyList<string>> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Confirmation.AnswerAsync = (_, _) => answer.Task;
        DeadLetterEnvelope letter = rig.Add();
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(letter.Id);
        Replay(page).HasAttribute("disabled").Should().BeFalse();
        rig.Confirmation.Asked.Should().BeEmpty("the facts may be expensive: they are asked for when Replay is pressed, never when the page is read");

        Task pressed = Replay(page).ClickAsync();

        page.WaitForAssertion(() => Text(page.Find("dialog[open]")).Should().Contain($"The application asks you to check this first: {Why}").And.Contain("Reading what to check…"));
        Confirm(page).HasAttribute("disabled").Should().BeTrue();
        page.FindAll("dialog[open] input[type=checkbox]").Should().BeEmpty();

        answer.SetResult(rig.Confirmation.Lines);
        await pressed;

        IElement lines = page.Find("dialog[open] [role=region]");
        (lines.GetAttribute("aria-label"), lines.GetAttribute("tabindex")).Should().Be(("What to check before the replay", "0"));
        lines.QuerySelectorAll("li").Select(static x => x.TextContent).Should().Equal(["The device runs program 7.", "<b>Started</b> by bob."], "the lines are plain text");
        (Confirm(page).HasAttribute("disabled"), Confirm(page).GetAttribute("title")).Should().Be((true, "Read the lines and tick the box first."));

        await page.Find("dialog[open] input[type=checkbox]").ChangeAsync(true);
        Confirm(page).HasAttribute("disabled").Should().BeFalse();
        await Confirm(page).ClickAsync();

        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be("Marked 1 dead letter for replay.");
        page.FindAll("dialog").Should().BeEmpty();
        rig.Letters.Writes.Should().ContainSingle();
        rig.Sink.Records[^1].Confirmation.Should().Be("The device runs program 7.\n<b>Started</b> by bob.");
    }

    [Fact]
    public async Task Closing_the_dialog_abandons_the_question_and_opening_it_again_starts_over()
    {
        using Rig rig = MakeRig();
        TaskCompletionSource<IReadOnlyList<string>> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken given = default;
        rig.Confirmation.AnswerAsync = (_, token) =>
        {
            given = token;

            return first.Task;
        };
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(rig.Add().Id);
        Task pressed = Replay(page).ClickAsync();
        page.WaitForAssertion(() => rig.Confirmation.Asked.Should().ContainSingle());

        await page.FindAll("dialog[open] button").Single(static x => Text(x) == "Cancel").ClickAsync();
        await pressed;

        given.IsCancellationRequested.Should().BeTrue();
        page.FindAll("dialog").Should().BeEmpty();

        // The answer of the closed dialog arrives late: the dialog that is open now has its own.
        rig.Confirmation.AnswerAsync = null;
        first.SetResult(["stale"]);
        await Replay(page).ClickAsync();
        page.FindAll("dialog[open] li").Select(static x => x.TextContent).Should().Equal(rig.Confirmation.Lines);
        await page.Find("dialog[open] input[type=checkbox]").ChangeAsync(true);
        await page.FindAll("dialog[open] button").Single(static x => Text(x) == "Cancel").ClickAsync();

        await Replay(page).ClickAsync();
        page.Find("dialog[open] input[type=checkbox]").HasAttribute("checked").Should().BeFalse("what was ticked in one dialog confirms nothing in the next");
        Confirm(page).HasAttribute("disabled").Should().BeTrue();
        rig.Letters.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task With_nothing_to_confirm_the_dialog_says_so_and_stays_blocked_and_a_discard_asks_nothing()
    {
        using Rig rig = MakeRig();
        rig.Confirmation.AnswerAsync = static (_, _) => throw new InvalidOperationException("device registry down");
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(rig.Add().Id);

        await Replay(page).ClickAsync();

        Text(page.Find("dialog[open] [role=status]")).Should().Be(WolverineText.CannotConfirm);
        (Confirm(page).HasAttribute("disabled"), Confirm(page).GetAttribute("title")).Should().Be((true, WolverineText.CannotConfirm));
        page.FindAll("dialog[open] input[type=checkbox]").Should().BeEmpty();
        await page.FindAll("dialog[open] button").Single(static x => Text(x) == "Cancel").ClickAsync();

        await page.FindAll(".ms-page-head-actions button").Single(static x => Text(x) == "Discard").ClickAsync();
        Text(page.Find("dialog[open]")).Should().NotContain(Why);
        page.Find("dialog[open] .ms-btn-danger").HasAttribute("disabled").Should().BeFalse();
        rig.Confirmation.Asked.Should().ContainSingle();
    }

    [Fact]
    public async Task A_gate_that_wants_a_confirmation_only_since_the_page_was_read_is_asked_again_and_the_next_press_shows_it()
    {
        using Rig rig = MakeRig();
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Allow();
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(rig.Add().Id);
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Confirm(Why);

        await Replay(page).ClickAsync();
        await Confirm(page).ClickAsync();

        Text(page.Find("[aria-label='Outcome of the last action']")).Should().Be($"Nothing was replayed. The application asks for a check before it replays CancelProgram ({Why}): press Replay again to see it.");
        rig.Letters.Writes.Should().BeEmpty();

        await Replay(page).ClickAsync();
        page.FindAll("dialog[open] li").Should().HaveCount(2);

        // And one that no longer wants it: the dialog is a replay's as any other.
        await page.FindAll("dialog[open] button").Single(static x => Text(x) == "Cancel").ClickAsync();
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Allow();
        await Replay(page).ClickAsync();
        Text(page.Find("dialog[open]")).Should().NotContain(Why);
        await Confirm(page).ClickAsync();
        rig.Letters.Writes.Should().ContainSingle();
        rig.Sink.Records[^1].Confirmation.Should().BeNull();
    }

    [Fact]
    public async Task The_list_replays_no_selection_that_includes_one_to_confirm_and_says_where_to_replay_it()
    {
        using Rig rig = MakeRig();
        rig.Add();
        rig.Add("Orders.PlaceOrder");
        IRenderedComponent<WolverineDeadLetters> page = OpenList(rig);
        (int cancel, int order) = (RowOf(page, "CancelProgram"), RowOf(page, "PlaceOrder"));

        await page.FindAll("tbody input[type=checkbox]")[cancel].ChangeAsync(true);
        await page.FindAll("tbody input[type=checkbox]")[order].ChangeAsync(true);

        IElement replay = page.FindAll(Bar)[0];
        replay.HasAttribute("disabled").Should().BeTrue();
        replay.GetAttribute("title").Should().Be($"The application asks for a check before it replays CancelProgram ({Why}). Open that dead letter and replay it there, on its own.");

        await page.FindAll("tbody input[type=checkbox]")[cancel].ChangeAsync(false);
        page.FindAll(Bar)[0].HasAttribute("disabled").Should().BeFalse("the other rows are not affected once it is deselected");
        rig.Confirmation.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_type_refused_at_one_endpoint_disables_only_the_rows_received_there()
    {
        using Rig rig = MakeRig();
        rig.Add("Orders.Unknown", "local://gone/");
        rig.Add("Orders.Unknown", "kafka://topic/orders");
        rig.Gate.AnswerAsync = static (question, _) => ValueTask.FromResult(question.ReceivedAt == "local://gone/" ? WolverineReplayVerdict.Refuse("no handler takes it") : WolverineReplayVerdict.Allow());
        IRenderedComponent<WolverineDeadLetters> page = OpenList(rig);
        (int gone, int topic) = (RowOf(page, "local://gone/"), RowOf(page, "kafka://topic/orders"));

        await page.FindAll("tbody input[type=checkbox]")[topic].ChangeAsync(true);
        page.FindAll(Bar)[0].HasAttribute("disabled").Should().BeFalse();

        await page.FindAll("tbody input[type=checkbox]")[gone].ChangeAsync(true);
        page.FindAll(Bar)[0].GetAttribute("title").Should().Be("The application's replay policy refuses Unknown from local://gone/ (no handler takes it).");
        rig.Gate.Asked.Select(static x => x.ReceivedAt).Should().BeEquivalentTo("local://gone/", "kafka://topic/orders");
    }

    [Fact]
    public async Task Where_one_id_may_stand_at_several_endpoints_rows_of_two_are_not_offered_together()
    {
        using Rig rig = MakeRig(static services =>
            services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true), oneIdAtSeveralEndpoints: true))));
        DeadLetterEnvelope[] letters = [rig.Add("Orders.PlaceOrder", "queue://billing/"), rig.Add("Orders.PlaceOrder", "queue://devices/")];
        IRenderedComponent<WolverineDeadLetters> page = OpenList(rig);

        await page.FindAll("tbody input[type=checkbox]")[0].ChangeAsync(true);
        page.FindAll(Bar)[0].HasAttribute("disabled").Should().BeFalse();

        await page.FindAll("tbody input[type=checkbox]")[1].ChangeAsync(true);
        page.FindAll(Bar)[0].GetAttribute("title").Should().Be(WolverineText.ReplayOneEndpointHint);
        page.FindAll(Bar)[1].HasAttribute("disabled").Should().BeFalse("no gate judges a discard");

        // Rows of one endpoint are written there and nowhere else.
        await page.FindAll("tbody input[type=checkbox]")[1].ChangeAsync(false);
        await page.FindAll(Bar)[1].ClickAsync();
        await page.Find("dialog[open] .ms-btn-danger").ClickAsync();
        page.WaitForAssertion(() => rig.Letters.Writes.Should().ContainSingle());
        rig.Letters.Writes[0].Query.ReceivedAt.Should().Be(letters.Single(x => x.Id == rig.Letters.Writes[0].Query.MessageIds.Single()).ReceivedAt);
    }

    [Fact]
    public async Task After_a_discard_nobody_can_say_the_end_of_the_page_says_when_it_shows_the_same_message_at_another_endpoint()
    {
        ScriptedWriteHook hook = new()
        {
            Behaviour = static async (_, next, token) =>
            {
                await next(token);

                throw new InvalidOperationException("the audit failed");
            },
        };
        using Rig rig = MakeRig(services =>
        {
            services.AddSingleton<IWolverineWriteHook>(hook);
            services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true), oneIdAtSeveralEndpoints: true)));
        });
        DeadLetterEnvelope billing = rig.Add("Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(billing.Id);

        await page.FindAll(".ms-page-head-actions button").Single(static x => Text(x) == "Discard").ClickAsync();
        await page.Find("dialog[open] .ms-btn-danger").ClickAsync();

        page.WaitForAssertion(() => page.Find("[role=status]").TextContent.Should().Contain("may have been undone").And.Contain(WolverineText.AnotherEndpointShown));
        rig.Letters.Items.Should().ContainSingle().Which.ReceivedAt.Should().Be("queue://devices/");
    }

    [Fact]
    public async Task A_discard_from_the_page_never_reaches_the_same_messages_dead_letter_at_another_endpoint()
    {
        using Rig rig = MakeRig(static services =>
            services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true), oneIdAtSeveralEndpoints: true))));
        DeadLetterEnvelope shown = rig.Add("Orders.PlaceOrder", "queue://billing/");
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(shown.Id);

        // The database answers the next read of the id with the other row, as PostgreSQL may once a replay has rewritten the first.
        rig.Letters.Items.Insert(0, FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: shown.Id));
        await page.FindAll(".ms-page-head-actions button").Single(static x => Text(x) == "Discard").ClickAsync();
        await page.Find("dialog[open] .ms-btn-danger").ClickAsync();

        page.WaitForAssertion(() => page.Find("[role=status]").TextContent.Should().Contain(WolverineText.WriteAnotherEndpoint));
        rig.Letters.Items.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_discard_nobody_can_say_the_end_of_the_page_reads_what_is_there(bool kept)
    {
        ScriptedWriteHook hook = new();
        using Rig rig = MakeRig(services => services.AddSingleton<IWolverineWriteHook>(hook));
        DeadLetterEnvelope letter = rig.Add("Orders.PlaceOrder");
        hook.Behaviour = async (_, next, token) =>
        {
            await next(token);

            if (!kept)
            {
                // What a transaction that was rolled back leaves.
                rig.Letters.Items.Add(letter);
            }

            throw new InvalidOperationException("the audit failed");
        };
        IRenderedComponent<WolverineDeadLetter> page = rig.Open(letter.Id);

        await page.FindAll(".ms-page-head-actions button").Single(static x => Text(x) == "Discard").ClickAsync();
        await page.Find("dialog[open] .ms-btn-danger").ClickAsync();

        page.WaitForAssertion(() =>
        {
            page.FindAll("dialog[open]").Should().BeEmpty();
            page.Find("[role=status]").TextContent.Should().Contain("may have been undone");
            page.FindAll(".ms-page-head-actions button").Any(static x => Text(x) == "Discard").Should().Be(!kept);
        });
    }

    private static IRenderedComponent<WolverineDeadLetters> OpenList(Rig rig)
    {
        rig.Context.Navigate("studio/wolverine/dead-letters");
        IRenderedComponent<WolverineDeadLetters> page = rig.Context.Render<WolverineDeadLetters>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
        DeadLetterListPage.WaitForKeys(rig.Context, page);

        return page;
    }

    private static int RowOf(IRenderedComponent<WolverineDeadLetters> page, string text) =>
        page.FindAll("tbody tr").ToList().FindIndex(x => x.TextContent.Contains(text, StringComparison.Ordinal));
}
