using System.Transactions;

using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Marten;
using Marten.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Wolverine.Marten;
using Wolverine.Persistence.Durability;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>What the host of these tests keeps about a change of its dead letters.</summary>
public sealed class HostAuditEntry
{
    /// <summary>The entry's id.</summary>
    public Guid Id { get; set; }

    /// <summary>What was done.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>How many dead letters it affected.</summary>
    public int? Affected { get; set; }
}

/// <summary>
/// The host's write hook on a real Wolverine over Marten and a real PostgreSQL (#313, D57), written as the documentation tells a host to: a <see cref="TransactionScope" /> around the module's statement and the host's own audit document. Both
/// commit or neither does, which only Npgsql's enlisting of Wolverine's own connection can prove.
/// </summary>
public class WriteHookLiveTests(WolverineFixture fixture)
{
    private sealed class Rig(IHost host, WolverineShellContext context, ScriptedWriteHook hook, RecordingAuditSink sink, string connection) : IAsyncDisposable
    {
        public ScriptedWriteHook Hook => hook;

        public RecordingAuditSink Sink => sink;

        public WolverineShellContext Context => context;

        public IMessageStore Store => LiveWolverine.Stores(host).Stores[0].MessageStore;

        public IDocumentStore Documents => host.Services.GetRequiredService<IDocumentStore>();

        public Task<Guid> SeedAsync() => LiveWolverine.SeedDeadLetterAsync(Store, "Orders.PlaceOrder", new InvalidOperationException("seeded"));

        public Task<WolverineWriteResult> WriteAsync(WolverineCapability capability, Guid id) => context.Services.GetRequiredService<WolverineDeadLetterWrites>()
            .WriteAsync(WolverineWriteRequest.OfOne(capability, LiveWolverine.Stores(host).Stores[0].Store, id), TestContext.Current.CancellationToken);

        /// <summary>The dead letter's replayable flag, or <see langword="null" /> when the row is gone; read on a connection of the test's own.</summary>
        public async Task<bool?> ReplayableAsync(Guid id)
        {
            await using NpgsqlConnection own = new(connection);
            await own.OpenAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand read = new("select replayable from wolverine.wolverine_dead_letters where id = @id", own);
            read.Parameters.AddWithValue("id", id);

            return (bool?) await read.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        }

        public async Task<IReadOnlyList<HostAuditEntry>> AuditAsync()
        {
            await using IQuerySession session = Documents.QuerySession();

            return await session.Query<HostAuditEntry>().ToListAsync(TestContext.Current.CancellationToken);
        }

        /// <summary>The hook of the documentation: the write, then the audit document, in one transaction.</summary>
        public void AuditInTheSameCommit(Action? beforeComplete = null) => hook.Behaviour = async (write, next, token) =>
        {
            using TransactionScope scope = new(
                TransactionScopeOption.Required,
                new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted },
                TransactionScopeAsyncFlowOption.Enabled);

            WolverineWriteReceipt receipt = await next(token);

            await using (IDocumentSession session = Documents.LightweightSession(SessionOptions.ForCurrentTransaction()))
            {
                session.Store(new HostAuditEntry { Id = Guid.NewGuid(), Action = write.Action.ToString(), Affected = receipt.Affected });
                await session.SaveChangesAsync(token);
            }

            beforeComplete?.Invoke();
            scope.Complete();

            return receipt;
        };

