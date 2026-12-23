using System.Collections.Concurrent;

using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using JasperFx.CodeGeneration;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>A message whose handler fails while its key is in <see cref="FlakyState.Failing" /> and runs once it is not.</summary>
/// <param name="Key">The message's key.</param>
public record FlakyMessage(Guid Key);

/// <summary>A message of another type whose handler always fails: what a write on named rows must leave alone.</summary>
/// <param name="Key">The message's key.</param>
public record StubbornMessage(Guid Key);

/// <summary>What the handlers below share with the test that drives them.</summary>
public static class FlakyState
{
    /// <summary>The keys whose handler throws.</summary>
    public static ConcurrentDictionary<Guid, bool> Failing { get; } = new();

    /// <summary>The keys whose handler ran to the end, as many times as it did.</summary>
    public static ConcurrentQueue<Guid> Handled { get; } = new();
}

/// <summary>The handler of <see cref="FlakyMessage" />: it throws the first time and succeeds after, which is a dead letter whose replay ends handled.</summary>
public static class FlakyHandler
{
    /// <summary>Handles one message.</summary>
    /// <param name="message">The message.</param>
    public static void Handle(FlakyMessage message)
    {
        if (FlakyState.Failing.ContainsKey(message.Key))
        {
            throw new InvalidOperationException("flaky: not yet");
        }

        FlakyState.Handled.Enqueue(message.Key);
    }
}

/// <summary>The handler of <see cref="StubbornMessage" />: it always throws.</summary>
public static class StubbornHandler
{
    /// <summary>Handles one message.</summary>
    /// <param name="message">The message.</param>
    public static void Handle(StubbornMessage message) => throw new InvalidOperationException("stubborn " + message.Key);
}

