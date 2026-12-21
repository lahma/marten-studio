using Marten;
using Marten.Storage;

using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Events;
using DataStudio.Marten.Tests.Support;
using DataStudio.Database.Services;
using DataStudio.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// "Skip event" follows the store's setting (#103): Marten 10 always creates <c>mt_events.is_skipped</c>, but the daemon honours it only with
/// <c>EnableEventSkippingInProjectionsOrSubscriptions</c> on. With it off the service refuses, in memory and before anything is read, and audits the refusal
/// (hard rule 5); with it on the same request gets past that check.
/// </summary>
/// <remarks>No database: the refusal happens before a connection would open, and this host does not resolve.</remarks>
public class SkipSettingTests
{
    private const string Unreachable = "Host=skip-setting.invalid;Database=none;Username=none;Password=none;Timeout=2";

    private static readonly DeadLetterGroupKey Group = new("Projection", "All", "Event", "Exception", "fingerprint");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Skip_event_is_refused_and_audited_when_the_store_does_not_skip_events()
    {
        await using Harness harness = await Harness.CreateAsync(skipping: false);

        Func<Task> skip = () => harness.Events.SkipEventAsync(harness.Scope, 42, Token);

        (await skip.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(EventDataService.SkippingOffMessage)
            .And.Contain("StoreOptions.Events.EnableEventSkippingInProjectionsOrSubscriptions");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Subject;
        entry.Action.Should().Be(EventDataService.SkipEventAction);
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be(EventDataService.SkippingOffMessage);
    }

    [Fact]
    public async Task Skip_event_gets_past_the_setting_when_the_store_skips_events()
    {
        await using Harness harness = await Harness.CreateAsync(skipping: true);

        Func<Task> skip = () => harness.Events.SkipEventAsync(harness.Scope, 42, Token);

        // Past the setting, it fails only where this unreachable host makes it: at the connection the column check opens.
        (await skip.Should().ThrowAsync<Exception>()).Which.Message.Should().NotBe(EventDataService.SkippingOffMessage);
    }

    [Fact]
    public async Task Skip_group_is_refused_and_audited_when_the_store_does_not_skip_events()
    {
        await using Harness harness = await Harness.CreateAsync(skipping: false);

        Func<Task> skip = () => harness.Events.SkipDeadLetterGroupAsync(harness.Scope, Group, "3", Token);

        (await skip.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(EventDataService.SkippingOffMessage);
        harness.Ring.GetLatest().Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task The_groups_dialog_is_told_the_same_before_it_reads_anything()
    {
        await using Harness harness = await Harness.CreateAsync(skipping: false);

        DeadLetterGroupSkipPlan plan = await harness.Events.DescribeDeadLetterGroupSkipAsync(harness.Scope, Group, Token);

        plan.Refusal.Should().Be(EventDataService.SkippingOffMessage);
    }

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

        public static async Task<Harness> CreateAsync(bool skipping)
        {
            var users = new TestAuthenticationStateProvider();
            users.SignIn("tester");

            var services = new ServiceCollection();
            services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
            services.AddAuthorization();
            services.AddMarten(options =>
            {
                options.Connection(Unreachable);
                options.DatabaseSchemaName = "skip_setting";
                options.Events.EnableEventSkippingInProjectionsOrSubscriptions = skipping;
                options.Events.AddEventType<DeadLetterVisibilityTests.NothingHappened>();
            });
            services.AddDataStudio().AddMarten(static options =>
            {
                options.Capabilities = MartenCapabilities.All();
                options.DiscoverTenantIds = false;
                options.QueryTimeout = TimeSpan.FromSeconds(5);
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