        public async ValueTask DisposeAsync()
        {
            context.Dispose();
            await host.StopAsync(TestContext.Current.CancellationToken);
            host.Dispose();
        }
    }

    private async Task<Rig> StartAsync(string database)
    {
        string connection = await fixture.CreateDatabaseAsync(database, TestContext.Current.CancellationToken);
        IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.Durability.MessageStorageSchemaName = "wolverine";
            options.Services.AddMarten(marten =>
            {
                marten.Connection(connection);
                marten.DatabaseSchemaName = "app";
                marten.Schema.For<HostAuditEntry>();
            }).IntegrateWithWolverine();
        });

        // The document's table is there before the hook runs, as an application's is: building it is no part of the write's transaction.
        await host.Services.GetRequiredService<IDocumentStore>().Storage.ApplyAllConfiguredChangesToDatabaseAsync();

        ScriptedWriteHook hook = new();
        RecordingAuditSink sink = new();
        WolverineShellContext context = LiveWolverine.Context(host, static options => options.Capabilities = WolverineCapabilities.All(), services =>
        {
            services.AddSingleton<IWolverineWriteHook>(hook);
            services.AddSingleton<IWolverineAuditSink>(sink);
        });

        return new Rig(host, context, hook, sink, connection);
    }

    [WolverineFact]
    public async Task A_replay_and_a_discard_commit_together_with_the_hosts_audit_record()
    {
        await using Rig rig = await StartAsync("wm_hook_commits");
        rig.AuditInTheSameCommit();
        Guid replayed = await rig.SeedAsync();
        Guid discarded = await rig.SeedAsync();

        WolverineWriteResult replay = await rig.WriteAsync(WolverineCapability.ReplayDeadLetters, replayed);
        WolverineWriteResult discard = await rig.WriteAsync(WolverineCapability.DiscardDeadLetters, discarded);

        (replay.Status, discard.Status).Should().Be((WolverineWriteStatus.Done, WolverineWriteStatus.Done));
        (await rig.ReplayableAsync(replayed)).Should().BeTrue();
        (await rig.ReplayableAsync(discarded)).Should().BeNull("the row is deleted");
        (await rig.AuditAsync()).Select(static x => (x.Action, x.Affected)).Should().BeEquivalentTo([("Replay", replay.Affected), ("Discard", discard.Affected)]);
        rig.Sink.Records.Select(static x => (x.Outcome, x.MessageTypes.Single())).Should().Equal((WolverineAuditOutcome.Succeeded, "Orders.PlaceOrder"), (WolverineAuditOutcome.Succeeded, "Orders.PlaceOrder"));
    }

    [WolverineFact]
    public async Task A_hook_that_throws_after_the_write_takes_both_back_and_the_outcome_is_unknown()
    {
        await using Rig rig = await StartAsync("wm_hook_rolls_back");
        rig.AuditInTheSameCommit(static () => throw new InvalidOperationException("the audit rule refused it"));
        Guid id = await rig.SeedAsync();

        (await rig.WriteAsync(WolverineCapability.ReplayDeadLetters, id)).Status.Should().Be(WolverineWriteStatus.Unknown);
        (await rig.ReplayableAsync(id)).Should().BeFalse("the replay was rolled back with the audit record");

        (await rig.WriteAsync(WolverineCapability.DiscardDeadLetters, id)).Status.Should().Be(WolverineWriteStatus.Unknown);
        (await rig.ReplayableAsync(id)).Should().BeFalse("the row is still there");

        (await rig.AuditAsync()).Should().BeEmpty();
        rig.Sink.Records.Select(static x => x.Outcome).Should().Equal(WolverineAuditOutcome.Unknown, WolverineAuditOutcome.Unknown);
        rig.Context.Log.Entries.Count(static x => x.EventId.Id == 9708).Should().Be(2);
    }

    [WolverineFact]
    public async Task A_hook_that_does_not_run_the_write_and_a_write_that_is_refused_change_nothing_in_the_database()
    {
        await using Rig rig = await StartAsync("wm_hook_skips");
        rig.Hook.Behaviour = static (_, _, _) => Task.FromResult(new WolverineWriteReceipt());
        Guid id = await rig.SeedAsync();

        (await rig.WriteAsync(WolverineCapability.DiscardDeadLetters, id)).Status.Should().Be(WolverineWriteStatus.Rejected);
        (await rig.ReplayableAsync(id)).Should().BeFalse();
        rig.Hook.Calls.Should().ContainSingle();

        rig.AuditInTheSameCommit();
        rig.Context.Options.Capabilities = WolverineCapabilities.None();
        (await rig.WriteAsync(WolverineCapability.DiscardDeadLetters, id)).Status.Should().Be(WolverineWriteStatus.NotAvailable);

        (await rig.ReplayableAsync(id)).Should().BeFalse();
        rig.Hook.Calls.Should().ContainSingle("the hook is not called for a write that was refused");
        (await rig.AuditAsync()).Should().BeEmpty();
    }

    /// <summary>The documented limit: the host's own connection, open while the statement runs, would make the transaction a distributed one, so it aborts and nothing is written.</summary>
    [WolverineFact]
    public async Task An_audit_session_that_is_open_while_the_write_runs_aborts_the_transaction_and_nothing_is_written()
    {
        await using Rig rig = await StartAsync("wm_hook_two_connections");
        rig.Hook.Behaviour = async (write, next, token) =>
        {
            using TransactionScope scope = new(TransactionScopeAsyncFlowOption.Enabled);
            await using IDocumentSession session = rig.Documents.LightweightSession(SessionOptions.ForCurrentTransaction());
            session.Store(new HostAuditEntry { Id = Guid.NewGuid(), Action = write.Action.ToString() });
            await session.SaveChangesAsync(token);
            WolverineWriteReceipt receipt = await next(token);
            scope.Complete();

            return receipt;
        };
        Guid id = await rig.SeedAsync();

        WolverineWriteResult result = await rig.WriteAsync(WolverineCapability.ReplayDeadLetters, id);

        result.Status.Should().Be(WolverineWriteStatus.Unknown, "the abort shows when the scope is disposed, after the statement had run");
        (await rig.ReplayableAsync(id)).Should().BeFalse();
        (await rig.AuditAsync()).Should().BeEmpty();
    }
}