/// <summary>
/// Replay and discard on a real Wolverine and a real PostgreSQL (D57, hard rule 5), with the writes the module's own service makes: replay marks the rows replayable and, where a durability agent runs (Solo, with a handler that fails
/// the first time), Wolverine's own agent moves them back to the inbox and the handler runs again; discard deletes only what it names; a capability that is off or a write policy that refuses changes nothing in the
/// database. The handler needs Wolverine's code generation at run time, which <c>WolverineFx.RuntimeCompilation</c> gives (the one the Kafka sample takes) and which a pre-generated
/// assembly would have needed a generation step of its own for.
/// </summary>
public class DeadLetterWritesLiveTests(WolverineFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    private static async Task<IHost> StartSoloAsync(string connection) =>
        await LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");
            options.UseRuntimeCompilation();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
            options.Durability.Mode = DurabilityMode.Solo;
            options.Discovery.IncludeType(typeof(FlakyHandler));
            options.Discovery.IncludeType(typeof(StubbornHandler));
            options.Policies.UseDurableLocalQueues();
            options.Policies.OnException<InvalidOperationException>().MoveToErrorQueue();
        });

    private static async Task WaitAsync(Func<Task<bool>> condition, string what)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + Patience;

        while (!await condition())
        {
            if (DateTimeOffset.UtcNow > until)
            {
                throw new TimeoutException("Gave up waiting for " + what);
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<long> CountAsync(string connection, string where = "true")
    {
        await using NpgsqlConnection open = new(connection);
        await open.OpenAsync(TestContext.Current.CancellationToken);
        await using NpgsqlCommand command = new($"select count(*) from wolverine.wolverine_dead_letters where {where}", open);

        return (long) (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task ExecuteAsync(string connection, string sql)
    {
        await using NpgsqlConnection open = new(connection);
        await open.OpenAsync(TestContext.Current.CancellationToken);
        await using NpgsqlCommand command = new(sql, open);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<DeadLetterEnvelope[]> DeadLettersAsync(WolverineStoreEntry store)
    {
        DeadLetterEnvelopeResults results = await store.MessageStore.DeadLetters.QueryAsync(new DeadLetterEnvelopeQuery { PageSize = 100 }, TestContext.Current.CancellationToken);

        return [.. results.Envelopes];
    }

    private static WolverineShellContext Studio(IHost host, Action<WolverineModuleOptions>? more = null) =>
        LiveWolverine.Context(host, options =>
        {
            options.Capabilities = WolverineCapabilities.All();
            more?.Invoke(options);
        });

    private static Task<WolverineWriteResult> WriteAsync(WolverineShellContext context, WolverineWriteRequest request) =>
        context.Services.GetRequiredService<WolverineDeadLetterWrites>().WriteAsync(request, TestContext.Current.CancellationToken);

    [WolverineFact]
    public async Task Replay_by_id_marks_the_row_and_wolverines_own_agent_moves_it_back_and_the_handler_runs_again_and_a_replay_of_selected_rows_replays_those_and_no_other()
    {
        string connection = await fixture.CreateDatabaseAsync("wm6_replay", TestContext.Current.CancellationToken);
        using IHost host = await StartSoloAsync(connection);

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            new WolverineRuntimeDurabilityParts(host.Services).RunsDurabilityAgent.Should().BeTrue("Solo runs the durability agent");

            IMessageBus bus = host.MessageBus();
            Guid[] keys = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

            foreach (Guid key in keys)
            {
                FlakyState.Failing[key] = true;
            }

            foreach (Guid key in keys)
            {
                await bus.PublishAsync(new FlakyMessage(key));
            }

            await bus.PublishAsync(new StubbornMessage(Guid.NewGuid()));
            await WaitAsync(async () => await CountAsync(connection) == 5, "five dead letters");

            // The handler succeeds from here on: a replayed message ends handled.
            FlakyState.Failing.Clear();
            DeadLetterEnvelope[] letters = await DeadLettersAsync(store);
            string flaky = letters.First(static x => x.MessageType.Contains("Flaky", StringComparison.OrdinalIgnoreCase)).MessageType;
            Guid[] flakyIds = [.. letters.Where(x => x.MessageType == flaky).Select(static x => x.Id)];
            flakyIds.Should().HaveCount(4);

            using WolverineShellContext context = Studio(host);

            // One by id: the row is marked and, Wolverine's agent running, leaves the table and the handler ran.
            WolverineWriteResult one = await WriteAsync(context, WolverineWriteRequest.OfOne(WolverineCapability.ReplayDeadLetters, store.Store, flakyIds[0]));

            one.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 1 dead letter for replay.", 1));
            await WaitAsync(async () => await CountAsync(connection, $"id = '{flakyIds[0]}'") == 0, "the replayed row to leave wolverine_dead_letters");
            await WaitAsync(() => Task.FromResult(FlakyState.Handled.Count == 1), "the handler to run again");
            (await CountAsync(connection)).Should().Be(4, "its neighbours stayed");

            // The other three as a selection: they are replayed and handled, and the stubborn one is left.
            WolverineWriteResult selected = await WriteAsync(context, WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, store.Store, flakyIds[1..]));

            selected.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 3 dead letters for replay.", 3));
            await WaitAsync(() => Task.FromResult(FlakyState.Handled.Count == 4), "three more handled");
            FlakyState.Handled.Distinct().Should().BeEquivalentTo(keys);
            await WaitAsync(async () => await CountAsync(connection) == 1, "only the stubborn dead letter to stay");
            (await DeadLettersAsync(store)).Single().MessageType.Should().NotBe(flaky);
        }
        finally
        {
            FlakyState.Failing.Clear();
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task In_an_application_that_runs_no_durability_agent_a_replay_leaves_the_row_marked_and_the_dialog_says_so()
    {
        string connection = await fixture.CreateDatabaseAsync("wm6_marked", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            new WolverineRuntimeDurabilityParts(host.Services).RunsDurabilityAgent.Should().BeFalse("Serverless runs none");
            Guid mine = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Mine", new InvalidOperationException("one"));
            Guid other = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Other", new InvalidOperationException("two"));
            using WolverineShellContext context = Studio(host);

            WolverineWriteResult result = await WriteAsync(context, WolverineWriteRequest.OfOne(WolverineCapability.ReplayDeadLetters, store.Store, mine));

            result.Succeeded.Should().BeTrue();
            (await CountAsync(connection, $"id = '{mine}' and replayable")).Should().Be(1, "the row turned replayable");
            (await CountAsync(connection, $"id = '{other}' and replayable")).Should().Be(0);
            (await CountAsync(connection)).Should().Be(2, "no agent moved it");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task Discarding_two_selected_rows_deletes_those_two_and_leaves_the_others_untouched()
    {
        string connection = await fixture.CreateDatabaseAsync("wm6_discard", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            Guid[] ids = new Guid[4];

            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.T" + i, new InvalidOperationException("seeded " + i));
            }

            using WolverineShellContext context = Studio(host);

            WolverineWriteResult result = await WriteAsync(context, WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, store.Store, [ids[1], ids[3]]));

            result.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Discarded 2 dead letters.", 2));
            (await CountAsync(connection)).Should().Be(2);
            (await CountAsync(connection, $"id in ('{ids[0]}', '{ids[2]}')")).Should().Be(2, "the neighbours are untouched");
            (await CountAsync(connection, "replayable")).Should().Be(0);
            context.Log.Entries.Should().Contain(static x => x.EventId.Id == 9701 && x.Message.Contains("affected 2", StringComparison.Ordinal));
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_replay_gate_is_asked_about_the_types_of_the_selected_rows_read_by_their_ids_and_a_refusal_marks_nothing_in_the_database_and_the_sink_is_told()
    {
        string connection = await fixture.CreateDatabaseAsync("wm6_gate", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            Guid fine = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.PlaceOrder", new InvalidOperationException("seeded"));
            Guid paid = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.ChargeCard", new InvalidOperationException("seeded"));

            ScriptedReplayGate gate = new() { Answer = static type => type == "Seeded.ChargeCard" ? WolverineReplayVerdict.Refuse("it calls the payment provider") : WolverineReplayVerdict.Allow() };
            RecordingAuditSink sink = new();
            using WolverineShellContext context = LiveWolverine.Context(
                host,
                options => options.Capabilities = WolverineCapabilities.All(),
                more: services =>
                {
                    services.AddSingleton<IWolverineReplayGate>(gate);
                    services.AddSingleton<IWolverineAuditSink>(sink);
                });

            WolverineWriteResult refused = await WriteAsync(context, WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, store.Store, [fine, paid]));

            refused.Status.Should().Be(WolverineWriteStatus.Refused);
            refused.Sentence.Should().Contain("ChargeCard").And.Contain("it calls the payment provider");
            gate.Asked.Select(static x => x.MessageType).Should().BeEquivalentTo(["Seeded.PlaceOrder", "Seeded.ChargeCard"]);
            (await CountAsync(connection, "replayable")).Should().Be(0, "one refusal refuses the whole replay: nothing was marked");
            sink.Records.Should().ContainSingle().Which.Outcome.Should().Be(WolverineAuditOutcome.Refused);

            // Without the refused row the same gate allows, Wolverine marks the one row, and the sink is told it ran.
            WolverineWriteResult allowed = await WriteAsync(context, WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, store.Store, [fine]));

            allowed.Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 1 dead letter for replay.", 1));
            (await CountAsync(connection, $"replayable and id = '{fine}'")).Should().Be(1);
            (await CountAsync(connection, "replayable")).Should().Be(1);
            sink.Records.Select(static x => x.Outcome).Should().Equal(WolverineAuditOutcome.Refused, WolverineAuditOutcome.Succeeded);
            sink.Records[1].Affected.Should().Be(1);
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task Where_one_message_is_a_dead_letter_at_two_endpoints_a_replay_marks_and_a_discard_deletes_only_the_one_that_was_read()
    {
        string connection = await fixture.CreateDatabaseAsync("wm_two_endpoints", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");
            options.Durability.MessageIdentity = MessageIdentity.IdAndDestination;
        });

        try
        {
            new WolverineRuntimeDurabilityParts(host.Services).OneIdAtSeveralEndpoints.Should().BeTrue();
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            Uri[] endpoints = [new("local://billing"), new("local://devices")];
            Guid id = Guid.NewGuid();

            foreach (Uri endpoint in endpoints)
            {
                await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.PlaceOrder", new InvalidOperationException("seeded"), id: id, destination: endpoint);
            }

            (await CountAsync(connection, $"id = '{id}'")).Should().Be(2, "the same message failed at both");

            ScriptedReplayGate gate = new();
            using WolverineShellContext context = LiveWolverine.Context(host, static options => options.Capabilities = WolverineCapabilities.All(), more: services => services.AddSingleton<IWolverineReplayGate>(gate));

            foreach (WolverineWriteRequest request in new[]
            {
                WolverineWriteRequest.OfOne(WolverineCapability.ReplayDeadLetters, store.Store, id),
                WolverineWriteRequest.OfSelected(WolverineCapability.ReplayDeadLetters, store.Store, [id]),
            })
            {
                int before = gate.Asked.Count;
                (await WriteAsync(context, request)).Should().Be(new WolverineWriteResult(WolverineWriteStatus.Done, "Marked 1 dead letter for replay.", 1));

                string judged = gate.Asked.Skip(before).Should().ContainSingle().Which.ReceivedAt!;
                (await CountAsync(connection, $"replayable and received_at = '{judged}'")).Should().Be(1);
                (await CountAsync(connection, "replayable")).Should().Be(1, "the gate was not asked about the other endpoint");
                await ExecuteAsync(connection, "update wolverine.wolverine_dead_letters set replayable = false");
            }

            // Which of the two PostgreSQL answers with is its own choice, which an update may change: the page's request names the one it showed, and no other goes.
            string shown = (await store.MessageStore.DeadLetters.DeadLetterEnvelopeByIdAsync(id))!.ReceivedAt;
            string other = endpoints.Select(static x => x.ToString()).Single(x => x != shown);

            (await WriteAsync(context, WolverineWriteRequest.OfOne(WolverineCapability.DiscardDeadLetters, store.Store, id, receivedAt: other))).Status.Should().Be(WolverineWriteStatus.Rejected);
            (await CountAsync(connection)).Should().Be(2);

            (await WriteAsync(context, WolverineWriteRequest.OfOne(WolverineCapability.DiscardDeadLetters, store.Store, id, receivedAt: shown))).Affected.Should().Be(1);
            (await CountAsync(connection, $"received_at = '{other}'")).Should().Be(1, "the message's dead letter at the other endpoint stays");
            (await CountAsync(connection)).Should().Be(1);
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_capability_that_is_off_and_a_write_policy_that_refuses_change_nothing_in_the_database()
    {
        string connection = await fixture.CreateDatabaseAsync("wm6_refused", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            Guid id = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Mine", new InvalidOperationException("one"));
            string before = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            using (WolverineShellContext off = LiveWolverine.Context(host))
            {
                WolverineWriteResult result = await WriteAsync(off, WolverineWriteRequest.OfOne(WolverineCapability.DiscardDeadLetters, store.Store, id));

                result.Status.Should().Be(WolverineWriteStatus.NotAvailable);
                off.Log.Entries.Should().Contain(static x => x.EventId.Id == 9702);
            }

            using (WolverineShellContext refused = Studio(host, static options =>
            {
                options.StoreAuthorizationPolicy = "stores";
                options.WriteAuthorizationPolicy = "write";
            }))
            {
                refused.Authorization.Allow((policy, _) => policy == "stores");

                WolverineWriteResult result = await WriteAsync(refused, WolverineWriteRequest.OfSelected(WolverineCapability.DiscardDeadLetters, store.Store, [id]));

                result.Status.Should().Be(WolverineWriteStatus.NotFound);
                refused.Log.Entries.Should().Contain(static x => x.EventId.Id == 9703);
            }

            (await LiveWolverine.SnapshotAsync(connection, "wolverine")).Should().Be(before, "neither refusal changed a row or created an object");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
