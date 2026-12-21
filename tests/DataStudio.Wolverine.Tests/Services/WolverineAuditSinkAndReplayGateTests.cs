using System.Security.Claims;

using DataStudio.Marten.Tests.Support;
using DataStudio.Services;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The host's own audit sink and replay gate (#254, D57): a sink is told once per replay, discard and opening, in every outcome, and one that fails never undoes or hides the write; a gate is asked once per distinct message type a replay
/// would touch before Wolverine is called, every gate must allow every type, one that throws refuses, and a discard is never asked of one. With neither registered nothing changes.
/// </summary>
public class WolverineAuditSinkAndReplayGateTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, WolverineStoreEntry Entry, WolverineDeadLetterWrites Writes, RecordingAuditSink Sink, ScriptedReplayGate Gate) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(bool sink = true, bool gate = true, Action<WolverineModuleOptions>? configure = null, Action<IServiceCollection>? more = null)
    {
        IMessageStore store = FakeMessageStore.Make(Main, MessageStoreRole.Main, []);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        RecordingAuditSink recording = new();
        ScriptedReplayGate scripted = new();
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            options =>
            {
                options.Capabilities = WolverineCapabilities.All();
                configure?.Invoke(options);
            },
            services =>
            {
                if (sink)
                {
                    services.AddSingleton<IWolverineAuditSink>(recording);
                }

                if (gate)
                {
                    services.AddSingleton<IWolverineReplayGate>(scripted);
                }

                more?.Invoke(services);
            });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, letters, entry, context.Services.GetRequiredService<WolverineDeadLetterWrites>(), recording, scripted);
    }

    private static Task<WolverineWriteResult> One(Rig rig, WolverineCapability capability, Guid id) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfOne(capability, rig.Entry.Store, id), TestContext.Current.CancellationToken);

    private static Task<WolverineWriteResult> Selected(Rig rig, WolverineCapability capability, params Guid[] ids) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfSelected(capability, rig.Entry.Store, ids), TestContext.Current.CancellationToken);

    private static Task<WolverineWriteResult> Matching(Rig rig, WolverineCapability capability, string query, int confirmed) =>
        rig.Writes.WriteAsync(WolverineWriteRequest.OfMatching(capability, rig.Entry.Store, WolverineDeadLetterFilter.FromAddress("https://host/studio/wolverine/dead-letters" + query), confirmed), TestContext.Current.CancellationToken);

    private static string[] LogLines(Rig rig, int id) => [.. rig.Context.Log.Entries.Where(x => x.EventId.Id == id).Select(static x => x.Message)];

    // ---------------------------------------------------------------------------------------------------------------------------------- the audit sink

    [Fact]
    public async Task A_sink_is_told_once_per_outcome_with_who_what_where_and_how_it_ended()
    {
        using Rig rig = MakeRig(gate: false);
        rig.Context.AuthenticationState.SignIn("alice");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", exceptionMessage: "secret-exception", body: "{\"card\":\"secret-body\"}");
        rig.Letters.Items.Add(letter);

        // Succeeded: one dead letter replayed.
        (await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Succeeded.Should().BeTrue();

        // Succeeded: a filtered set discarded; the filter in words and the count confirmed travel with it.
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Cancel"));
        (await Matching(rig, WolverineCapability.DiscardDeadLetters, "?type=Orders.Cancel", 1)).Succeeded.Should().BeTrue();

        // NotRun: nothing was named.
        (await Selected(rig, WolverineCapability.ReplayDeadLetters)).Status.Should().Be(WolverineWriteStatus.Rejected);

        // Failed: the server refused the statement.
        DeadLetterEnvelope other = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(other);
        rig.Letters.BeforeWrite = () => throw new FakeDbException("23505", new InvalidOperationException("secret-detail"));
        (await Selected(rig, WolverineCapability.ReplayDeadLetters, other.Id)).Status.Should().Be(WolverineWriteStatus.Failed);

        // Unknown: the statement did not answer in time.
        rig.Context.Options.QueryTimeout = TimeSpan.FromMilliseconds(200);
        rig.Letters.BeforeWrite = static () => new TaskCompletionSource().Task;
        (await Selected(rig, WolverineCapability.DiscardDeadLetters, other.Id)).Status.Should().Be(WolverineWriteStatus.Unknown);
        rig.Letters.BeforeWrite = null;
        rig.Context.Options.QueryTimeout = TimeSpan.FromSeconds(30);

        // Opened.
        WolverineOpening opening = await rig.Context.Services.GetRequiredService<WolverineDeadLettersService>().ShowAsync(rig.Entry, other.Id.ToString(), TestContext.Current.CancellationToken);
        opening.Status.Should().Be(WolverineOpeningStatus.Found);

        IReadOnlyList<WolverineAuditRecord> records = rig.Sink.Records;
        records.Select(static x => (x.Action, x.Target, x.Outcome)).Should().Equal(
            (WolverineAuditAction.Replay, WolverineAuditTarget.One, WolverineAuditOutcome.Succeeded),
            (WolverineAuditAction.Discard, WolverineAuditTarget.Filter, WolverineAuditOutcome.Succeeded),
            (WolverineAuditAction.Replay, WolverineAuditTarget.Selected, WolverineAuditOutcome.NotRun),
            (WolverineAuditAction.Replay, WolverineAuditTarget.Selected, WolverineAuditOutcome.Failed),
            (WolverineAuditAction.Discard, WolverineAuditTarget.Selected, WolverineAuditOutcome.Unknown),
            (WolverineAuditAction.Open, WolverineAuditTarget.One, WolverineAuditOutcome.Succeeded));

        // The Activity ring tells it as the sink does (#288): a write the studio's own checks did not run is refused, a write that was tried and did not finish or whose answer is unknown failed.
        rig.Context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Reverse().Select(static x => x.Outcome).Should().Equal(
            StudioActionOutcome.Succeeded,
            StudioActionOutcome.Succeeded,
            StudioActionOutcome.Refused,
            StudioActionOutcome.Failed,
            StudioActionOutcome.Failed,
            StudioActionOutcome.Succeeded);

        WolverineAuditRecord replayed = records[0];
        replayed.User.Identity!.Name.Should().Be("alice");
        replayed.Resource.Should().Be(new WolverineStoreResource(rig.Entry.Store, null, "ReplayDeadLetters"));
        replayed.Ids.Should().Equal(letter.Id);
        (replayed.Filter, replayed.Confirmed, replayed.Affected, replayed.Reason).Should().Be((null, null, 1, null), "a success has no reason");
        replayed.At.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        WolverineAuditRecord discarded = records[1];
        discarded.Ids.Should().BeEmpty();
        (discarded.Confirmed, discarded.Affected).Should().Be((1, 1));
        discarded.Filter.Should().Contain("Orders.Cancel");
        discarded.Resource.Capability.Should().Be("DiscardDeadLetters");

        // The reason of an outcome that is not a success is a sentence for a person: what the ring says, and null when nothing went wrong.
        records[2].Affected.Should().BeNull();
        records[2].Reason.Should().Be(WolverineText.AuditNothingRun);
        records[3].Ids.Should().Equal(other.Id);
        records[3].Reason.Should().Be("Replaying failed: Failed.");
        records[4].Reason.Should().StartWith("Discarding may have run");
        records[5].Resource.Capability.Should().BeNull("an opening uses no capability");
        records[5].Ids.Should().Equal(other.Id);
        records[5].Reason.Should().BeNull();

        // Nothing of a body, a header or an exception message is in any record.
        string everything = string.Join('|', records.Select(static x => x.ToString()));
        everything.Should().NotContain("secret");
    }

    [Fact]
    public async Task A_sink_that_throws_or_runs_out_of_time_does_not_skip_the_next_sink_undo_the_write_or_hide_it()
    {
        using Rig rig = MakeRig(gate: false, configure: static options => options.QueryTimeout = TimeSpan.FromSeconds(1), more: static services => services.AddSingleton<IWolverineAuditSink, SecondAuditSink>());
        rig.Sink.Behaviour = static () => throw new InvalidOperationException("the audit database is down");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Done, "the write cannot be taken back");
        result.AuditFailed.Should().BeTrue();
        result.Sentence.Should().Be("Marked 1 dead letter for replay. The application's audit record could not be written.");
        rig.Letters.Writes.Should().ContainSingle();
        rig.Letters.Items.Single().Replayable.Should().BeTrue();
        rig.Context.Services.GetServices<IWolverineAuditSink>().OfType<SecondAuditSink>().Single().Records.Should().ContainSingle("the next sink is told whatever the first one did");

        LogEntryExpectation(rig, "RecordingAuditSink", "Replay", 1);

        // A sink that never answers is a failure at the query timeout, and the page's sentence says so.
        rig.Sink.Behaviour = static () => new TaskCompletionSource().Task;
        DeadLetterEnvelope second = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(second);

        WolverineWriteResult slow = await Selected(rig, WolverineCapability.DiscardDeadLetters, second.Id);

        slow.Status.Should().Be(WolverineWriteStatus.Done);
        slow.Sentence.Should().EndWith("The application's audit record could not be written.");
        LogEntryExpectation(rig, "RecordingAuditSink", "Discard", 2);
    }

    private static void LogEntryExpectation(Rig rig, string sink, string action, int count)
    {
        CapturedLogEntry[] entries = [.. rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9705)];
        entries.Should().HaveCount(count);
        entries[^1].Level.Should().Be(LogLevel.Error);
        entries[^1].Message.Should().Contain(sink).And.Contain(action).And.Contain(rig.Entry.Store);
    }

    [Fact]
    public async Task A_refusal_by_a_capability_or_a_policy_is_never_told_to_a_sink()
    {
        using Rig rig = MakeRig(configure: static options => options.StoreAuthorizationPolicy = "stores");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Context.Authorization.Allow(static _ => false);

        (await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.NotFound);

        using Rig off = MakeRig(configure: static options => options.Capabilities = WolverineCapabilities.None());
        (await One(off, WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.NotAvailable);

        rig.Sink.Records.Should().BeEmpty();
        off.Sink.Records.Should().BeEmpty();
        off.Gate.Asked.Should().BeEmpty("a gate never widens anything, and is not asked when the capability is off");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- the replay gate

    [Fact]
    public async Task A_gate_that_refuses_one_of_two_types_refuses_the_whole_replay_and_the_sentence_and_the_record_name_it()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope fine = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        DeadLetterEnvelope paid = FakeDeadLetters.Letter(messageType: "Payments.ChargeCard");
        rig.Letters.Items.AddRange([fine, paid]);
        rig.Gate.Answer = static type => type == "Payments.ChargeCard" ? WolverineReplayVerdict.Refuse("it calls the payment provider") : WolverineReplayVerdict.Allow();

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, fine.Id, paid.Id);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Be("Nothing was replayed: the application's replay policy refuses ChargeCard (it calls the payment provider).");
        rig.Letters.Writes.Should().BeEmpty("nothing is marked replayable");
        rig.Letters.Items.Should().OnlyContain(static x => !x.Replayable);

        rig.Gate.Asked.Select(static x => x.MessageType).Should().BeEquivalentTo(["Orders.PlaceOrder", "Payments.ChargeCard"], "each distinct type once");
        rig.Gate.Asked.Should().OnlyContain(x => x.Resource == new WolverineStoreResource(rig.Entry.Store, null, "ReplayDeadLetters"));
        rig.Letters.Lookups.Should().BeEquivalentTo([fine.Id, paid.Id], "a selection is read by each id, never by a query on ids");
        rig.Letters.Queries.Should().BeEmpty();

        WolverineAuditRecord record = rig.Sink.Records.Should().ContainSingle().Which;
        record.Outcome.Should().Be(WolverineAuditOutcome.Refused);
        rig.Context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused, "the replay gate's refusal and the Activity ring agree");
        record.Reason.Should().Be("Payments.ChargeCard: it calls the payment provider");
        record.Ids.Should().BeEquivalentTo([fine.Id, paid.Id]);
        LogLines(rig, 9700).Should().ContainSingle().Which.Should().Contain("Refused").And.NotContain("payment provider");
        rig.Context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task Every_gate_must_allow_every_type_and_a_type_is_asked_once_however_many_rows_have_it()
    {
        using Rig rig = MakeRig(gate: false, more: static services =>
        {
            services.AddSingleton<IWolverineReplayGate, ScriptedReplayGate>();
            services.AddSingleton<IWolverineReplayGate>(new ScriptedReplayGate { Answer = static _ => WolverineReplayVerdict.Refuse("second says no") });
        });
        DeadLetterEnvelope[] letters = [FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "A")];
        rig.Letters.Items.AddRange(letters);

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, [.. letters.Select(static x => x.Id)]);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Contain("second says no");
        rig.Context.Services.GetServices<IWolverineReplayGate>().OfType<ScriptedReplayGate>().Select(static x => x.Asked.Count).Should().Equal(1, 1);
    }

    [Fact]
    public async Task A_gate_that_throws_refuses_and_is_written_as_9706()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        rig.Letters.Items.Add(letter);
        rig.Gate.Answer = static _ => throw new InvalidOperationException("the policy store is down");

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Contain("PlaceOrder").And.Contain(WolverineText.ReplayGateFailedReason);
        rig.Letters.Writes.Should().BeEmpty();
        var entry = rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9706).Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Message.Should().Contain("ScriptedReplayGate").And.Contain("Orders.PlaceOrder").And.Contain(rig.Entry.Store);
        rig.Sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.Refused);
    }

    [Fact]
    public async Task A_replay_of_a_set_asks_the_filters_own_type_or_the_message_type_groups_of_the_set()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B")]);
        rig.Gate.Answer = static type => type == "B" ? WolverineReplayVerdict.Refuse("no B") : WolverineReplayVerdict.Allow();

        // A filter that names a type asks that type, and reads nothing to find it.
        (await Matching(rig, WolverineCapability.ReplayDeadLetters, "?type=A", 2)).Succeeded.Should().BeTrue();
        rig.Gate.Asked.Select(static x => x.MessageType).Should().Equal("A");
        rig.Letters.Summaries.Should().BeEmpty();

        // One that names none asks each type of the filtered set, from its groups.
        rig.Letters.Items.Clear();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "B")]);
        WolverineWriteResult refused = await Matching(rig, WolverineCapability.ReplayDeadLetters, string.Empty, 2);

        refused.Status.Should().Be(WolverineWriteStatus.Refused);
        refused.Sentence.Should().Contain("B (no B)");
        rig.Letters.Summaries.Should().ContainSingle().Which.Grouping.Should().Be(DeadLetterGrouping.MessageType);
        rig.Letters.Writes.Should().ContainSingle("only the first replay ran");
    }

    [Fact]
    public async Task A_selection_whose_rows_are_all_gone_is_not_found_before_any_gate_is_asked_and_a_row_that_is_gone_adds_no_type()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope here = FakeDeadLetters.Letter(messageType: "A");
        rig.Letters.Items.Add(here);

        WolverineWriteResult none = await Selected(rig, WolverineCapability.ReplayDeadLetters, Guid.NewGuid(), Guid.NewGuid());

        none.Status.Should().Be(WolverineWriteStatus.NotFound);
        rig.Gate.Asked.Should().BeEmpty();
        rig.Letters.Writes.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.NotRun);

        (await Selected(rig, WolverineCapability.ReplayDeadLetters, here.Id, Guid.NewGuid())).Succeeded.Should().BeTrue();
        rig.Gate.Asked.Select(static x => x.MessageType).Should().Equal("A");
    }

    [Fact]
    public async Task A_selection_that_cannot_be_read_first_is_a_failure_nothing_is_written_and_the_sink_is_told()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);
        rig.Letters.Before = static () => throw new FakeDbException("08006", new InvalidOperationException("connection lost"));

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Failed);
        rig.Letters.Writes.Should().BeEmpty();
        rig.Gate.Asked.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.Failed);
    }

    [Fact]
    public async Task A_discard_is_never_asked_of_a_gate()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Payments.ChargeCard");
        rig.Letters.Items.Add(letter);
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Refuse("never");

        (await One(rig, WolverineCapability.DiscardDeadLetters, letter.Id)).Succeeded.Should().BeTrue();
        (await Matching(rig, WolverineCapability.DiscardDeadLetters, string.Empty, 0)).Status.Should().Be(WolverineWriteStatus.Done, "the one dead letter was discarded, so the set of none is confirmed and discarded");

        rig.Gate.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task With_no_gate_and_no_sink_a_replay_reads_nothing_more_and_behaves_as_before()
    {
        using Rig rig = MakeRig(sink: false, gate: false);
        DeadLetterEnvelope one = FakeDeadLetters.Letter();
        DeadLetterEnvelope two = FakeDeadLetters.Letter();
        rig.Letters.Items.AddRange([one, two]);

        WolverineWriteResult selected = await Selected(rig, WolverineCapability.ReplayDeadLetters, one.Id, two.Id);
        WolverineWriteResult filtered = await Matching(rig, WolverineCapability.ReplayDeadLetters, "?replayable=no", 0);

        selected.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 2 dead letters for replay.", 2));
        filtered.Status.Should().Be(WolverineWriteStatus.Done, "both rows were replayed, so none is left that is not marked: a set of none is confirmed");
        rig.Letters.Lookups.Should().BeEmpty("with no gate a selection is not read by its ids");
        rig.Letters.Summaries.Should().BeEmpty();
        LogLines(rig, 9700).Should().HaveCount(2);
        rig.Context.Log.Entries.Should().NotContain(static x => x.EventId.Id == 9705 || x.EventId.Id == 9706);
    }

    [Fact]
    public async Task A_gate_is_asked_before_the_recount_so_a_set_that_grew_while_the_gates_were_asked_is_refused_as_changed()
    {
        using Rig rig = MakeRig();
        rig.Letters.Items.AddRange([FakeDeadLetters.Letter(messageType: "A"), FakeDeadLetters.Letter(messageType: "A")]);

        // The set grows while the gate is being asked: the recount, immediately before the operation, is what sees it.
        rig.Gate.Answer = type =>
        {
            rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "A"));

            return WolverineReplayVerdict.Allow();
        };

        WolverineWriteResult grew = await Matching(rig, WolverineCapability.ReplayDeadLetters, "?type=A", 2);

        grew.Status.Should().Be(WolverineWriteStatus.CountChanged);
        grew.CountNow.Should().Be(3);
        rig.Gate.Asked.Should().ContainSingle();
        rig.Letters.Writes.Should().BeEmpty();
        WolverineAuditRecord record = rig.Sink.Records.Should().ContainSingle().Which;
        (record.Outcome, record.Reason).Should().Be((WolverineAuditOutcome.NotRun, WolverineText.AuditCountChanged));

        // A count that was wrong from the start is also found after the gates were asked, not before.
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Allow();
        WolverineWriteResult wrong = await Matching(rig, WolverineCapability.ReplayDeadLetters, "?type=A", 99);

        wrong.Status.Should().Be(WolverineWriteStatus.CountChanged);
        rig.Gate.Asked.Should().HaveCount(2, "the gate is asked first");
    }

    [Fact]
    public async Task A_gate_that_never_answers_spends_one_budget_for_every_type_and_gate_and_refuses_them_all_unasked_after_it()
    {
        using Rig rig = MakeRig(configure: static options => options.QueryTimeout = TimeSpan.FromMilliseconds(200));
        rig.Gate.AnswerAsync = static (_, _) => new ValueTask<WolverineReplayVerdict>(new TaskCompletionSource<WolverineReplayVerdict>().Task);
        WolverineReplayGates gates = rig.Context.Services.GetRequiredService<WolverineReplayGates>();

        IReadOnlyList<WolverineReplayRefusal> refusals = await gates.CheckAsync(["A", "B", "C"], rig.Entry.Store, null, logFailures: true, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        refusals.Select(static x => (x.MessageType, x.Reason)).Should().Equal(("A", WolverineText.ReplayGateFailedReason), ("B", WolverineText.ReplayGateFailedReason), ("C", WolverineText.ReplayGateFailedReason));
        rig.Gate.Asked.Should().ContainSingle("the budget was spent on the first question, and the others were refused unasked");
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9706).Should().ContainSingle("one event for the question that ran out of time");
    }

    [Fact]
    public async Task A_gate_that_returns_nothing_refuses_and_is_written_as_9706()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        rig.Letters.Items.Add(letter);
        rig.Gate.AnswerAsync = static (_, _) => ValueTask.FromResult<WolverineReplayVerdict>(null!);

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Contain(WolverineText.ReplayGateFailedReason);
        rig.Letters.Writes.Should().BeEmpty();
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9706).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Error);
    }

    [Fact]
    public async Task A_question_carries_the_visitor_the_policies_judged_and_the_store_tenant_and_capability()
    {
        using Rig rig = MakeRig();
        rig.Context.AuthenticationState.SignIn("alice");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        rig.Letters.Items.Add(letter);

        await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        WolverineReplayQuestion question = rig.Gate.Asked.Should().ContainSingle().Which;
        (question.MessageType, question.User.Identity!.Name, question.Resource).Should().Be(("Orders.PlaceOrder", "alice", new WolverineStoreResource(rig.Entry.Store, null, "ReplayDeadLetters")));
    }

    [Fact]
    public async Task A_selected_replay_the_write_policy_refuses_reads_no_dead_letter_by_its_id_and_asks_no_gate()
    {
        using Rig rig = MakeRig(configure: static options =>
        {
            options.StoreAuthorizationPolicy = "stores";
            options.WriteAuthorizationPolicy = "write";
        });
        rig.Context.Authorization.Allow(static (policy, _) => policy != "write");
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder");
        rig.Letters.Items.Add(letter);

        WolverineWriteResult result = await Selected(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        result.Status.Should().Be(WolverineWriteStatus.NotFound);
        rig.Letters.Lookups.Should().BeEmpty("the by-id reads come after both policies");
        rig.Gate.Asked.Should().BeEmpty();
        rig.Letters.Writes.Should().BeEmpty();
        rig.Sink.Records.Should().BeEmpty("a refusal by a policy is never told to a sink");
    }

    [Fact]
    public async Task An_abandoned_write_tells_the_sink_exactly_once()
    {
        using Rig rig = MakeRig(gate: false);
        rig.Letters.Items.Add(FakeDeadLetters.Letter());
        using CancellationTokenSource page = new();
        rig.Letters.Before = () =>
        {
            page.Cancel();

            return Task.CompletedTask;
        };

        Func<Task> write = () => rig.Writes.WriteAsync(WolverineWriteRequest.OfMatching(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, WolverineDeadLetterFilter.FromAddress("https://host/studio/wolverine/dead-letters"), 1), page.Token);

        await write.Should().ThrowAsync<OperationCanceledException>();

        WolverineAuditRecord record = rig.Sink.Records.Should().ContainSingle("the visitor left once, and the sink is told once").Which;
        (record.Outcome, record.Reason).Should().Be((WolverineAuditOutcome.NotRun, WolverineText.AuditAbandoned));
    }

    [Fact]
    public async Task Sinks_run_at_the_same_time_under_one_budget_and_each_is_given_its_own_ids()
    {
        TaskCompletionSource secondSeen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingAuditSink second = new() { Behaviour = () =>
        {
            secondSeen.TrySetResult();

            return Task.CompletedTask;
        } };
        using Rig rig = MakeRig(gate: false, more: services => services.AddSingleton<IWolverineAuditSink>(second));

        // The first sink waits for the second to have been called: told one after the other it would wait for ever, and the budget would end it.
        rig.Sink.Behaviour = () => secondSeen.Task;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);

        WolverineWriteResult result = await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        result.AuditFailed.Should().BeFalse("both sinks were in flight together");
        WolverineAuditRecord first = rig.Sink.Records.Should().ContainSingle().Which;
        WolverineAuditRecord other = second.Records.Should().ContainSingle().Which;
        first.Ids.Should().Equal(other.Ids);
        first.Ids.Should().NotBeSameAs(other.Ids, "a sink that changes what it was given changes nothing of the next one's");
        first.Should().NotBeSameAs(other);
    }

    [Fact]
    public void A_refuse_verdict_requires_a_reason()
    {
        WolverineReplayVerdict.Allow().Should().Be(new WolverineReplayVerdict(true, null));
        WolverineReplayVerdict.Refuse("no").Should().Be(new WolverineReplayVerdict(false, "no"));
        Action blank = () => WolverineReplayVerdict.Refuse(" ");
        blank.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task The_sink_gets_an_unauthenticated_principal_when_the_visitor_cannot_be_named()
    {
        using Rig rig = MakeRig(gate: false);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        rig.Letters.Items.Add(letter);

        await One(rig, WolverineCapability.ReplayDeadLetters, letter.Id);

        ClaimsPrincipal user = rig.Sink.Records.Should().ContainSingle().Which.User;
        user.Identity!.IsAuthenticated.Should().BeFalse();
    }
}
