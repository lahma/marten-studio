using Fisher;
using Fisher.Storage;

using JasperFx;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Projections;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Projections;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Task dj8d: a file is "exclusively one tenant's" only when its tenant list is known to be whole (<see cref="FisherFile.TenantListComplete" />). A registry read in part (the cut falls before the rows are
/// grouped by file) and a listing that is not complete (a source of the application's own, a registry not created) can leave out a tenant that shares the file, and the studio cannot know. The
/// answer decides what a pinned visitor is asked on a rebuild (<c>RequireWholeFileAsync</c>) and what the parked identities read shows them, so a wrong "exclusive" widens their reach.
/// </summary>
public class FisherFileTenantListTests
{
    private const string Pinned = "acme";

    private static readonly FisherTenancyReader Reader = new(Options.Create(new FisherOptions()), NullLogger<FisherTenancyReader>.Instance);

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    /// <summary>A resolved scope over <paramref name="file" /> of <paramref name="store" />, which is all the exclusivity rule reads (the registration is never touched).</summary>
    private static FisherResolvedScope ResolvedOver(IDocumentStore store, FisherFile file) =>
        new(new StudioScope("default", file.Identity, Pinned), null!, store, file, file.Database, [file]);

    private static FisherFile FileOf(bool complete, params string[] tenants) =>
        new("one", "Data Source=one.db", tenants, isShared: tenants.Length > 1, isDisabled: false, tenantListComplete: complete);

    // ---- the rule ----

    [Fact]
    public void A_file_of_one_tenant_is_exclusively_that_tenants_only_when_its_list_is_whole()
    {
        using TempFiles files = new();
        using DocumentStore store = DocumentStore.For(o => o.MultiTenantedDatabasesInDirectory(files.Path));

        FisherReach.IsExclusivelyTenants(ResolvedOver(store, FileOf(complete: true, Pinned)), Pinned).Should().BeTrue();
        FisherReach.IsExclusivelyTenants(ResolvedOver(store, FileOf(complete: false, Pinned)), Pinned).Should().BeFalse("the list may be missing a tenant that shares the file");
        FisherReach.IsExclusivelyTenants(ResolvedOver(store, FileOf(complete: true, Pinned, "other")), Pinned).Should().BeFalse("a shared file is never exclusive");
        FisherReach.IsExclusivelyTenants(ResolvedOver(store, FileOf(complete: true, "other")), Pinned).Should().BeFalse("a file that holds another tenant");
    }

    // ---- what each listing says ----

    [Fact]
    public async Task The_static_and_the_directory_and_in_memory_listings_are_whole_and_every_other_listing_is_not()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        files.Touch("globex.db");

        await using (DocumentStore named = DocumentStore.For(o => o.MultiTenantedDatabases(t => t.AddTenant("acme", files.ConnectionStringFor("acme.db")).AddTenant("globex", files.ConnectionStringFor("globex.db")))))
        await using (DocumentStore single = DocumentStore.For(o => o.Connection(files.ConnectionStringFor("acme.db"))))
        await using (DocumentStore directory = DocumentStore.For(o => o.MultiTenantedDatabasesInDirectory(files.Path)))
        await using (DocumentStore memory = DocumentStore.For(o => o.MultiTenantedDatabasesFrom(new InMemoryTenantSource().Add(StorageConstants.DefaultTenantId, files.ConnectionStringFor("default.db")).Add("acme", files.ConnectionStringFor("acme.db")))))
        {
            foreach (DocumentStore store in new[] { named, single, directory, memory })
            {
                FisherTenancyListing listing = await Reader.ListAsync("default", store, Token);

                listing.Files.Should().NotBeEmpty();
                listing.Files.Should().OnlyContain(static x => x.TenantListComplete, store.Tenancy.GetType().Name);
            }
        }

        await using DocumentStore own = DocumentStore.For(o => o.MultiTenantedDatabasesFrom(new OwnSource(files.ConnectionStringFor("default.db"))));
        FisherTenancyListing notListed = await Reader.ListAsync("default", own, Token);

        notListed.State.Should().Be(FisherTenantListing.SourceNotListed);
        notListed.Files.Should().ContainSingle().Which.TenantListComplete.Should().BeFalse("a source of the application's own may place any tenant in the default file");
    }

    [Fact]
    public async Task A_single_stores_file_lists_no_tenant_so_a_listed_tenant_is_always_of_a_separate_or_a_dynamic_tenancy()
    {
        using TempFiles files = new();
        files.Touch("one.db");

        // The placement branch for a file that lists one tenant, not exclusively and not shared, is reached by a list that is not whole alone: a Single store lists none, and a tenancy of the
        // application's own lists no file at all (the reader's default branch).
        await using (DocumentStore single = DocumentStore.For(o => o.Connection(files.ConnectionStringFor("one.db"))))
        await using (DocumentStore conjoined = DocumentStore.For(o =>
        {
            o.Connection(files.ConnectionStringFor("one.db"));
            o.Events.TenancyStyle = JasperFx.MultiTenancy.TenancyStyle.Conjoined;
        }))
        {
            foreach (DocumentStore store in new[] { single, conjoined })
            {
                FisherTenancyListing listing = await Reader.ListAsync("default", store, Token);

                listing.Kind.Should().Be(FisherTenancyKind.Single);
                listing.Files.Should().ContainSingle().Which.TenantIds.Should().BeEmpty("a single store's file holds a tenant as a column value, never as a listed tenant");
            }
        }

    }

    [Fact]
    public async Task A_registry_that_is_not_created_names_only_the_default_file_and_says_its_list_is_not_whole()
    {
        using TempFiles files = new();
        await using DocumentStore store = RegistryStore(files, out _);

        FisherTenancyListing listing = await Reader.ListAsync("default", store, Token);

        listing.State.Should().Be(FisherTenantListing.RegistryNotCreated);
        listing.Files.Should().ContainSingle().Which.TenantListComplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_registry_read_in_part_says_every_file_of_the_listing_is_not_whole_and_one_under_the_cap_says_it_is()
    {
        using TempFiles over = new();
        await SeedRegistryAsync(over, fillers: FisherRegistryQueries.MaxRows + 100, sharer: true);
        using TempFiles under = new();
        await SeedRegistryAsync(under, fillers: 20, sharer: false);

        await using DocumentStore overStore = RegistryStore(over, out _);
        await using DocumentStore underStore = RegistryStore(under, out _);

        FisherTenancyListing cut = await Reader.ListAsync("default", overStore, Token);
        FisherTenancyListing whole = await Reader.ListAsync("default", underStore, Token);

        cut.State.Should().Be(FisherTenantListing.Complete, "the registry was read, only in part");
        cut.Files.Should().NotBeEmpty().And.OnlyContain(static x => !x.TenantListComplete);
        whole.Files.Should().NotBeEmpty().And.OnlyContain(static x => x.TenantListComplete);
        whole.Files.Single(static x => x.TenantIds.Contains(Pinned)).TenantIds.Should().ContainSingle().Which.Should().Be(Pinned);
    }

    // ---- what it decides, on a live registry ----

    /// <summary>The cut registry's host and the scope pinned to <c>acme</c>, whose file <c>zzz</c> (past the cut) shares.</summary>
    private static async Task<(TempFiles Files, ServiceProvider Host)> CutRegistryAsync()
    {
        TempFiles files = new();
        await SeedRegistryAsync(files, fillers: FisherRegistryQueries.MaxRows + 100, sharer: true);
        files.Touch("acme.db");

        return (files, RegistryHost(files));
    }

    private static readonly StudioScope Acme = new("default", Pinned, Pinned);

    [Fact]
    public async Task A_tenant_past_the_registrys_cut_that_shares_the_pinned_tenants_file_leaves_the_file_not_exclusive()
    {
        (TempFiles files, ServiceProvider host) = await CutRegistryAsync();
        using (files)
        using (host)
        using (IServiceScope scope = host.CreateScope())
        {
            FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherScope>().ResolveAsync(Acme, null, Token);

            resolved.File.TenantIds.Should().ContainSingle().Which.Should().Be(Pinned, "the row past the cut shares this file and is missing from its list: the premise");
            resolved.File.IsShared.Should().BeFalse();
            resolved.File.TenantListComplete.Should().BeFalse();
            FisherReach.IsExclusivelyTenants(resolved, Pinned).Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_tenant_past_the_registrys_cut_that_shares_the_pinned_tenants_file_makes_the_parked_read_not_attributable()
    {
        (TempFiles files, ServiceProvider host) = await CutRegistryAsync();
        using (files)
        using (host)
        using (IServiceScope scope = host.CreateScope())
        {
            ParkedIdentityPage page = await scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>().ListAsync(Acme, new ParkedIdentityQuery { ProjectionName = "ParkTally" }, Token);
            ParkedCounts counts = await scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>().GetCountsAsync(Acme, Token);

            page.Availability.Should().Be(ParkedAvailability.NotAttributable, "this file may hold another tenant's *DEFAULT* rows");
            counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
        }
    }

    [Fact]
    public async Task A_tenant_past_the_registrys_cut_that_shares_the_pinned_tenants_file_leaves_a_rebuild_asked_the_whole_file_question()
    {
        (TempFiles files, ServiceProvider host) = await CutRegistryAsync();
        using (files)
        using (host)
        using (IServiceScope scope = host.CreateScope())
        {
            Func<Task> rebuild = () => scope.ServiceProvider.GetRequiredService<IProjectionDataService>().RebuildAsync(Acme, "ParkTally", Token);

            await rebuild.Should().ThrowAsync<StudioNotAuthorizedException>("the whole file is asked about with no tenant, and the policy refuses that");
        }
    }

    [Fact]
    public async Task The_same_registry_under_the_cap_with_the_pinned_tenant_alone_in_its_file_is_still_exclusive_and_is_not_asked_the_whole_file_question()
    {
        using TempFiles files = new();
        await SeedRegistryAsync(files, fillers: 20, sharer: false);
        files.Touch("acme.db");
        using ServiceProvider host = RegistryHost(files);
        using IServiceScope scope = host.CreateScope();

        FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherScope>().ResolveAsync(Acme, null, Token);

        resolved.File.TenantListComplete.Should().BeTrue();
        FisherReach.IsExclusivelyTenants(resolved, Pinned).Should().BeTrue();

        ParkedIdentityPage page = await scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>().ListAsync(Acme, new ParkedIdentityQuery { ProjectionName = "ParkTally" }, Token);

        page.Availability.Should().NotBe(ParkedAvailability.NotAttributable, "the file is acme's alone: its rows are read, and this file has no table yet");

        Func<Task> rebuild = () => scope.ServiceProvider.GetRequiredService<IProjectionDataService>().RebuildAsync(Acme, "ParkTally", Token);

        await rebuild.Should().ThrowAsync<StudioDaemonNotHostedException>("the call got past the reach and failed where the daemon is looked for: no coordinator is registered here");
    }

    /// <summary>The Tenants page's row of <c>acme</c> over a registry, as a visitor with the volumes on and no store policy sees it.</summary>
    private static async Task<TenantRow> AcmeRowAsync(TempFiles files)
    {
        using ServiceProvider host = FisherHost.Build(
            static o => o.Capabilities = new FisherCapabilities { BrowseDatabase = true },
            services => services.AddFisher(o =>
            {
                o.MultiTenantedDatabasesInRegistry(x =>
                {
                    x.ConnectionString = files.ConnectionStringFor("registry.db");
                    x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
                });
                o.Schema.For<Sighting>();
            }));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await scope.ServiceProvider.GetRequiredService<ITenantOverviewService>().GetAsync(new StudioScope("default", Pinned, null), new TenantOverviewRequest(), Token);

        return overview.Rows.Single(static x => x.TenantId == Pinned);
    }

    [Fact]
    public async Task The_tenants_page_does_not_call_a_file_whose_list_was_cut_the_tenants_own_and_does_not_count_the_whole_file_against_it()
    {
        using TempFiles files = new();
        await SeedRegistryAsync(files, fillers: FisherRegistryQueries.MaxRows + 100, sharer: true);
        files.Touch("acme.db");

        TenantRow acme = await AcmeRowAsync(files);

        acme.Placement.Should().Be(TenantPlacement.Shard);
        acme.PlacementText.Should().Be(FisherWords.PlacementTenantsNotAllListed);
        acme.Documents.Title.Should().Be(FisherWords.VolumeNotSingledOutNotAllListed, "the whole file's rows are not counted as this tenant's, and the file is not said to be shared");
        acme.Documents.Text.Should().NotMatchRegex("^[0-9]", "no count of the file stands in the tenant's cell");
    }

    [Fact]
    public async Task The_tenants_page_calls_the_same_registry_under_the_cap_the_tenants_own_database()
    {
        using TempFiles files = new();
        await SeedRegistryAsync(files, fillers: 20, sharer: false);
        files.Touch("acme.db");

        TenantRow acme = await AcmeRowAsync(files);

        acme.Placement.Should().Be(TenantPlacement.OwnDatabase);
        acme.PlacementText.Should().Be(FisherWords.PlacementOwnDatabase);
    }

    [Fact]
    public async Task A_source_of_the_applications_own_names_only_the_default_file_and_its_tenant_is_not_exclusive_there()
    {
        using TempFiles files = new();
        files.Touch("default.db");
        using ServiceProvider host = FisherHost.Build(
            static o => o.Capabilities = FisherCapabilities.All(),
            services => services.AddFisher(o =>
            {
                o.MultiTenantedDatabasesFrom(new OwnSource(files.ConnectionStringFor("default.db")));
                o.Schema.For<Sighting>();
            }));
        using IServiceScope scope = host.CreateScope();
        StudioScope defaultTenant = new("default", StorageConstants.DefaultTenantId, StorageConstants.DefaultTenantId);

        FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherScope>().ResolveAsync(defaultTenant, null, Token);

        resolved.File.TenantListComplete.Should().BeFalse();
        FisherReach.IsExclusivelyTenants(resolved, StorageConstants.DefaultTenantId).Should().BeFalse("other tenants may share the default file, and the studio does not ask the source");
        (await scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>().ListAsync(defaultTenant, new ParkedIdentityQuery { ProjectionName = "ParkTally" }, Token))
            .Availability.Should().Be(ParkedAvailability.NotAttributable);
    }

    [Fact]
    public async Task A_registry_that_is_not_created_leaves_the_default_tenant_non_exclusive_too()
    {
        using TempFiles files = new();
        files.Touch("default.db");
        using ServiceProvider host = RegistryHost(files);
        using IServiceScope scope = host.CreateScope();
        StudioScope defaultTenant = new("default", StorageConstants.DefaultTenantId, StorageConstants.DefaultTenantId);

        FisherResolvedScope resolved = await scope.ServiceProvider.GetRequiredService<FisherScope>().ResolveAsync(defaultTenant, null, Token);

        resolved.File.TenantListComplete.Should().BeFalse();
        FisherReach.IsExclusivelyTenants(resolved, StorageConstants.DefaultTenantId).Should().BeFalse();
        File.Exists(files.FileNamed("registry.db")).Should().BeFalse("nothing was created to find out");
    }

    // ---- one file spelled two ways, and a tenant that moved ----

    /// <summary>Writes one registry row of its own, as a host's registry holds it: the connection string exactly as spelled.</summary>
    private static async Task WriteRegistryRowAsync(TempFiles files, string sql, params (string Name, string Value)[] parameters)
    {
        await using SqliteConnection write = new("Data Source=" + files.FileNamed("registry.db") + ";Pooling=False");
        await write.OpenAsync(Token);
        await using SqliteCommand command = write.CreateCommand();
        command.CommandText = sql;

        foreach ((string name, string value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>A registry with <c>acme</c> in <c>acme.db</c> and <c>globex</c> in the same file spelled another way: <c>Data Source=./acme.db</c> beside the unpooled spelling Fisher's tests use.</summary>
    private static async Task<(DocumentStore Store, MasterTableTenantSource Registry)> TwoSpellingsRegistryAsync(TempFiles files)
    {
        DocumentStore seed = RegistryStore(files, out MasterTableTenantSource registry);
        await registry.AddTenantAsync(Pinned, files.ConnectionStringFor("acme.db"), Token);
        await WriteRegistryRowAsync(
            files,
            "insert into fi_tenants (tenant_id, connection_string, disabled) values ('globex', $cs, 0)",
            ("$cs", "Data Source=" + Path.Combine(files.Path, ".", "acme.db")));

        return (seed, registry);
    }

    [Fact]
    public async Task A_registry_whose_two_tenants_name_one_file_by_two_spellings_lists_two_files_each_read_through_its_own_string_and_neither_is_whole_or_exclusive()
    {
        using TempFiles files = new();
        (DocumentStore store, _) = await TwoSpellingsRegistryAsync(files);

        await using (store)
        {
            FisherTenancyListing listing = await Reader.ListAsync("default", store, Token);

            FisherFile acme = listing.Files.Single(static x => x.Identity == Pinned);
            FisherFile globex = listing.Files.Single(static x => x.Identity == "globex");

            acme.TenantIds.Should().ContainSingle().Which.Should().Be(Pinned, "a file is never merged with another: a wrong key must not send a read to another file");
            globex.TenantIds.Should().ContainSingle().Which.Should().Be("globex");
            acme.Database.FilePath.Should().Be(files.FileNamed("acme.db"), "each is read through its own connection string");
            globex.Database.FilePath.Should().Be(Path.Combine(files.Path, ".", "acme.db"));
            FisherFileKey.Comparer.Equals(acme.Key, globex.Key).Should().BeTrue("the premise: one path");
            acme.TenantListComplete.Should().BeFalse();
            globex.TenantListComplete.Should().BeFalse();
            FisherReach.IsExclusivelyTenants(FisherTenancyKind.Dynamic, acme, Pinned).Should().BeFalse();
            FisherReach.IsExclusivelyTenants(FisherTenancyKind.Dynamic, globex, "globex").Should().BeFalse();
            listing.Files.Where(static x => x.TenantIds[0] is not (Pinned or "globex")).Should().OnlyContain(static x => x.TenantListComplete, "the other files of the listing are untouched");
        }
    }

    [Fact]
    public async Task A_cached_parked_count_is_not_handed_on_once_a_file_that_was_whole_turns_out_to_share_its_path_with_another()
    {
        using TempFiles files = new();
        await using DocumentStore seed = RegistryStore(files, out MasterTableTenantSource registry);
        await registry.AddTenantAsync(Pinned, files.ConnectionStringFor("acme.db"), Token);
        files.Touch("acme.db");
        using ServiceProvider host = FisherHost.Build(
            static o => o.Capabilities = FisherCapabilities.All(),
            services =>
            {
                services.AddSingleton(new DataStudio.Database.Services.Live.StudioSnapshotCache(TimeProvider.System, TimeSpan.FromMinutes(5)));
                services.AddFisher(o =>
                {
                    o.MultiTenantedDatabasesInRegistry(x =>
                    {
                        x.ConnectionString = files.ConnectionStringFor("registry.db");
                        x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
                    });
                    o.Schema.For<Sighting>();
                });
            });
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();

        ParkedCounts whole = await service.GetCountsAsync(Acme, Token);

        whole.Availability.Should().NotBe(ParkedAvailability.NotAttributable, "the premise: acme's file is acme's alone, and that answer is now cached");

        // Another tenant names the same file by another spelling: acme's identity is still "acme", and its list is not whole any more.
        await WriteRegistryRowAsync(files, "insert into fi_tenants (tenant_id, connection_string, disabled) values ('globex', $cs, 0)", ("$cs", "Data Source=" + Path.Combine(files.Path, ".", "acme.db")));

        ParkedCounts after = await service.GetCountsAsync(Acme, Token);

        after.Availability.Should().Be(ParkedAvailability.NotAttributable, "the cache key carries whether the list is whole, so the earlier answer is not served");
    }

    [Fact]
    public async Task A_static_tenancy_with_two_spellings_of_one_file_lists_it_once_with_both_tenants_and_neither_is_exclusive_and_two_files_are_both_exclusive()
    {
        using TempFiles files = new();
        files.Touch("one.db");
        files.Touch("two.db");
        string respelled = "Data Source=" + Path.Combine(files.Path, ".", "one.db");

        // Fisher 2.0.0-rc.6 compares the file, not its spelling (fisher#726), and refuses two tenants in one file unless the events are conjoined (fisher#257): so the two spellings are one
        // database listing both tenants, where Fisher up to rc.5 built two, each listing one. The reader's own key for the case where a Fisher build does not fold them (one that compares paths
        // case-sensitively where the file system does not, macOS) is kept as a fail-closed guard in the listing, which no configuration reaches on Windows.
        await using DocumentStore same = DocumentStore.For(o =>
        {
            o.Events.TenancyStyle = JasperFx.MultiTenancy.TenancyStyle.Conjoined;
            o.MultiTenantedDatabases(t => t.AddTenant("acme", files.ConnectionStringFor("one.db")).AddTenant("globex", respelled));
        });
        await using DocumentStore apart = DocumentStore.For(o => o.MultiTenantedDatabases(t => t.AddTenant("acme", files.ConnectionStringFor("one.db")).AddTenant("globex", files.ConnectionStringFor("two.db"))));

        FisherTenancyListing twice = await Reader.ListAsync("default", same, Token);
        FisherTenancyListing control = await Reader.ListAsync("default", apart, Token);

        FisherFile one = twice.Files.Should().ContainSingle("Fisher folds the two spellings into one file").Subject;
        one.TenantIds.Should().Equal("acme", "globex");
        one.IsShared.Should().BeTrue();
        one.TenantListComplete.Should().BeTrue("the one database lists both, so the list is the file's");
        FisherReach.IsExclusivelyTenants(FisherTenancyKind.Separate, one, "acme").Should().BeFalse();
        FisherReach.IsExclusivelyTenants(FisherTenancyKind.Separate, one, "globex").Should().BeFalse();
        control.Files.Should().HaveCount(2);
        control.Files.Should().OnlyContain(static x => x.TenantListComplete);
        control.Files.Should().OnlyContain(x => FisherReach.IsExclusivelyTenants(FisherTenancyKind.Separate, x, x.TenantIds[0]));
    }

    /// <summary>A registry with <c>u</c> in <c>a.db</c> and <c>t</c> in <paramref name="tLivesIn" />, and a store that has resolved <c>t</c> there, as a process that has served it does.</summary>
    private static async Task<FisherTenancyListing> ListAfterTResolvedAsync(TempFiles files, string tLivesIn, string? movedTo)
    {
        await using DocumentStore store = RegistryStore(files, out MasterTableTenantSource registry);
        await registry.AddTenantAsync("u", files.ConnectionStringFor("a.db"), Token);
        await registry.AddTenantAsync("t", files.ConnectionStringFor(tLivesIn), Token);

        // Fisher caches the database it resolves for a tenant and never looks at the registry for it again.
        _ = store.Tenancy.DatabaseFor("t");

        if (movedTo is not null)
        {
            await WriteRegistryRowAsync(files, "update fi_tenants set connection_string = $cs where tenant_id = 't'", ("$cs", files.ConnectionStringFor(movedTo)));

            // The premise, before anything is read of the listing: Fisher still resolves t to the file it cached, whatever the registry says now.
            FisherFileKey.Comparer.Equals(FisherFileKey.Of(store.Tenancy.DatabaseFor("t").ConnectionString), FisherFileKey.Of(files.ConnectionStringFor(tLivesIn))).Should().BeTrue("Fisher still writes t to " + tLivesIn);
        }

        return await Reader.ListAsync("default", store, Token);
    }

    [Fact]
    public async Task A_tenant_the_registry_moved_is_still_written_to_its_old_file_so_that_file_is_not_the_one_tenant_it_still_lists()
    {
        using TempFiles files = new();

        FisherTenancyListing listing = await ListAfterTResolvedAsync(files, tLivesIn: "a.db", movedTo: "b.db");

        FisherFile a = listing.Files.Single(static x => x.TenantIds.Contains("u"));
        a.TenantIds.Should().ContainSingle().Which.Should().Be("u", "the registry now lists u alone in a.db: the premise");
        a.IsShared.Should().BeFalse();
        a.TenantListComplete.Should().BeFalse("Fisher still writes t to a.db");
        FisherReach.IsExclusivelyTenants(FisherTenancyKind.Dynamic, a, "u").Should().BeFalse();
        listing.Files.Single(static x => x.TenantIds.Contains("t")).TenantListComplete.Should().BeTrue("the listed file of t holds nothing the registry does not say");
    }

    [Fact]
    public async Task Without_the_move_the_file_of_one_tenant_is_that_tenants()
    {
        using TempFiles files = new();

        FisherTenancyListing listing = await ListAfterTResolvedAsync(files, tLivesIn: "b.db", movedTo: null);

        FisherFile a = listing.Files.Single(static x => x.TenantIds.Contains("u"));
        a.TenantIds.Should().Equal("u");
        a.TenantListComplete.Should().BeTrue();
        FisherReach.IsExclusivelyTenants(FisherTenancyKind.Dynamic, a, "u").Should().BeTrue();
    }

    // ---- support ----

    private static DocumentStore RegistryStore(TempFiles files, out MasterTableTenantSource registry)
    {
        MasterTableTenantSource? built = null;
        DocumentStore store = DocumentStore.For(options =>
        {
            built = options.MultiTenantedDatabasesInRegistry(x =>
            {
                x.ConnectionString = files.ConnectionStringFor("registry.db");
                x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
            });
        });

        registry = built!;
        return store;
    }

    /// <summary>
    /// A registry file holding <c>acme</c> in <c>acme.db</c>, <paramref name="fillers" /> tenants <c>f0000...</c> in <c>filler.db</c> and, when <paramref name="sharer" />, the tenant <c>zzz</c> in <c>acme.db</c> too. The
    /// registry reads <c>order by tenant_id</c> and keeps <see cref="FisherRegistryQueries.MaxRows" /> rows: <c>acme</c> sorts first and <c>zzz</c> last, so with more fillers than the cap <c>zzz</c> is the row past the cut.
    /// </summary>
    private static async Task SeedRegistryAsync(TempFiles files, int fillers, bool sharer)
    {
        await using (DocumentStore store = RegistryStore(files, out MasterTableTenantSource registry))
        {
            // Fisher makes the table and its seed; the filler rows are then written in one statement.
            await registry.AddTenantAsync(Pinned, files.ConnectionStringFor("acme.db"), Token);
        }

        await using SqliteConnection write = new("Data Source=" + files.FileNamed("registry.db") + ";Pooling=False");
        await write.OpenAsync(Token);
        await using SqliteCommand command = write.CreateCommand();
        command.CommandText =
            "with recursive n(i) as (select 0 union all select i + 1 from n where i < $last) " +
            "insert into fi_tenants (tenant_id, connection_string, disabled) select 'f' || printf('%05d', i), $filler, 0 from n";
        command.Parameters.AddWithValue("$last", fillers - 1);
        command.Parameters.AddWithValue("$filler", files.ConnectionStringFor("filler.db"));
        await command.ExecuteNonQueryAsync(Token);

        if (sharer)
        {
            await using SqliteCommand share = write.CreateCommand();
            share.CommandText = "insert into fi_tenants (tenant_id, connection_string, disabled) values ('zzz', $acme, 0)";
            share.Parameters.AddWithValue("$acme", files.ConnectionStringFor("acme.db"));
            await share.ExecuteNonQueryAsync(Token);
        }
    }

    /// <summary>A host over the registry, with every capability on and a store policy that admits a tenant's scope and refuses the same file with no tenant.</summary>
    private static ServiceProvider RegistryHost(TempFiles files) =>
        FisherHost.Build(
            options =>
            {
                options.Capabilities = FisherCapabilities.All();
                options.StoreAuthorizationPolicy = "a-tenant-only";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("a-tenant-only", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { TenantId: not null }));
                services.AddFisher(o =>
                {
                    o.MultiTenantedDatabasesInRegistry(x =>
                    {
                        x.ConnectionString = files.ConnectionStringFor("registry.db");
                        x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
                    });
                    o.Schema.For<Sighting>();
                });
            });

    /// <summary>A tenant source of the application's own: it answers for the default tenant and lists nothing (the studio never asks it).</summary>
    private sealed class OwnSource(string defaultConnectionString) : ITenantSource
    {
        public bool TryFind(string tenantId, out TenantRegistration registration)
        {
            registration = new TenantRegistration(tenantId, tenantId == StorageConstants.DefaultTenantId ? defaultConnectionString : string.Empty);
            return tenantId == StorageConstants.DefaultTenantId;
        }

        public ValueTask<IReadOnlyList<TenantRegistration>> AllAsync(CancellationToken token = default) => ValueTask.FromResult<IReadOnlyList<TenantRegistration>>([]);
    }
}
