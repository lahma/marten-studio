using DataStudio.Database.Services.Database;
using DataStudio.Services;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Storage;

using DataStudio.Marten.Services;
using DataStudio.Database.Services;
using DataStudio.Marten.Services.Schema;
using DataStudio.Marten.Tests.Sql;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Schema;

/// <summary>
/// Everything the Schema screen runs against a database is the whole database's - every tenant's tables and
/// partitions - whichever tenant the visitor has selected, so the policies are asked about the database with
/// no tenant, and a visitor a policy restricts to one tenant is refused. No Postgres: every refusal here
/// happens before the database is asked anything, which is the point.
/// </summary>
public class SchemaWholeDatabaseScopeTests
{
    private const string StorePolicy = "studio-store";

    private const string WritePolicy = "studio-write";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A host that hides a document type asks the database browser's gate too, and that is asked about the database as a whole as well: a write policy that allows
    /// <c>BrowseDatabase</c> for the visitor's own tenant alone refuses the scripts, and is never asked about that tenant.
    /// </summary>
    [Fact]
    public async Task A_write_policy_that_allows_one_tenant_alone_refuses_the_scripts_a_hidden_type_is_part_of()
    {
        await using Harness harness = await Harness.CreateAsync(
            static resource => resource.Capability is null || resource.TenantId == "acme",
            static options => options.IsDocumentTypeVisible = static type => type != typeof(HiddenThing));

        (await harness.Schema.DdlAsync(harness.Acme, Token)).Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);
        (await harness.Schema.CheckAsync(harness.Acme, Token)).Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);
        (await harness.Schema.PreviewAsync(harness.Acme, Token)).Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);

        harness.Policies.Calls.Where(static x => x.Policy == WritePolicy).Should().NotBeEmpty()
            .And.OnlyContain(static x => x.Resource.Capability == nameof(StudioCapability.BrowseDatabase) && x.Resource.TenantId == null);
        harness.Ring.GetLatest().Should().HaveCount(3).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.DatabaseScope()!.TenantId == null);
    }

    /// <summary>A visitor the store policy allows one tenant is refused the script, the check and the preview, as values naming the store policy.</summary>
    [Fact]
    public async Task The_script_the_check_and_the_preview_are_refused_to_a_visitor_allowed_one_tenant()
    {
        await using Harness harness = await Harness.CreateAsync(static resource => resource.TenantId == "acme");

        DdlScript ddl = await harness.Schema.DdlAsync(harness.Acme, Token);
        SchemaCheck check = await harness.Schema.CheckAsync(harness.Acme, Token);
        MigrationPreview preview = await harness.Schema.PreviewAsync(harness.Acme, Token);

        ddl.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);
        check.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);
        preview.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);

        harness.Policies.Calls.Should().OnlyContain(static x => x.Resource.TenantId == null,
            "the store policy is asked about the database as a whole first, before any tenant is looked up");
        harness.Ring.GetLatest().Where(static x => x.Action is "Generate schema script" or "Check schema" or "Preview schema migration")
            .Should().HaveCount(3).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.DatabaseScope()!.TenantId == null);
    }

    /// <summary>The document type one of these hosts hides.</summary>
    public sealed class HiddenThing
    {
        public Guid Id { get; set; }
    }

    /// <summary>A store over an unreachable host, two known tenants, every capability, and the two policies.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly AsyncServiceScope scope;

        private Harness(ServiceProvider provider, TestStoreAuthorizationService policies, string databaseId)
        {
            this.provider = provider;
            Policies = policies;
            DatabaseId = databaseId;
            scope = provider.CreateAsyncScope();
            Schema = scope.ServiceProvider.GetRequiredService<ISchemaDataService>();
        }

        public TestStoreAuthorizationService Policies { get; }

        public string DatabaseId { get; }

        public ISchemaDataService Schema { get; }

        public StudioActionLogService Ring => provider.GetRequiredService<StudioActionLogService>();

        public StudioScope Acme => new(MartenStoreRegistry.DefaultStoreKey, DatabaseId, "acme");

        public static async Task<Harness> CreateAsync(Func<MartenStoreResource, bool> rule, Action<MartenOptions>? configure = null)
        {
            var users = new TestAuthenticationStateProvider();
            users.SignIn("tester");

            var policies = new TestStoreAuthorizationService();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMarten(options =>
            {
                options.Connection(SqlTestStore.Unreachable);
                options.Policies.AllDocumentsAreMultiTenanted();
                options.Events.TenancyStyle = TenancyStyle.Conjoined;
                options.Schema.For<HiddenThing>();
            });
            services.AddDataStudio().AddMarten(options =>
            {
                options.Capabilities = MartenCapabilities.All();
                options.StoreAuthorizationPolicy = StorePolicy;
                options.WriteAuthorizationPolicy = WritePolicy;
                options.KnownTenantIds.Add("acme");
                options.KnownTenantIds.Add("globex");
                configure?.Invoke(options);
            });
            services.AddSingleton<IAuthorizationService>(policies);
            services.AddScoped<AuthenticationStateProvider>(_ => users);

            ServiceProvider provider = services.BuildServiceProvider();

            IReadOnlyList<IMartenDatabase> databases = await provider.GetRequiredService<IDocumentStore>().Storage.AllDatabases();
            policies.Allow(rule);

            return new Harness(provider, policies, databases[0].Id.Identity);
        }

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await provider.DisposeAsync();
        }
    }
}
