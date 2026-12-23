using DataStudio.Services;
using Marten;
using Marten.Exceptions;
using Marten.Storage;

using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Events;
using DataStudio.Marten.Tests.Services;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// SEC1 L4 for the event writes: a write whose scope the policies passed but the resolver cannot find - no such store,
/// no such database, a store that will not build - is audited as failed before it is thrown, as every other refusal of
/// <c>EventDataService.MutateAsync</c> is (hard rule 5).
/// </summary>
/// <remarks>
/// Before, those three escaped the write with nothing in the ring: an audit that only records what got as far as the
/// operation cannot say what somebody tried. They still fail closed - the exception is the caller's, as it was. No
/// database: every one of them is refused before a connection would open.
/// </remarks>
public class EventMutationScopeAuditTests
{
    private const string Unreachable =
        "Host=sec1-event-mutation-audit.invalid;Database=none;Username=none;Password=none;Timeout=2";

    private static readonly Guid LetterId = new("44444444-5555-4666-8777-888888888888");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("nosuchstore", "", "No Marten store is registered under 'nosuchstore'")]
    [InlineData("default", "nosuchdb", "has no database with identity 'nosuchdb'")]
    public async Task A_write_to_a_scope_that_names_nothing_here_is_audited_as_failed_and_still_refused(
        string storeKey,
        string databaseId,
        string said)
    {
        await using Harness harness = await Harness.CreateAsync();

        Func<Task> discard = () => harness.Events.DiscardDeadLetterAsync(new StudioScope(storeKey, databaseId, null), LetterId, Token);

        (await discard.Should().ThrowAsync<KeyNotFoundException>()).Which.Message.Should().Contain(said);

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle("refused before the operation, and recorded").Subject;
        entry.Action.Should().Be(EventDataService.DiscardDeadLetterAction);
        entry.Target.Should().Be(LetterId.ToString());
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Contain(said);
        entry.Capability.Should().Be(nameof(StudioCapability.ManageDeadLetters));
        entry.DatabaseScope()!.StoreKey.Should().Be(storeKey, "recorded against the scope that was asked for");
    }

    [Fact]
    public async Task A_write_to_a_store_that_will_not_build_is_audited_as_failed_and_still_refused()
    {
        await using Harness harness = await Harness.CreateAsync(static services =>
            services.AddSingleton<MartenStoreRegistryTest.IBrokenStore>(
                static _ => throw new InvalidOperationException("no connection string was configured")));

        Func<Task> skip = () => harness.Events.SkipEventAsync(
            new StudioScope(nameof(MartenStoreRegistryTest.IBrokenStore), string.Empty, null), 5, Token);

        (await skip.Should().ThrowAsync<StudioStoreUnavailableException>()).Which.Message.Should().Contain("could not be built");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Subject;
        entry.Action.Should().Be(EventDataService.SkipEventAction);
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Contain(nameof(InvalidOperationException)).And.NotContain("no connection string was configured");
        entry.Capability.Should().Be(nameof(StudioCapability.ManageDeadLetters));
    }

    /// <summary>
    /// The control: a scope the resolver finds is not refused here, and reaches the operation - which, against this
    /// unreachable host, fails on its read of the dead letter, not in the resolver.
    /// </summary>
    [Fact]
    public async Task A_scope_the_resolver_finds_reaches_the_operation()
    {
        await using Harness harness = await Harness.CreateAsync();

        Func<Task> discard = () => harness.Events.DiscardDeadLetterAsync(harness.Scope, LetterId, Token);

        await discard.Should().ThrowAsync<MartenCommandException>("nothing listens at the store's address");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().NotContain("has no database with identity");
    }

    /// <summary>A studio over a store with an active event store that is never connected to.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        private Harness(ServiceProvider provider, StudioScope studioScope)
        {
            this.provider = provider;
            scope = provider.CreateScope();
            Scope = studioScope;
        }

        public IEventDataService Events => scope.ServiceProvider.GetRequiredService<IEventDataService>();

        public StudioActionLogService Ring => provider.GetRequiredService<StudioActionLogService>();

        public StudioScope Scope { get; }

        public static async Task<Harness> CreateAsync(Action<IServiceCollection>? configure = null)
        {
            var users = new TestAuthenticationStateProvider();
            users.SignIn("tester");

            var services = new ServiceCollection();
            services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
            services.AddAuthorization();
            services.AddMarten(options =>
            {
                options.Connection(Unreachable);
                options.DatabaseSchemaName = "sec1_mutation_audit";
                options.Events.AddEventType<DeadLetterVisibilityTests.NothingHappened>();
            });

            configure?.Invoke(services);

            services.AddDataStudio().AddMarten(static options =>
            {
                options.Capabilities = MartenCapabilities.All();
                options.QueryTimeout = TimeSpan.FromSeconds(5);
                options.DiscoverTenantIds = false;
                options.KnownTenantIds.Add("acme");
            });

            services.AddScoped<AuthenticationStateProvider>(_ => users);

            ServiceProvider provider = services.BuildServiceProvider();

            IReadOnlyList<IMartenDatabase> databases = await provider.GetRequiredService<IDocumentStore>().Storage.AllDatabases();

            return new Harness(provider, new StudioScope(MartenStoreRegistry.DefaultStoreKey, databases[0].Id.Identity, null));
        }

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
        }
    }
}
