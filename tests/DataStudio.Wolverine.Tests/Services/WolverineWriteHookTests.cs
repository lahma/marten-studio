using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The host's own step around the one statement of a replay or a discard (#313), and the message types its audit record names (#316, D57). What is reported is what the statement did and not what the hook said: a hook that does not run it wrote
/// nothing, one that fails after it leaves it unknown whether the change was kept, and no hook changes nothing.
/// </summary>
public class WolverineWriteHookTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private sealed record Rig(WolverineShellContext Context, FakeDeadLetters Letters, WolverineStoreEntry Entry, WolverineDeadLetterWrites Writes, RecordingAuditSink Sink, ScriptedWriteHook Hook) : IDisposable
    {
        public WolverineAuditRecord Record => Sink.Records.Should().ContainSingle().Which;

        public Task<WolverineWriteResult> OneAsync(WolverineCapability capability, Guid id) =>
            Writes.WriteAsync(WolverineWriteRequest.OfOne(capability, Entry.Store, id), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        public Task<WolverineWriteResult> SelectedAsync(WolverineCapability capability, IReadOnlyList<Guid> ids, IReadOnlyList<Guid>? archived = null) =>
            Writes.WriteAsync(WolverineWriteRequest.OfSelected(capability, Entry.Store, ids, archived), TestContext.Current.CancellationToken);

        public DeadLetterEnvelope Add(string messageType = "Orders.PlaceOrder")
        {
            DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: messageType);
            Letters.Items.Add(letter);

            return letter;
        }

        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(bool hook = true, bool sink = true, Action<WolverineModuleOptions>? configure = null, Action<IServiceCollection>? more = null)
    {
        IMessageStore store = FakeMessageStore.Make(Main, MessageStoreRole.Main, []);
        RecordingAuditSink recording = new();
        ScriptedWriteHook scripted = new();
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

                if (hook)
                {
                    services.AddSingleton<IWolverineWriteHook>(scripted);
                }

                more?.Invoke(services);
            });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, FakeMessageStore.DeadLettersOf(store), entry, context.Services.GetRequiredService<WolverineDeadLetterWrites>(), recording, scripted);
    }

    private static LogLevel[] HookFailures(Rig rig, string text) => [.. rig.Context.Log.Entries.Where(x => x.EventId.Id == 9708 && x.Message.Contains(text, StringComparison.Ordinal)).Select(static x => x.Level)];

    // ------------------------------------------------------------------------------------------------------------------------------------ the hook (#313)

    [Fact]
    public async Task The_hook_is_called_once_around_the_statement_with_who_what_and_where_and_its_receipt_has_the_count()
    {
        using Rig rig = MakeRig();
        rig.Context.AuthenticationState.SignIn("alice");
        DeadLetterEnvelope[] letters = [rig.Add(), rig.Add("Orders.Cancel"), rig.Add("Orders.Cancel")];
        List<string> order = [];
        rig.Letters.BeforeWrite = () =>
        {
            order.Add("statement");

            return Task.CompletedTask;
        };
        WolverineWriteReceipt? receipt = null;
        rig.Hook.Behaviour = async (_, next, token) =>
        {
            order.Add("before");
            receipt = await next(token);
            order.Add("after");

            return receipt;
        };

        WolverineWriteResult result = await rig.SelectedAsync(WolverineCapability.DiscardDeadLetters, [.. letters.Select(static x => x.Id)]);

        (result.Status, result.Affected).Should().Be((WolverineWriteStatus.Done, 3));
        order.Should().Equal("before", "statement", "after");
        receipt!.Affected.Should().Be(3);
        WolverineWriteContext call = rig.Hook.Calls.Should().ContainSingle().Which;
        (call.Action, call.Target, call.Resource, call.User.Identity!.Name, call.Confirmation).Should().Be(
            (WolverineAuditAction.Discard, WolverineAuditTarget.Selected, new WolverineStoreResource(rig.Entry.Store, null, "DiscardDeadLetters"), "alice", null));
        call.Ids.Should().Equal(letters.Select(static x => x.Id));
        call.MessageTypes.Should().Equal("Orders.PlaceOrder", "Orders.Cancel");
        rig.Record.Outcome.Should().Be(WolverineAuditOutcome.Succeeded, "the sinks are told afterwards, as with no hook");
    }

    [Fact]
    public async Task The_hook_is_told_the_ids_the_statement_names_and_the_record_every_one_that_was_selected()
    {
        using Rig rig = MakeRig();
        DeadLetterEnvelope sent = rig.Add();
        DeadLetterEnvelope archived = rig.Add("Orders.Archived");

        (await rig.SelectedAsync(WolverineCapability.ReplayDeadLetters, [sent.Id, archived.Id], [archived.Id])).Succeeded.Should().BeTrue();

        WolverineWriteContext call = rig.Hook.Calls.Should().ContainSingle().Which;
        call.Ids.Should().Equal(sent.Id);
        call.MessageTypes.Should().Equal("Orders.PlaceOrder");
        rig.Record.Ids.Should().Equal(sent.Id, archived.Id);
        rig.Record.MessageTypes.Should().Equal("Orders.PlaceOrder", "Orders.Archived");
    }

    [Fact]
    public async Task A_hook_that_does_not_run_the_write_wrote_nothing()
    {
        using Rig rig = MakeRig();
        rig.Hook.Behaviour = static (_, _, _) => Task.FromResult(new WolverineWriteReceipt { Affected = 7 });

        WolverineWriteResult result = await rig.OneAsync(WolverineCapability.ReplayDeadLetters, rig.Add().Id);

        result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Rejected, "Replaying was not run: the application's write hook ended without running it. Nothing was changed."));
        rig.Letters.Writes.Should().BeEmpty();
        (rig.Record.Outcome, rig.Record.Affected, rig.Record.Reason).Should().Be((WolverineAuditOutcome.NotRun, null, WolverineText.AuditSkippedByHook));
        HookFailures(rig, string.Empty).Should().BeEmpty("it did not fail");
    }

    [Fact]
    public async Task A_hook_that_fails_before_the_write_wrote_nothing_and_the_write_failed()
    {
        using Rig rig = MakeRig();
        rig.Hook.Behaviour = static (_, _, _) => throw new InvalidOperationException("no lock");

        WolverineWriteResult result = await rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id);

        (result.Status, result.Affected).Should().Be((WolverineWriteStatus.Failed, null));
        result.Sentence.Should().Be(WolverineText.WriteHookFailedBefore("Discarding"));
        rig.Letters.Writes.Should().BeEmpty();
        rig.Record.Outcome.Should().Be(WolverineAuditOutcome.Failed);
        HookFailures(rig, "had run: False").Should().Equal(LogLevel.Error);
    }

    /// <summary>A server's answer proves that a statement did not run only when it is the statement's own: after it, it may be the host's own insert, whose transaction, if it had one, took the write back.</summary>
    [Fact]
    public async Task A_hook_that_fails_after_the_write_leaves_it_unknown_even_when_a_server_answered()
    {
        using Rig rig = MakeRig();
        rig.Hook.Behaviour = static async (_, next, token) =>
        {
            await next(token);

            throw new FakeDbException("23505");
        };

        WolverineWriteResult result = await rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id);

        (result.Status, result.Affected).Should().Be((WolverineWriteStatus.Unknown, null));
        result.Sentence.Should().Be(WolverineText.WriteHookFailedAfter("Discarding"));
        (rig.Record.Outcome, rig.Record.Affected).Should().Be((WolverineAuditOutcome.Unknown, null));
        HookFailures(rig, "had run: True").Should().Equal(LogLevel.Error);
    }

    [Theory]
    [InlineData("23505", false)]
    [InlineData(null, false)]
    [InlineData("23505", true)]
    public async Task A_statement_that_fails_throws_at_next_and_is_reported_as_it_is_without_a_hook_whatever_the_hook_makes_of_it(string? sqlState, bool swallowed)
    {
        using Rig rig = MakeRig();
        rig.Letters.BeforeWrite = () => throw new FakeDbException(sqlState);
        Exception? seen = null;
        rig.Hook.Behaviour = async (_, next, token) =>
        {
            try
            {
                return await next(token);
            }
            catch (Exception exception) when (swallowed)
            {
                seen = exception;

                return new WolverineWriteReceipt { Affected = 1 };
            }
        };

        WolverineWriteResult result = await rig.OneAsync(WolverineCapability.ReplayDeadLetters, rig.Add().Id);

        result.Status.Should().Be(sqlState is null ? WolverineWriteStatus.Unknown : WolverineWriteStatus.Failed);
        rig.Record.Outcome.Should().Be(sqlState is null ? WolverineAuditOutcome.Unknown : WolverineAuditOutcome.Failed);
        (seen is FakeDbException).Should().Be(swallowed);
        HookFailures(rig, string.Empty).Should().BeEmpty("the failure is the statement's");
    }

    [Fact]
    public async Task The_statement_runs_at_most_once()
    {
        using Rig rig = MakeRig();
        rig.Hook.Behaviour = static async (_, next, token) =>
        {
            WolverineWriteReceipt receipt = await next(token);
            await FluentActions.Awaiting(() => next(token)).Should().ThrowAsync<InvalidOperationException>().WithMessage(WolverineText.WriteHookCalledTwice);

            return receipt;
        };

        (await rig.OneAsync(WolverineCapability.ReplayDeadLetters, rig.Add().Id)).Succeeded.Should().BeTrue();

        rig.Letters.Writes.Should().ContainSingle();
    }

    [Fact]
    public async Task A_hook_that_never_ends_is_left_at_the_timeout_and_cannot_run_the_write_afterwards()
    {
        using Rig rig = MakeRig(configure: static options => options.QueryTimeout = TimeSpan.FromMilliseconds(200));
        TaskCompletionSource later = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<WolverineWriteReceipt>? abandoned = null;
        rig.Hook.Behaviour = (_, next, _) => abandoned = LateAsync(next);

        WolverineWriteResult result = await rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id);

        result.Status.Should().Be(WolverineWriteStatus.Failed);
        later.SetResult();
        await FluentActions.Awaiting(() => abandoned!).Should().ThrowAsync<InvalidOperationException>().WithMessage(WolverineText.WriteHookCalledLate);
        rig.Letters.Writes.Should().BeEmpty("the page has said that nothing was changed");

        async Task<WolverineWriteReceipt> LateAsync(Func<CancellationToken, Task<WolverineWriteReceipt>> next)
        {
            await later.Task;

            return await next(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_hook_that_runs_out_of_time_after_the_write_leaves_it_unknown()
    {
        using Rig rig = MakeRig(configure: static options => options.QueryTimeout = TimeSpan.FromMilliseconds(300));
        rig.Hook.Behaviour = static async (_, next, token) =>
        {
            WolverineWriteReceipt receipt = await next(token);
            await new TaskCompletionSource().Task;

            return receipt;
        };

        (await rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id)).Status.Should().Be(WolverineWriteStatus.Unknown);

        rig.Letters.Writes.Should().ContainSingle();
        rig.Record.Outcome.Should().Be(WolverineAuditOutcome.Unknown);
        HookFailures(rig, "had run: True").Should().ContainSingle();
    }

    [Fact]
    public async Task A_hook_that_does_not_wait_for_the_statement_leaves_it_unknown()
    {
        using Rig rig = MakeRig();
        TaskCompletionSource statement = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Letters.BeforeWrite = () => statement.Task;
        rig.Hook.Behaviour = static (write, next, token) =>
        {
            _ = next(token);

            return Task.FromResult(new WolverineWriteReceipt { Affected = 1 });
        };

        Task<WolverineWriteResult> writing = rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id);
        Polling.Until(() => rig.Letters.Writes.Count == 1, "the statement to start");
        writing.IsCompleted.Should().BeFalse("a statement that was started is waited for");
        statement.SetResult();

        (await writing).Status.Should().Be(WolverineWriteStatus.Unknown);
    }

    [Fact]
    public async Task A_hook_is_not_called_for_a_write_that_was_refused()
    {
        ScriptedReplayGate gate = new() { Answer = static _ => WolverineReplayVerdict.Refuse("no") };
        using Rig rig = MakeRig(more: services => services.AddSingleton<IWolverineReplayGate>(gate));
        DeadLetterEnvelope letter = rig.Add();

        // A gate, the write policy and the capability, and a write that names nothing.
        (await rig.OneAsync(WolverineCapability.ReplayDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.Refused);
        (await rig.SelectedAsync(WolverineCapability.DiscardDeadLetters, [])).Status.Should().Be(WolverineWriteStatus.Rejected);
        rig.Context.Options.WriteAuthorizationPolicy = "write";
        rig.Context.Authorization.Allow(static resource => resource.Capability is null);
        (await rig.OneAsync(WolverineCapability.DiscardDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.NotFound);
        rig.Context.Options.Capabilities = WolverineCapabilities.None();
        (await rig.OneAsync(WolverineCapability.DiscardDeadLetters, letter.Id)).Status.Should().Be(WolverineWriteStatus.NotAvailable);

        rig.Hook.Calls.Should().BeEmpty();
        rig.Letters.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Two_hooks_run_nothing()
    {
        ScriptedWriteHook second = new();
        using Rig rig = MakeRig(more: services => services.AddSingleton<IWolverineWriteHook>(second));

        (await rig.OneAsync(WolverineCapability.DiscardDeadLetters, rig.Add().Id)).Status.Should().Be(WolverineWriteStatus.Failed);

        (rig.Hook.Calls.Count, second.Calls.Count, rig.Letters.Writes.Count).Should().Be((0, 0, 0));
    }

    // --------------------------------------------------------------------------------------------------------------------------- the message types (#316)

    [Fact]
    public async Task The_record_names_the_message_types_of_one_of_selected_rows_and_of_an_opening()
    {
        using Rig rig = MakeRig(hook: false);
        DeadLetterEnvelope one = rig.Add();
        Guid[] some = [rig.Add("Orders.Cancel").Id, rig.Add("Orders.Cancel").Id, rig.Add("Orders.PlaceOrder").Id];

        await rig.Context.Services.GetRequiredService<WolverineDeadLettersService>().ShowAsync(rig.Entry, one.Id.ToString("D"), TestContext.Current.CancellationToken);
        await rig.OneAsync(WolverineCapability.ReplayDeadLetters, one.Id);
        await rig.SelectedAsync(WolverineCapability.DiscardDeadLetters, some);

        rig.Letters.Items.Should().ContainSingle("the selected rows are deleted: only the record says what they were");
        IReadOnlyList<WolverineAuditRecord> records = rig.Sink.Records;
        records.Select(static x => x.Action).Should().Equal(WolverineAuditAction.Open, WolverineAuditAction.Replay, WolverineAuditAction.Discard);
        records[0].MessageTypes.Should().Equal("Orders.PlaceOrder");
        records[1].MessageTypes.Should().Equal("Orders.PlaceOrder");
        records[2].MessageTypes.Should().Equal("Orders.Cancel", "Orders.PlaceOrder");
    }

    [Fact]
    public async Task A_read_of_the_types_that_fails_does_not_stop_the_write_and_leaves_the_record_without_them()
    {
        using Rig rig = MakeRig(hook: false);
        Guid[] ids = [rig.Add().Id, rig.Add().Id];
        rig.Letters.Before = static () => throw new FakeDbException("57014");

        (await rig.SelectedAsync(WolverineCapability.DiscardDeadLetters, ids)).Succeeded.Should().BeTrue();

        rig.Record.Outcome.Should().Be(WolverineAuditOutcome.Succeeded);
        rig.Record.Ids.Should().Equal(ids);
        rig.Record.MessageTypes.Should().BeEmpty();
    }
}
