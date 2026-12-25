using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Tenants overview over real Fisher files: the tenants the visitor may address, placed in their files; the volumes, which are counts and so a read authorized like a write under
/// <c>BrowseDatabase</c>, audited once; and a file left exactly as it was found (D54).
/// </summary>
public class FisherTenantOverviewServiceTests
{
    private const string Action = "Read tenant volumes";

    private static readonly StudioScope Scope = new("default", "store.db", null);

    /// <summary>What a refusal of the question that names the capability says, in full: the store policy answers it where the host set no write policy, so both options are named.</summary>
    private const string WritePolicyRefusal =
        "Your account may not see this database's counts and last events. The write policy (FisherOptions.WriteAuthorizationPolicy, or StoreAuthorizationPolicy when no write policy is set) refused "
        + "BrowseDatabase for this store and database as a whole, with no tenant selected: counts and last events compare tenants with one another.";

    /// <summary>What a refusal of the store policy's own question says, in full.</summary>
    private const string StorePolicyRefusal =
        "Your account may not see this database's counts and last events. The store policy (FisherOptions.StoreAuthorizationPolicy) refused this store and database as a whole, with no tenant selected: "
        + "counts and last events compare tenants with one another.";

    /// <summary>The page's one reason, which holds for every database on it, is this one, and the cells of every row say it too.</summary>
    private static void AssertWithheldFromEveryRow(TenantOverview overview, string reason)
    {
        TenantVolumesWithheld withheld = overview.VolumesWithheld.Should().ContainSingle().Subject;
        withheld.Reason.Should().Be(reason);
        withheld.Databases.Should().BeEmpty("it holds for every database on the page, so none is named");
        overview.Rows.Should().NotBeEmpty().And.OnlyContain(x => x.Documents == TenantCell.Dash(reason) && x.Events == x.Documents && x.Streams == x.Documents && x.LastEvent == x.Documents);
    }

