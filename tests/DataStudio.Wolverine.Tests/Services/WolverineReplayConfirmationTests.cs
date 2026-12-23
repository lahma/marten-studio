using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// What a replay gate is told and may answer beyond yes and no (D57): the endpoint a dead letter was received at (#315), and a replay that runs only once the visitor confirmed the lines the host shows (#314), which the service enforces and the
/// audit record keeps.
/// </summary>
public class WolverineReplayConfirmationTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Why = "it cancels whatever the device runs now";
    private const string Cancel = "Devices.CancelProgram";

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, WolverineStoreEntry Entry, WolverineDeadLetterWrites Writes, RecordingAuditSink Sink, ScriptedReplayGate Gate, ScriptedReplayConfirmation Confirmation) : IDisposable
    {
        public Task<WolverineConfirmationOffer> OfferAsync(Guid id, string? receivedAt = null) => Writes.OfferConfirmationAsync(Entry.Store, id, receivedAt, TestContext.Current.CancellationToken);

        public Task<WolverineWriteResult> ReplayAsync(Guid id, WolverineReplayConfirmed? confirmed = null) =>
            Writes.WriteAsync(WolverineWriteRequest.OfOne(WolverineCapability.ReplayDeadLetters, Entry.Store, id, confirmed), TestContext.Current.CancellationToken);

        public Task<WolverineWriteResult> ReplaySelectedAsync(params Guid[] ids) =>
            Writes.WriteAsync(WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, Entry.Store, ids), TestContext.Current.CancellationToken);

        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(bool confirmation = true, Action<WolverineModuleOptions>? configure = null, Action<IServiceCollection>? more = null)
    {
        IMessageStore store = FakeMessageStore.Make(Main, MessageStoreRole.Main, []);
        RecordingAuditSink sink = new();
        ScriptedReplayGate gate = new() { Answer = static type => type == Cancel ? WolverineReplayVerdict.Confirm(Why) : WolverineReplayVerdict.Allow() };
        ScriptedReplayConfirmation scripted = new();
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            options =>
            {
                options.Capabilities = WolverineCapabilities.All();
                configure?.Invoke(options);
            },
            services =>
            {
                services.AddSingleton<IWolverineAuditSink>(sink);
                services.AddSingleton<IWolverineReplayGate>(gate);

                if (confirmation)
                {
                    services.AddSingleton<IWolverineReplayConfirmation>(scripted);
                }

                more?.Invoke(services);
            });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, FakeMessageStore.DeadLettersOf(store), entry, context.Services.GetRequiredService<WolverineDeadLetterWrites>(), sink, gate, scripted);
    }

    private static DeadLetterEnvelope Add(Rig rig, string messageType = Cancel, string endpoint = "local://devices/")
    {
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: messageType, endpoint: endpoint);
        rig.Letters.Items.Add(letter);

        return letter;
    }

    // ------------------------------------------------------------------------------------------------------------------------------ the endpoint (#315)

    [Fact]
    public async Task A_gate_is_asked_once_per_message_type_and_endpoint_with_the_address_as_Wolverine_stored_it()
    {
        using Rig rig = MakeRig();
        Guid[] ids =
        [
            Add(rig, "Orders.Unknown", "kafka://topic/orders?key=secret-token").Id,
            Add(rig, "Orders.Unknown", "kafka://topic/orders?key=secret-token").Id,
            Add(rig, "Orders.Unknown", "local://gone/").Id,
            Add(rig, "Orders.PlaceOrder", "local://gone/").Id,
        ];

        (await rig.ReplaySelectedAsync(ids)).Succeeded.Should().BeTrue();

        rig.Gate.Asked.Select(static x => (x.MessageType, x.ReceivedAt)).Should().Equal(
            ("Orders.Unknown", "kafka://topic/orders?key=secret-token"),
            ("Orders.Unknown", "local://gone/"),
            ("Orders.PlaceOrder", "local://gone/"));
    }

    [Fact]
    public async Task A_type_refused_at_one_endpoint_and_allowed_at_another_is_named_with_the_endpoint_cleaned_and_its_address_stays_out_of_the_log()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope refused = Add(rig, "Orders.Unknown", "local://gone/?key=secret-token");
        DeadLetterEnvelope allowed = Add(rig, "Orders.Unknown", "kafka://topic/orders");
        rig.Gate.AnswerAsync = static (question, _) => ValueTask.FromResult(question.ReceivedAt!.StartsWith("local:", StringComparison.Ordinal) ? WolverineReplayVerdict.Refuse("no handler takes it") : WolverineReplayVerdict.Allow());

        WolverineWriteResult result = await rig.ReplaySelectedAsync(refused.Id, allowed.Id);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().StartWith("Nothing was replayed: the application's replay policy refuses Unknown from local://gone/").And.EndWith("(no handler takes it).").And.NotContain("secret-token");
        rig.Sink.Records.Should().ContainSingle().Which.Reason.Should().StartWith("Orders.Unknown from local://gone/").And.EndWith(": no handler takes it").And.NotContain("secret-token");
        rig.Letters.Writes.Should().BeEmpty();

        // Alone, the allowed one replays: the refusal was the other endpoint's.
        (await rig.ReplayAsync(allowed.Id)).Succeeded.Should().BeTrue();

        // A gate that fails is written with the type and never with the address.
        rig.Gate.AnswerAsync = static (_, _) => throw new InvalidOperationException("down");
        (await rig.ReplayAsync(refused.Id)).Status.Should().Be(WolverineWriteStatus.Refused);
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9706).Should().ContainSingle().Which.Message.Should().Contain("Orders.Unknown").And.NotContain("local://gone");
    }

    [Fact]
    public async Task A_type_refused_alike_at_every_endpoint_is_named_once_and_without_one()
    {
        using Rig rig = MakeRig();
        Guid[] ids = [Add(rig, "Orders.Unknown", "local://a/").Id, Add(rig, "Orders.Unknown", "local://b/").Id];
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Refuse("no handler takes it");

        (await rig.ReplaySelectedAsync(ids)).Sentence.Should().Be("Nothing was replayed: the application's replay policy refuses Unknown (no handler takes it).");
        rig.Sink.Records.Should().ContainSingle().Which.Reason.Should().Be("Orders.Unknown: no handler takes it");
    }

    // ------------------------------------------------------------------------------------------------------------------------------ the confirmation (#314)

    [Fact]
    public async Task A_replay_to_confirm_runs_with_the_lines_its_visitor_was_shown_and_the_record_keeps_them()
    {
        using Rig rig = MakeRig();
        rig.Context.AuthenticationState.SignIn("alice");
        rig.Confirmation.Lines = ["The device runs program 7.", " ", "Started\nby bob."];
        DeadLetterEnvelope letter = Add(rig);

        WolverineConfirmationOffer offer = await rig.OfferAsync(letter.Id);

        offer.Problem.Should().BeNull();
        offer.ToConfirm!.Lines.Should().Equal("The device runs program 7.", "Started by bob.");
        WolverineReplayConfirmationQuestion question = rig.Confirmation.Asked.Should().ContainSingle().Which;
        (question.Id, question.MessageType, question.Resource, question.User.Identity!.Name).Should().Be((letter.Id, Cancel, new WolverineStoreResource(rig.Entry.Store, null, "ReplayDeadLetters"), "alice"));
        rig.Sink.Records.Should().BeEmpty("nothing was tried yet");
        rig.Letters.Writes.Should().BeEmpty();

        (await rig.ReplayAsync(letter.Id, offer.ToConfirm)).Succeeded.Should().BeTrue();

        WolverineAuditRecord record = rig.Sink.Records.Should().ContainSingle().Which;
        (record.Outcome, record.Confirmation, record.Reason).Should().Be((WolverineAuditOutcome.Succeeded, "The device runs program 7.\nStarted by bob.", null));
        rig.Letters.Writes.Should().ContainSingle();
    }

    [Theory]
    [InlineData("none")]
    [InlineData("another dead letter's")]
    [InlineData("another store's")]
    [InlineData("no line")]
    [InlineData("another endpoint's")]
    public async Task A_replay_to_confirm_that_carries_no_confirmation_of_its_own_is_refused_and_marks_nothing(string carried)
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = Add(rig);
        WolverineReplayConfirmed? confirmed = carried switch
        {
            "another dead letter's" => (await rig.OfferAsync(Add(rig).Id)).ToConfirm,
            "another store's" => new WolverineReplayConfirmed(rig.Entry.Store + "x", letter.Id, letter.ReceivedAt, ["line"]),
            "no line" => new WolverineReplayConfirmed(rig.Entry.Store, letter.Id, letter.ReceivedAt, []),
            "another endpoint's" => new WolverineReplayConfirmed(rig.Entry.Store, letter.Id, "queue://elsewhere/", ["line"]),
            _ => null,
        };

        WolverineWriteResult result = await rig.ReplayAsync(letter.Id, confirmed);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Be($"Nothing was replayed. The application asks for a check before it replays CancelProgram ({Why}): press Replay again to see it.");
        rig.Letters.Writes.Should().BeEmpty();
        WolverineAuditRecord record = rig.Sink.Records.Should().ContainSingle().Which;
        (record.Outcome, record.Confirmation, record.Reason).Should().Be((WolverineAuditOutcome.Refused, null, $"{Cancel}: {Why}"));
        rig.Context.Log.Entries.Where(static x => x.EventId.Id == 9700).Should().ContainSingle().Which.Message.Should().Contain("Refused not confirmed");
    }

    [Fact]
    public async Task Selected_rows_with_one_to_confirm_are_never_replayed_together_even_when_the_request_carries_a_confirmation()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = Add(rig);
        DeadLetterEnvelope other = Add(rig, "Orders.PlaceOrder");
        WolverineReplayConfirmed? confirmed = (await rig.OfferAsync(letter.Id)).ToConfirm;

        WolverineWriteResult result = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [letter.Id, other.Id]) with { Confirmed = confirmed },
            TestContext.Current.CancellationToken);

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Be($"Nothing was replayed. The application asks for a check before it replays CancelProgram ({Why}). Open that dead letter and replay it there, on its own.");
        rig.Letters.Writes.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Confirmation.Should().BeNull();
        (await rig.ReplaySelectedAsync(other.Id)).Succeeded.Should().BeTrue("the other rows are not affected");
    }

    [Fact]
    public async Task A_refusal_wins_over_a_confirmation_whatever_the_order_of_the_gates()
    {
        ScriptedReplayGate second = new() { Answer = static _ => WolverineReplayVerdict.Refuse("frozen") };
        using Rig rig = MakeRig(more: services => services.AddSingleton<IWolverineReplayGate>(second));
        DeadLetterEnvelope letter = Add(rig);

        (await rig.OfferAsync(letter.Id)).Problem.Should().Be("The application's replay policy refuses CancelProgram (frozen).");
        rig.Confirmation.Asked.Should().BeEmpty();
        (await rig.ReplayAsync(letter.Id, new WolverineReplayConfirmed(rig.Entry.Store, letter.Id, letter.ReceivedAt, ["line"]))).Status.Should().Be(WolverineWriteStatus.Refused);

        // A confirmation wins over an allowance.
        second.Answer = static _ => WolverineReplayVerdict.Allow();
        (await rig.OfferAsync(letter.Id)).ToConfirm.Should().NotBeNull();
        (await rig.ReplayAsync(letter.Id)).Status.Should().Be(WolverineWriteStatus.Refused);
    }

    [Fact]
    public async Task A_verdict_that_is_not_allowed_is_a_refusal_even_when_it_says_it_needs_a_confirmation()
    {
        using Rig rig = MakeRig();
        rig.Gate.Answer = static _ => new WolverineReplayVerdict(false, "never") { NeedsConfirmation = true };
        DeadLetterEnvelope letter = Add(rig);

        (await rig.OfferAsync(letter.Id)).Problem.Should().Contain("never");
        (await rig.ReplayAsync(letter.Id, new WolverineReplayConfirmed(rig.Entry.Store, letter.Id, letter.ReceivedAt, ["line"]))).Status.Should().Be(WolverineWriteStatus.Refused);
        rig.Letters.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task With_no_confirmation_registered_a_gate_that_asks_for_one_refuses()
    {
        using Rig rig = MakeRig(confirmation: false);
        DeadLetterEnvelope letter = Add(rig);

        WolverineWriteResult result = await rig.ReplayAsync(letter.Id, new WolverineReplayConfirmed(rig.Entry.Store, letter.Id, letter.ReceivedAt, ["line"]));

        result.Status.Should().Be(WolverineWriteStatus.Refused);
        result.Sentence.Should().Contain(WolverineText.ReplayConfirmationMissing);
        rig.Letters.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("empty", false)]
    [InlineData("blank", false)]
    [InlineData("null", false)]
    [InlineData("throws", true)]
    [InlineData("hangs", true)]
    public async Task With_nothing_to_confirm_the_dead_letter_cannot_be_replayed_and_a_failure_is_written_as_9707(string answer, bool logged)
    {
        using Rig rig = MakeRig(configure: options => options.QueryTimeout = answer == "hangs" ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(30));
        rig.Confirmation.AnswerAsync = (_, _) => answer switch
        {
            "empty" => Task.FromResult<IReadOnlyList<string>>([]),
            "blank" => Task.FromResult<IReadOnlyList<string>>([" ", "\r\n", null!]),
            "null" => Task.FromResult<IReadOnlyList<string>>(null!),
            "throws" => throw new InvalidOperationException("device registry down"),
            _ => new TaskCompletionSource<IReadOnlyList<string>>().Task,
        };
        DeadLetterEnvelope letter = Add(rig);

        WolverineConfirmationOffer offer = await rig.OfferAsync(letter.Id).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        offer.Should().Be(new WolverineConfirmationOffer(null, WolverineText.CannotConfirm));
        LogEntryCount(rig, 9707).Should().Be(logged ? 1 : 0);

        if (logged)
        {
            rig.Context.Log.Entries.Single(static x => x.EventId.Id == 9707).Level.Should().Be(LogLevel.Error);
        }
    }

    [Fact]
    public void The_lines_are_bounded_in_number_and_length_and_what_is_left_out_is_said()
    {
        IReadOnlyList<string> many = WolverineReplayConfirmations.Clean([.. Enumerable.Range(1, 53).Select(static x => $"line {x}")]);
        (many.Count, many[49], many[50]).Should().Be((51, "line 50", "… and 3 more, not shown"));

        WolverineReplayConfirmations.Clean([new string('a', 1_001)]).Should().Equal(new string('a', 1_000) + "…");
        WolverineReplayConfirmations.Clean([new string('a', 999) + "😀😀"]).Should().Equal([new string('a', 999) + "…"], "a cut never leaves half a surrogate pair, which a database refuses to store");
    }

    [Fact]
    public async Task What_is_to_confirm_is_asked_for_only_after_the_checks_a_replay_passes()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = Add(rig);

        // A dead letter that does not exist, and a store nobody holds: not found, audited as refusals, and the host is not asked.
        (await rig.OfferAsync(Guid.NewGuid())).Problem.Should().Be(WolverineText.WriteNotFound);
        (await rig.Writes.OfferConfirmationAsync("wolverinedb://elsewhere", letter.Id, null, TestContext.Current.CancellationToken)).Problem.Should().Be(WolverineText.WriteNotFound);

        // The write policy refuses this visitor.
        rig.Context.Options.WriteAuthorizationPolicy = "write";
        rig.Context.Authorization.Allow(static resource => resource.Capability is null);
        (await rig.OfferAsync(letter.Id)).Problem.Should().Be(WolverineText.WriteNotFound);
        LogEntryCount(rig, 9703).Should().Be(3);

        // The capability is off.
        rig.Context.Options.WriteAuthorizationPolicy = null;
        rig.Context.Options.Capabilities = WolverineCapabilities.None();
        (await rig.OfferAsync(letter.Id)).ToConfirm.Should().BeNull();
        LogEntryCount(rig, 9702).Should().Be(1);

        rig.Confirmation.Asked.Should().BeEmpty();
        rig.Gate.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_confirmation_no_gate_asks_for_any_more_is_neither_offered_nor_needed()
    {
        using Rig rig = MakeRig();
        rig.Gate.Answer = static _ => WolverineReplayVerdict.Allow();
        DeadLetterEnvelope letter = Add(rig);

        (await rig.OfferAsync(letter.Id)).Should().Be(WolverineConfirmationOffer.NotNeeded);
        (await rig.ReplayAsync(letter.Id)).Succeeded.Should().BeTrue();
        rig.Confirmation.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_discard_is_never_asked_to_be_confirmed()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope letter = Add(rig);

        (await rig.Writes.WriteAsync(WolverineWriteRequest.OfOne(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, letter.Id), TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();

        rig.Gate.Asked.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Confirmation.Should().BeNull();
    }

    // ------------------------------------------------------------------------------------ one id at several endpoints (MessageIdentity.IdAndDestination)

    private static readonly Action<IServiceCollection> SharedIds = static services =>
        services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true), oneIdAtSeveralEndpoints: true)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Where_one_id_stands_at_two_endpoints_a_replay_marks_only_the_one_the_gate_was_asked_about(bool selected)
    {
        using Rig rig = MakeRig(more: SharedIds);
        DeadLetterEnvelope billing = Add(rig, "Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));
        rig.Gate.AnswerAsync = static (question, _) => ValueTask.FromResult(question.ReceivedAt == "queue://billing/" ? WolverineReplayVerdict.Allow() : WolverineReplayVerdict.Refuse("not there"));

        WolverineWriteResult result = selected ? await rig.ReplaySelectedAsync(billing.Id) : await rig.ReplayAsync(billing.Id);

        (result.Status, result.Affected).Should().Be((WolverineWriteStatus.Done, 1));
        rig.Letters.Items.Select(static x => (x.ReceivedAt, x.Replayable)).Should().BeEquivalentTo([("queue://billing/", true), ("queue://devices/", false)]);
        rig.Gate.Asked.Should().OnlyContain(static x => x.ReceivedAt == "queue://billing/");
    }

    [Fact]
    public async Task A_discard_of_one_dead_letter_deletes_the_one_that_was_read_there()
    {
        using Rig rig = MakeRig(more: SharedIds);
        DeadLetterEnvelope billing = Add(rig, "Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));

        WolverineWriteResult result = await rig.Writes.WriteAsync(WolverineWriteRequest.OfOne(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, billing.Id), TestContext.Current.CancellationToken);

        result.Affected.Should().Be(1);
        rig.Letters.Items.Should().ContainSingle().Which.ReceivedAt.Should().Be("queue://devices/");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_write_that_reads_another_endpoints_dead_letter_than_the_page_showed_is_not_run(bool replay)
    {
        WolverineCapability capability = replay ? WolverineCapability.ReplayDeadLetters : WolverineCapability.DiscardDeadLetters;
        using Rig rig = MakeRig(more: SharedIds);
        DeadLetterEnvelope billing = Add(rig, "Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));

        // The page showed the other one; Wolverine, asked by the id alone, now answers with billing's.
        WolverineWriteResult result = await rig.Writes.WriteAsync(WolverineWriteRequest.OfOne(capability, rig.Entry.Store, billing.Id, receivedAt: "queue://devices/"), TestContext.Current.CancellationToken);

        (result.Status, result.Sentence).Should().Be((WolverineWriteStatus.Rejected, WolverineText.WriteAnotherEndpoint));
        rig.Letters.Writes.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.NotRun);
        (await rig.OfferAsync(billing.Id, "queue://devices/")).Problem.Should().Be(WolverineText.WriteAnotherEndpoint);
        rig.Confirmation.Asked.Should().BeEmpty("the lines would be about a dead letter the visitor does not see");
    }

    [Fact]
    public async Task There_a_gated_replay_of_a_row_read_at_another_endpoint_than_it_was_selected_at_is_not_run_and_no_gate_is_asked()
    {
        using Rig rig = MakeRig(more: SharedIds);
        DeadLetterEnvelope billing = Add(rig, "Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));

        WolverineWriteResult result = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, rig.Entry.Store, [billing.Id], receivedAt: "queue://devices/"),
            TestContext.Current.CancellationToken);

        (result.Status, result.Sentence).Should().Be((WolverineWriteStatus.Rejected, WolverineText.ReplayedNoneAnotherEndpoint));
        rig.Letters.Writes.Should().BeEmpty();
        rig.Gate.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task There_a_discard_of_rows_selected_at_one_endpoint_leaves_the_same_messages_dead_letters_at_another()
    {
        using Rig rig = MakeRig(more: SharedIds);
        DeadLetterEnvelope billing = Add(rig, "Orders.PlaceOrder", "queue://billing/");
        rig.Letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", endpoint: "queue://devices/", id: billing.Id));

        WolverineWriteResult result = await rig.Writes.WriteAsync(
            WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, rig.Entry.Store, [billing.Id], receivedAt: "queue://devices/"),
            TestContext.Current.CancellationToken);

        result.Affected.Should().Be(1);
        rig.Letters.Items.Should().ContainSingle().Which.ReceivedAt.Should().Be("queue://billing/");
    }

    [Fact]
    public async Task There_a_gated_replay_of_rows_of_several_endpoints_is_not_run_and_no_gate_is_asked()
    {
        using Rig rig = MakeRig(more: SharedIds);
        Guid[] ids = [Add(rig, "Orders.PlaceOrder", "queue://billing/").Id, Add(rig, "Orders.PlaceOrder", "queue://devices/").Id];

        WolverineWriteResult result = await rig.ReplaySelectedAsync(ids);

        (result.Status, result.Sentence).Should().Be((WolverineWriteStatus.Rejected, WolverineText.ReplayedNoneSeveralEndpoints));
        rig.Letters.Writes.Should().BeEmpty();
        rig.Gate.Asked.Should().BeEmpty();
        rig.Sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.NotRun);
    }

    [Fact]
    public async Task Where_the_id_is_the_key_the_statement_names_the_ids_alone()
    {
        using Rig rig = MakeRig();
        Guid[] ids = [Add(rig, "Orders.PlaceOrder", "queue://billing/").Id, Add(rig, "Orders.PlaceOrder", "queue://devices/").Id];

        (await rig.ReplaySelectedAsync(ids)).Affected.Should().Be(2);
        (await rig.ReplayAsync(ids[0])).Succeeded.Should().BeTrue();

        rig.Letters.Writes.Select(static x => x.Query.ReceivedAt).Should().OnlyContain(static x => x == null);
    }

    [Fact]
    public async Task A_gated_replay_sends_only_the_rows_that_were_read_and_judged()
    {
        using Rig rig = MakeRig();
        Guid there = Add(rig, "Orders.PlaceOrder").Id;
        Guid gone = Guid.NewGuid();

        (await rig.ReplaySelectedAsync(there, gone)).Succeeded.Should().BeTrue();

        rig.Letters.Writes.Should().ContainSingle().Which.Query.MessageIds.Should().Equal(there);
        rig.Sink.Records.Should().ContainSingle().Which.Ids.Should().Equal([there, gone], "the record keeps what the visitor named");
    }

    [Fact]
    public void A_confirming_verdict_is_allowed_and_must_say_why()
    {
        WolverineReplayVerdict verdict = WolverineReplayVerdict.Confirm(Why);

        (verdict.Allowed, verdict.NeedsConfirmation, verdict.Reason).Should().Be((true, true, Why));
        WolverineReplayVerdict.Allow().NeedsConfirmation.Should().BeFalse();
        FluentActions.Invoking(static () => WolverineReplayVerdict.Confirm(" ")).Should().Throw<ArgumentException>();
    }

    private static int LogEntryCount(Rig rig, int id) => rig.Context.Log.Entries.Count(x => x.EventId.Id == id);
}
