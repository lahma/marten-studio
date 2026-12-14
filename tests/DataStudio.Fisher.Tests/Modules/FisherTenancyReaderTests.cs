using Fisher;
using Fisher.Storage;

using JasperFx;
using JasperFx.MultiTenancy;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Weasel.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// <c>FisherTenancyReader</c> on real Fisher stores over real files made in the test: it lists every tenancy's files and tenants, and every one of the calls leaves the directory as it found
/// it - no file, no directory entry, no <c>-wal</c> or <c>-shm</c>, and no tenant registered.
/// </summary>
public class FisherTenancyReaderTests
{
    private static readonly FisherTenancyReader Reader = new(Options.Create(new FisherOptions()), NullLogger<FisherTenancyReader>.Instance);

    [Fact]
    public async Task One_file_is_listed_by_its_file_name_and_shown_not_created_when_nothing_made_it()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options => options.Connection(files.ConnectionStringFor("orders.db")));
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.Kind.Should().Be(FisherTenancyKind.Single);
        listing.State.Should().Be(FisherTenantListing.Complete);
        FisherFile file = listing.Files.Should().ContainSingle().Subject;
        file.Identity.Should().Be("orders.db");
        file.FileName.Should().Be("orders.db");
        file.Exists.Should().BeFalse();
        file.TenantIds.Should().BeEmpty();
        file.ToString().Should().NotContain(files.Path, "a connection string is a secret");
        files.Entries().Should().Equal(before);
    }

    [Fact]
    public async Task Named_tenants_are_listed_by_file_and_a_shared_file_by_its_tenants()
    {
        using TempFiles files = new();
        files.Touch("b.db");
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.MultiTenantedDatabases(tenants => tenants
                .AddTenant("a", files.ConnectionStringFor("a.db"))
                .AddTenant("b", files.ConnectionStringFor("b.db"))
                .AddTenant("c", files.ConnectionStringFor("shared.db"))
                .AddTenant("d", files.ConnectionStringFor("shared.db")));
        });
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.Kind.Should().Be(FisherTenancyKind.Separate);
        listing.Files.Select(static x => x.Identity).Should().BeEquivalentTo("a", "b", "c+d");
        listing.Files.Single(static x => x.Identity == "c+d").Should().Match<FisherFile>(static x => x.IsShared && x.TenantIds.Count == 2 && x.TenantIds[0] == "c" && x.TenantIds[1] == "d" && !x.Exists);
        listing.Files.Single(static x => x.Identity == "a").Should().Match<FisherFile>(static x => !x.IsShared && x.TenantIds.Count == 1 && x.TenantIds[0] == "a" && !x.Exists);
        listing.Files.Single(static x => x.Identity == "b").Exists.Should().BeTrue();
        files.Entries().Should().Equal(before, "listing a static tenancy makes nothing");
    }

    [Fact]
    public async Task A_directory_source_lists_the_files_it_holds_and_shows_the_default_tenant_not_created()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        await using DocumentStore store = DocumentStore.For(options => options.MultiTenantedDatabasesInDirectory(files.Path));
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.Kind.Should().Be(FisherTenancyKind.Dynamic);
        listing.State.Should().Be(FisherTenantListing.Complete);
        listing.Files.Select(static x => x.Identity).Should().Equal(StorageConstants.DefaultTenantId, "acme");
        listing.Files[0].Exists.Should().BeFalse("nothing made the default tenant's file, and the studio does not");
        listing.Files[1].Exists.Should().BeTrue();
        files.Entries().Should().Equal(before);

        // Nothing was registered with the tenancy either: it holds only what its constructor read.
        store.Tenancy.AllDatabases().Select(static x => x.Identifier).Should().Equal(StorageConstants.DefaultTenantId);
    }

    [Fact]
    public async Task A_ghost_tenant_of_an_in_memory_source_is_shown_not_created_and_never_opened()
    {
        using TempFiles files = new();
        InMemoryTenantSource source = new InMemoryTenantSource()
            .Add(StorageConstants.DefaultTenantId, files.ConnectionStringFor("default.db"))
            .Add("ghost", files.ConnectionStringFor("ghost.db"));
        await using DocumentStore store = DocumentStore.For(options => options.MultiTenantedDatabasesFrom(source));
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.Files.Select(static x => x.Identity).Should().Equal(StorageConstants.DefaultTenantId, "ghost");
        listing.Files.Should().OnlyContain(static x => !x.Exists);
        files.Entries().Should().Equal(before);
        store.Tenancy.AllDatabases().Select(static x => x.Identifier).Should().Equal([StorageConstants.DefaultTenantId], "the ghost was not registered by being listed");
    }

    [Fact]
    public async Task A_source_of_the_applications_own_is_not_asked_to_list()
    {
        using TempFiles files = new();
        CountingSource source = new(files.ConnectionStringFor("default.db"));
        await using DocumentStore store = DocumentStore.For(options => options.MultiTenantedDatabasesFrom(source));
        int before = source.AllCalls;

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.State.Should().Be(FisherTenantListing.SourceNotListed);
        listing.Files.Should().ContainSingle().Which.Identity.Should().Be(StorageConstants.DefaultTenantId);
        source.AllCalls.Should().Be(before);
    }

    [Fact]
    public async Task A_registry_that_is_not_there_is_said_to_be_not_created_and_nothing_is_made()
    {
        using TempFiles files = new();
        await using DocumentStore store = RegistryStore(files, out _);
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.State.Should().Be(FisherTenantListing.RegistryNotCreated);
        listing.Files.Should().ContainSingle().Which.Should().Match<FisherFile>(static x => x.Identity == StorageConstants.DefaultTenantId && !x.Exists, "only the seeded default tenant is known");
        files.Entries().Should().Equal(before, "neither the registry file nor its table is created to find out");
        File.Exists(files.FileNamed("registry.db")).Should().BeFalse();
    }

    [Fact]
    public async Task A_registry_that_is_there_is_read_for_its_tenants_and_a_suspended_one_is_marked()
    {
        using TempFiles files = new();
        await using DocumentStore store = RegistryStore(files, out MasterTableTenantSource registry);
        await registry.AddTenantAsync("one", files.ConnectionStringFor("one.db"), TestContext.Current.CancellationToken);
        await registry.AddTenantAsync("two", files.ConnectionStringFor("two.db"), TestContext.Current.CancellationToken);
        await registry.DisableTenantAsync("two", TestContext.Current.CancellationToken);
        files.Touch("one.db");
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.State.Should().Be(FisherTenantListing.Complete);
        listing.Files.Select(static x => x.Identity).Should().Equal(StorageConstants.DefaultTenantId, "one", "two");
        listing.Files.Single(static x => x.Identity == "one").Should().Match<FisherFile>(static x => x.Exists && !x.IsDisabled);
        listing.Files.Single(static x => x.Identity == "two").Should().Match<FisherFile>(static x => !x.Exists && x.IsDisabled);
        // Reading a WAL database, which Fisher makes every file, opens its -wal and -shm even for a read-only connection (SQLite's own behaviour, which the SQLite module's reads of any
        // host file share): they are the only things that may appear, and no database file, table or row does.
        files.Entries().Where(static x => !x.EndsWith("-wal", StringComparison.Ordinal) && !x.EndsWith("-shm", StringComparison.Ordinal)).Should().Equal(
            before.Where(static x => !x.EndsWith("-wal", StringComparison.Ordinal) && !x.EndsWith("-shm", StringComparison.Ordinal)),
            "reading the registry creates no file of its own");
    }

    [Fact]
    public async Task A_registry_with_a_schema_name_is_read_from_its_own_table()
    {
        using TempFiles files = new();
        await using DocumentStore store = RegistryStore(files, out MasterTableTenantSource registry, schemaName: "reporting");
        await registry.AddTenantAsync("one", files.ConnectionStringFor("one.db"), TestContext.Current.CancellationToken);

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.State.Should().Be(FisherTenantListing.Complete);
        listing.Files.Select(static x => x.Identity).Should().Contain("one");
        FisherRegistryQueries.TableName("reporting").Should().Be("reporting_fi_tenants");
        FisherRegistryQueries.TableName(null).Should().Be("fi_tenants");
    }

    [Fact]
    public async Task A_registry_handed_to_fisher_as_a_data_source_is_not_readable()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options => options.MultiTenantedDatabasesInRegistry(registry =>
        {
            registry.DataSource = new SqliteDataSource(files.ConnectionStringFor("registry.db"));
            registry.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
        }));
        string[] before = files.Entries();

        FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

        listing.State.Should().Be(FisherTenantListing.RegistryNotReadable);
        files.Entries().Should().Equal(before);
    }

    [Fact]
    public async Task Tenants_that_are_rows_are_found_by_the_files_own_tenant_columns()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(files.ConnectionStringFor("rows.db"));
            options.AutoCreateSchemaObjects = AutoCreate.All;
            options.Schema.For<Sighting>().MultiTenanted();
        });

        FisherTenancyReader.KeepsRowsPerTenant(store).Should().BeTrue();

        FisherFile file = (await Reader.ListAsync("default", store, TestContext.Current.CancellationToken)).Files.Single();
        (await Reader.DiscoverRowTenantsAsync("default", store, file, TestContext.Current.CancellationToken)).Should().BeSameAs(TenantList.Unavailable, "a file that is not there is not opened");
        File.Exists(files.FileNamed("rows.db")).Should().BeFalse();

        await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

        foreach (string tenant in new[] { "t2", "t1", "t2" })
        {
            await using IDocumentSession session = store.LightweightSession(tenant);
            session.Store(new Sighting { Id = Guid.NewGuid(), Name = tenant });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        TenantList tenants = await Reader.DiscoverRowTenantsAsync("default", store, file, TestContext.Current.CancellationToken);

        tenants.Ids.Should().Equal("t1", "t2");
        tenants.IsTruncated.Should().BeFalse();
        tenants.Source.Should().Be(TenantListSource.Queried);
    }

    /// <summary>#215: a file that cannot be read is a failure (event 9801 at its own level), not "no tenanted table"; it is empty and complete, so no typed tenant is accepted.</summary>
    [Fact]
    public async Task A_file_that_cannot_be_read_answers_Failed_and_refuses_every_typed_tenant()
    {
        using TempFiles files = new();
        await File.WriteAllBytesAsync(files.FileNamed("broken.db"), [.. Enumerable.Repeat((byte) 'x', 4096)], TestContext.Current.CancellationToken);
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(files.ConnectionStringFor("broken.db"));
            options.Schema.For<Sighting>().MultiTenanted();
        });

        FisherFile file = (await Reader.ListAsync("default", store, TestContext.Current.CancellationToken)).Files.Single();
        file.Exists.Should().BeTrue("the premise: it is there, and unreadable");

        TenantList tenants = await Reader.DiscoverRowTenantsAsync("default", store, file, TestContext.Current.CancellationToken);

        tenants.Should().BeSameAs(TenantList.Failed);
        tenants.IsTruncated.Should().BeFalse();
        TenantList.IsAcceptable(tenants, "anyone").Should().BeFalse();
    }

    /// <summary>
    /// A store that keeps no tenant in its rows is never asked: its streams table has a tenant column all the same, and a file with a stream in it answers the default tenant, which
    /// is no tenant of the store's. The source's own gate keeps that out of the selector.
    /// </summary>
    [Fact]
    public async Task A_store_that_keeps_no_tenant_in_its_rows_is_never_asked_for_them_though_its_file_holds_a_tenant_column()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(files.ConnectionStringFor("plain.db"));
            options.AutoCreateSchemaObjects = AutoCreate.All;
            options.Schema.For<Sighting>();
        });
        await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
        await using (IDocumentSession session = store.LightweightSession())
        {
            session.Events.StartStream(Guid.NewGuid(), new SightingRecorded("one"));
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        FisherTenancyReader.KeepsRowsPerTenant(store).Should().BeFalse();

        FisherFile file = (await Reader.ListAsync("default", store, TestContext.Current.CancellationToken)).Files.Single();
        (await Reader.DiscoverRowTenantsAsync("default", store, file, TestContext.Current.CancellationToken)).Ids.Should().Equal([StorageConstants.DefaultTenantId], "the reader reads what the file says");

        FisherSource source = new(new FisherStoreRegistration("default", "Default", typeof(IDocumentStore)), store, Reader, new FisherTenantDiscovery(Reader));
        source.ShowsTenantSelector.Should().BeFalse();
        IReadOnlyList<DataStudio.Database.Services.Sources.IStudioDatabase> databases = await source.DatabasesAsync(TestContext.Current.CancellationToken);
        (await source.DiscoverTenantsAsync(databases[0], databases, TestContext.Current.CancellationToken)).Should().BeSameAs(TenantList.Unavailable);
    }

    /// <summary>A file with more tenanted tables than the studio reads says so, so that a tenant whose rows sit only in the later ones is not refused as unknown.</summary>
    [Fact]
    public async Task A_file_with_more_tenanted_tables_than_are_read_is_a_truncated_list_and_one_with_exactly_that_many_is_not()
    {
        using TempFiles files = new();
        await using (SqliteConnection connection = new(files.ConnectionStringFor("many.db")))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            Execute(connection, "create table fi_streams (id text, tenant_id text)");

            // The streams table and fifteen document tables are the sixteen the studio reads; the last of these seventeen is the one it does not.
            for (int i = 1; i <= FisherTenantQueries.MaxTenantedTables; i++)
            {
                Execute(connection, "create table fi_doc_t" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + " (id text, tenant_id text)");
            }

            Execute(connection, "insert into fi_doc_t01 values ('a', 'early')");
            Execute(connection, "insert into fi_doc_t16 values ('z', 'late')");

            TenantList truncated = FisherTenantQueries.Discover(connection, null);
            truncated.IsTruncated.Should().BeTrue("the sixteenth document table is the seventeenth tenanted table");
            truncated.Ids.Should().Equal("early");
            TenantList.IsAcceptable(truncated, "late").Should().BeTrue("a tenant the studio could not look for is not refused as unknown");

            FisherTenantQueries.TenantedTables(connection, null).Should().Match<FisherTenantQueries.TenantedTableList>(x => x.IsTruncated && x.Names.Count == FisherTenantQueries.MaxTenantedTables && x.Names[0] == "fi_streams");
        }

        await using (SqliteConnection connection = new(files.ConnectionStringFor("many.db")))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            Execute(connection, "drop table fi_doc_t16");

            TenantList whole = FisherTenantQueries.Discover(connection, null);
            whole.IsTruncated.Should().BeFalse("sixteen tenanted tables are all of them");
            whole.Ids.Should().Equal("early");
            TenantList.IsAcceptable(whole, "late").Should().BeFalse();
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>The table naming the studio reads tenants through is Fisher's own, under the default schema and under a named one.</summary>
    [Theory]
    [InlineData(null, "fi_")]
    [InlineData("main", "fi_")]
    [InlineData("reporting", "reporting_fi_")]
    public async Task The_table_names_the_studio_looks_for_are_the_ones_Fisher_makes(string? schemaName, string prefix)
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(files.ConnectionStringFor("names.db"));
            options.AutoCreateSchemaObjects = AutoCreate.All;
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Schema.For<Sighting>().MultiTenanted();

            if (schemaName is not null)
            {
                options.DatabaseSchemaName = schemaName;
            }
        });
        await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

        FisherTenantQueries.PrefixFor(schemaName).Should().Be(prefix);

        FisherFile file = (await Reader.ListAsync("default", store, TestContext.Current.CancellationToken)).Files.Single();
        List<string> tables = [];
        await using (SqliteConnection connection = new(files.ConnectionStringFor("names.db")))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            tables.AddRange(FisherTenantQueries.TenantedTables(connection, store.Options.DatabaseSchemaName).Names);
        }

        tables.Should().Contain(prefix + "streams").And.Contain(prefix + "doc_sighting");
        tables[0].Should().Be(prefix + "streams", "the event store's table comes first");
        file.Exists.Should().BeTrue();
    }

    [Fact]
    public void The_registrys_table_name_is_quoted_the_way_Fisher_quotes_it()
    {
        using TempFiles files = new();
        using DocumentStore store = RegistryStore(files, out MasterTableTenantSource registry);

        FisherRegistryQueries.IsRegistryTable(registry.Options.SchemaName, registry.QualifiedTableName).Should().BeTrue();
        FisherRegistryQueries.IsRegistryTable(registry.Options.SchemaName, "\"other\"").Should().BeFalse();
    }

    private static DocumentStore RegistryStore(TempFiles files, out MasterTableTenantSource registry, string? schemaName = null)
    {
        MasterTableTenantSource? built = null;
        DocumentStore store = DocumentStore.For(options =>
        {
            built = options.MultiTenantedDatabasesInRegistry(x =>
            {
                x.ConnectionString = files.ConnectionStringFor("registry.db");
                x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));

                if (schemaName is not null)
                {
                    x.SchemaName = schemaName;
                }
            });
        });

        registry = built!;
        return store;
    }

    private sealed class CountingSource(string defaultConnectionString) : ITenantSource
    {
        public int AllCalls { get; private set; }

        public bool TryFind(string tenantId, out TenantRegistration registration)
        {
            registration = new TenantRegistration(tenantId, tenantId == StorageConstants.DefaultTenantId ? defaultConnectionString : string.Empty);
            return tenantId == StorageConstants.DefaultTenantId;
        }

        public ValueTask<IReadOnlyList<TenantRegistration>> AllAsync(CancellationToken token = default)
        {
            AllCalls++;
            return ValueTask.FromResult<IReadOnlyList<TenantRegistration>>([]);
        }
    }
}