    private static ServiceProvider Host(string file, Action<FisherOptions>? options = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(options, services =>
        {
            register?.Invoke(services);
            services.AddFisher(o => FisherStoreFile.Configure(o, file, tenanted: true));
        });

    private static Task<TenantOverview> GetAsync(IServiceScope scope, TenantOverviewRequest? request = null, StudioScope? requested = null) =>
        scope.ServiceProvider.GetRequiredService<ITenantOverviewService>().GetAsync(requested ?? Scope, request ?? new TenantOverviewRequest(), TestContext.Current.CancellationToken);

    private static StudioActionLogEntry[] Entries(IServiceScope scope) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Action == Action)];

    private static void DenyEverything(IServiceCollection services) =>
        services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false));

    [Fact]
    public async Task With_the_capability_off_the_tenants_are_listed_and_no_volume_is_read_or_audited()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        TenantOverview overview = await GetAsync(scope);

        overview.Refusal.Should().Be(TenantOverviewRefusal.None);
        overview.Rows.Select(static x => x.TenantId).Should().Equal(FisherStoreFile.Acme, FisherStoreFile.Globex);
        overview.Rows.Should().OnlyContain(static x => x.Placement == TenantPlacement.SharedTables && x.PlacementText == FisherWords.PlacementSharedTables);
        AssertWithheldFromEveryRow(overview, FisherWords.VolumesWithheld("FisherOptions.Capabilities.BrowseDatabase", "the capability is off"));
        overview.Shared.Should().BeNull("the footer is a scan, and under the same gate");
        Entries(scope).Should().BeEmpty("nothing was read, so nothing is recorded");
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task With_the_capability_on_each_tenants_volumes_are_counted_and_the_first_read_is_audited_once()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true });
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        TenantOverview overview = await GetAsync(scope);
        _ = await GetAsync(scope);

        overview.VolumesWithheld.Should().BeEmpty();
        TenantRow acme = overview.Rows.Single(static x => x.TenantId == FisherStoreFile.Acme);
        acme.Documents.Text.Should().Be("3", "two invoices and the booking snapshot");
        acme.Events.Text.Should().Be("2");
        acme.Streams.Text.Should().Be("2");
        acme.LastEvent.Text.Should().StartWith("#");
        acme.LastEvent.At.Should().NotBeNull();
        acme.ReadProblem.Should().BeNull();
        overview.Captions.Should().Contain(FisherWords.CaptionArchived);
        overview.Shared.Should().NotBeNull();
        overview.Shared!.Collections.Should().Be(1, "the part collection is not conjoined");
        overview.Shared.Documents.Text.Should().Be("2");

        StudioActionLogEntry entry = Entries(scope).Should().ContainSingle("the same circuit reading twice records once").Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be("BrowseDatabase");
        entry.Message.Should().Contain("2 tenants").And.NotContain(FisherStoreFile.Acme, "a tenant's id is never in the ring entry");

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task ReadOnly_turns_the_volumes_off_and_says_so()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, options =>
        {
            options.Capabilities = new FisherCapabilities { BrowseDatabase = true };
            options.ReadOnly = true;
        });
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        AssertWithheldFromEveryRow(overview, FisherWords.VolumesWithheld("FisherOptions.Capabilities.BrowseDatabase", "the capability is off while ReadOnly is on"));
        Entries(scope).Should().BeEmpty();
    }

    /// <summary>With no write policy the store policy answers the question that names the capability, and the note must not send the host to an option it never set.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_policy_that_refuses_the_capability_withholds_the_volumes_reads_nothing_and_both_options_are_named(bool writePolicy)
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(
            file.FilePath,
            options =>
            {
                options.Capabilities = new FisherCapabilities { BrowseDatabase = true };
                options.StoreAuthorizationPolicy = "no-capability";
                options.WriteAuthorizationPolicy = writePolicy ? "no-capability" : null;
            },
            static services => services.AddAuthorizationBuilder().AddPolicy("no-capability", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { Capability: null })));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        overview.Rows.Should().HaveCount(2, "the store policy still lets the visitor see the tenants");
        AssertWithheldFromEveryRow(overview, WritePolicyRefusal);

        // The write gate audited the refusal itself, once for the database, and the service did not audit it again.
        StudioActionLogEntry refusal = Entries(scope).Should().ContainSingle().Subject;
        refusal.Outcome.Should().Be(StudioActionOutcome.Refused);
        refusal.Capability.Should().Be("BrowseDatabase");
    }

    /// <summary>
    /// The store policy has allowed the database before its tenants are listed, so it refuses here only when its answer changed while the page was read, or when its handler stopped answering. The note
    /// then names it and not the write policy, which is never asked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_database_the_store_policy_refuses_at_the_gate_is_withheld_and_that_policy_is_named(bool throws)
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        bool listed = false;
        bool writePolicyAsked = false;
        using ServiceProvider host = Host(
            file.FilePath,
            options =>
            {
                options.Capabilities = new FisherCapabilities { BrowseDatabase = true };
                options.StoreAuthorizationPolicy = "until-listed";
                options.WriteAuthorizationPolicy = "writes";
            },
            services => services.AddAuthorizationBuilder()
                .AddPolicy("until-listed", policy => policy.RequireAssertion(context =>
                {
                    bool tenant = context.Resource is FisherStoreResource { TenantId: not null };
                    listed |= tenant;
                    return tenant || !listed || (throws ? throw new InvalidOperationException("the handler's own words") : false);
                }))
                .AddPolicy("writes", policy => policy.RequireAssertion(_ => writePolicyAsked = true)));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        overview.Refusal.Should().Be(TenantOverviewRefusal.None);
        AssertWithheldFromEveryRow(overview, StorePolicyRefusal);
        overview.Rows.Should().HaveCount(2).And.OnlyContain(static x => x.ReadProblem == null, "nothing was read");
        overview.Shared.Should().BeNull();
        writePolicyAsked.Should().BeFalse("the write policy is not asked about a database the store policy refused");

        StudioActionLogEntry refusal = Entries(scope).Should().ContainSingle("the gate audits the refusal, once for the database").Subject;
        refusal.Outcome.Should().Be(StudioActionOutcome.Refused);
        refusal.Capability.Should().Be("BrowseDatabase");
    }

    [Fact]
    public async Task A_store_policy_that_refuses_a_tenant_leaves_it_out_and_the_listing_is_never_claimed_complete()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(
            file.FilePath,
            options => options.StoreAuthorizationPolicy = "no-globex",
            static services => services.AddAuthorizationBuilder().AddPolicy("no-globex", static policy => policy.RequireAssertion(static context => context.Resource is not FisherStoreResource { TenantId: FisherStoreFile.Globex })));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        overview.Rows.Select(static x => x.TenantId).Should().Equal(FisherStoreFile.Acme);
        overview.UnderPolicy.Should().BeTrue();
        overview.ListTruncated.Should().BeFalse();
    }

    [Fact]
    public async Task A_scope_the_store_policy_refuses_is_a_value_not_a_throw()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, options => options.StoreAuthorizationPolicy = "no", DenyEverything);
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        overview.Refusal.Should().Be(TenantOverviewRefusal.StorePolicy);
        overview.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_database_the_store_does_not_have_is_unavailable_and_the_prefix_and_the_page_select_the_rows()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath);
        using IServiceScope scope = host.CreateScope();

        (await GetAsync(scope, requested: new StudioScope("default", "nowhere.db", null))).Refusal.Should().Be(TenantOverviewRefusal.Unavailable);

        TenantOverview filtered = await GetAsync(scope, new TenantOverviewRequest { Filter = "GLO" });
        filtered.Rows.Select(static x => x.TenantId).Should().Equal(FisherStoreFile.Globex);

        TenantOverview opened = await GetAsync(scope, requested: Scope with { TenantId = FisherStoreFile.Globex });
        opened.Page.Should().Be(0);
        opened.HasNext.Should().BeFalse();
    }

    [Fact]
    public async Task A_store_that_keeps_no_tenants_says_so_and_reads_nothing()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true },
            services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false)));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope);

        overview.KeepsNoTenants.Should().BeTrue();
        overview.Rows.Should().BeEmpty();
        Entries(scope).Should().BeEmpty();
    }

    [Fact]
    public async Task A_file_per_tenant_places_each_tenant_in_its_own_database_and_counts_the_whole_file()
    {
        using TempFiles files = new();
        await using (DocumentStore seeding = DocumentStore.For(ConfigureTenantFiles(files, withLater: false)))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            await using IDocumentSession session = seeding.LightweightSession("acme");
            session.Store(new Customer { Id = Guid.NewGuid(), Name = "Ada" }, new Customer { Id = Guid.NewGuid(), Name = "Bo" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true },
            services => services.AddFisher(ConfigureTenantFiles(files)));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope, requested: new StudioScope("default", "acme", null));

        TenantRow acme = overview.Rows.Single(static x => x.TenantId == "acme");
        acme.Placement.Should().Be(TenantPlacement.OwnDatabase);
        acme.PlacementText.Should().Be(FisherWords.PlacementOwnDatabase);
        acme.DatabaseId.Should().Be("acme");
        acme.Documents.Text.Should().Be("2");
        acme.Documents.Title.Should().Be(FisherWords.VolumeDatabaseTitle);

        // UI-610 defect 2: every collection of a file that is exclusively one tenant's is that tenant's, and its row counts them whole - so none is "shared by every tenant", whichever database is selected.
        // The footer had shown the selected file's own two customers again (10 for one tenant and 18 for another on the walk's Audit store).
        overview.Shared.Should().BeNull("the 2 customers are acme's own and its row already counts them");

        // A tenant whose file nothing has made yet is shown and never opened.
        TenantRow later = overview.Rows.Single(static x => x.TenantId == "later");
        later.Documents.Title.Should().Contain("has not been created");
        File.Exists(files.FileNamed("later.db")).Should().BeFalse();

        // The audit: exactly one failed entry, for the tenant whose file is missing (the gate audits that refusal), and one success for each file that exists.
        StudioActionLogEntry[] entries = Entries(scope);
        StudioActionLogEntry missing = entries.Where(static x => x.Outcome == StudioActionOutcome.Failed).Should().ContainSingle().Subject;
        string.Join(" / ", missing.Scope.Label).Should().Contain("later");
        missing.Capability.Should().Be("BrowseDatabase");
        entries.Where(static x => x.Outcome == StudioActionOutcome.Succeeded).Select(static x => string.Join(" / ", x.Scope.Label)).Should().HaveCount(2)
            .And.Contain(static x => x.Contains("acme", StringComparison.Ordinal)).And.Contain(static x => x.Contains("globex", StringComparison.Ordinal));

        // Whichever database is selected, the footer says nothing: the figure of a file per tenant never changes with the selection (the walk's 10 for one tenant and 18 for another).
        TenantOverview other = await GetAsync(scope, requested: new StudioScope("default", "globex", null));
        other.Shared.Should().BeNull("the figure never changes with the selected database: a file per tenant shares nothing");
        other.Rows.Single(static x => x.TenantId == "acme").Documents.Text.Should().Be("2", "the rows are the same on every database's page");
    }

    /// <summary>
    /// One file's volumes are read, another's are refused, and in the second case the third's are refused by the other policy: each refused file is named with its own reason, above the table and in its row's cells,
    /// and the file nothing has created keeps its own words.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_database_that_is_refused_is_named_with_its_own_reason_beside_one_that_is_read(bool storePolicyRefusesAnother)
    {
        using TempFiles files = new();
        await using (DocumentStore seeding = DocumentStore.For(Configure))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
        }

        bool listed = false;
        using ServiceProvider host = FisherHost.Build(
            options =>
            {
                options.Capabilities = new FisherCapabilities { BrowseDatabase = true };
                options.StoreAuthorizationPolicy = "not-initech-once-listed";
                options.WriteAuthorizationPolicy = "not-globex";
            },
            services =>
            {
                services.AddAuthorizationBuilder()
                    .AddPolicy("not-globex", static policy => policy.RequireAssertion(static context => context.Resource is not FisherStoreResource { Database: "globex" }))
                    .AddPolicy("not-initech-once-listed", policy => policy.RequireAssertion(context =>
                    {
                        FisherStoreResource resource = (FisherStoreResource) context.Resource!;
                        listed |= resource.TenantId is not null;
                        return !storePolicyRefusesAnother || !listed || resource.TenantId is not null || resource.Database != "initech";
                    }));
                services.AddFisher(options =>
                {
                    Configure(options);
                });
            });
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await GetAsync(scope, requested: new StudioScope("default", "acme", null));

        overview.VolumesWithheld.Select(static x => (string.Join(" and ", x.Databases), x.Reason)).Should().Equal(
            storePolicyRefusesAnother
                ? [("globex", WritePolicyRefusal), ("initech", StorePolicyRefusal)]
                : [("globex", WritePolicyRefusal)]);

        string?[] titles = [.. overview.Rows.OrderBy(static x => x.TenantId, StringComparer.Ordinal).Select(static x => x.Documents.Title)];
        titles.Should().Equal(FisherWords.VolumeDatabaseTitle, WritePolicyRefusal, storePolicyRefusesAnother ? StorePolicyRefusal : FisherWords.VolumeDatabaseTitle);

        void Configure(StoreOptions options)
        {
            options.Schema.For<Customer>();
            options.MultiTenantedDatabases(tenants =>
            {
                foreach (string tenant in (string[]) ["acme", "globex", "initech"])
                {
                    tenants.AddTenant(tenant, files.ConnectionStringFor(tenant + ".db"));
                }
            });
        }
    }

    /// <summary>
    /// #215: an empty list is one of three states, each its own flag. A file with no table per tenant yet is Unavailable, a file with the tables and no row is "no tenant yet", and
    /// a file whose tenant columns cannot be read is a failure - not the first state, and not an empty file.
    /// </summary>
    [Fact]
    public async Task An_empty_list_is_unavailable_nothing_yet_or_failed_and_never_two_of_them()
    {
        using TempFiles absent = new();
        absent.Touch("store.db");
        using (ServiceProvider host = Host(absent.FileNamed("store.db")))
        using (IServiceScope scope = host.CreateScope())
        {
            TenantOverview overview = await GetAsync(scope);

            overview.ListUnavailable.Should().BeTrue("the file has no table that holds rows per tenant");
            (overview.ListFailed, overview.ListNothingYet).Should().Be((false, false));
        }

        using TempFiles empty = new();
        await using (DocumentStore store = DocumentStore.For(options => FisherStoreFile.Configure(options, empty.FileNamed("store.db"), tenanted: true)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
        }

        using (ServiceProvider host = Host(empty.FileNamed("store.db")))
        using (IServiceScope scope = host.CreateScope())
        {
            TenantOverview overview = await GetAsync(scope);

            overview.ListNothingYet.Should().BeTrue("the tables exist and hold no row");
            (overview.ListUnavailable, overview.ListFailed).Should().Be((false, false));
            overview.Rows.Should().BeEmpty();
        }

        // Under a store policy a visitor must not tell "no tenant rows" from "tenants I may not address": the same empty file says nothing special.
        using (ServiceProvider host = Host(
            empty.FileNamed("store.db"),
            options => options.StoreAuthorizationPolicy = "allow",
            static services => services.AddAuthorizationBuilder().AddPolicy("allow", static policy => policy.RequireAssertion(static _ => true))))
        using (IServiceScope scope = host.CreateScope())
        {
            TenantOverview overview = await GetAsync(scope);

            overview.UnderPolicy.Should().BeTrue();
            overview.ListNothingYet.Should().BeFalse("no 'no tenant yet' under a policy: it would tell the visitor there is no tenant row at all");
            overview.Rows.Should().BeEmpty();
        }

        using TempFiles broken = new();
        await File.WriteAllBytesAsync(broken.FileNamed("store.db"), [.. Enumerable.Repeat((byte) 'x', 4096)], TestContext.Current.CancellationToken);
        using (ServiceProvider host = Host(broken.FileNamed("store.db")))
        using (IServiceScope scope = host.CreateScope())
        {
            TenantOverview overview = await GetAsync(scope);

            overview.ListFailed.Should().BeTrue("a file that is not a database cannot be read, which is not 'no table holds rows per tenant'");
            (overview.ListUnavailable, overview.ListNothingYet).Should().Be((false, false));
            overview.Rows.Should().BeEmpty();
        }
    }

    private static Action<StoreOptions> ConfigureTenantFiles(TempFiles files, bool withLater = true) =>
        options =>
        {
            options.Schema.For<Customer>();
            options.MultiTenantedDatabases(tenants =>
            {
                tenants.AddTenant("acme", files.ConnectionStringFor("acme.db"));
                tenants.AddTenant("globex", files.ConnectionStringFor("globex-empty.db"));

                if (withLater)
                {
                    tenants.AddTenant("later", files.ConnectionStringFor("later.db"));
                }
            });
        };
}
