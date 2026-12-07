using Fisher;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The parked identities' service on real Fisher files (no Docker): a projection whose fold throws for a poisoned stream is run by Fisher's own daemon, which parks the identity in
/// <c>fi_parked_identities</c>, and the service lists and counts what Fisher wrote - read-only, under the store policy, for the tenant the visitor selected, and never in a file that has no table.
/// </summary>
public class FisherParkedIdentityDataServiceTests
{
    private static readonly StudioScope Store = new("default", "store.db", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IParkedIdentityDataService ServiceOf(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();

    private static ParkedIdentityQuery Query(int offset = 0, int pageSize = 50) => new() { ProjectionName = "ParkTally", Offset = offset, PageSize = pageSize };

    [Fact]
    public async Task A_store_that_lists_says_so_and_a_failing_identity_is_listed_with_its_exception_and_counted()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);

        service.Lists.Should().BeTrue();

        ParkedIdentityPage page = await service.ListAsync(Store, Query(), Token);

        page.Availability.Should().Be(ParkedAvailability.Available);
        page.Error.Should().BeNull();
        page.HasMore.Should().BeFalse();
        ParkedIdentityRow row = page.Rows.Should().ContainSingle().Subject;
        row.ProjectionName.Should().Be("ParkTally");
        row.ProjectionVersion.Should().Be(1);
        row.ShardKey.Should().Be("All");
        row.Identity.Should().Be("poison-1");
        row.ExceptionType.Should().Contain("InvalidOperationException");
        row.ExceptionMessage.Should().Contain("The stream is poisoned: the poison-1 event");
        row.ParkedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-5), "the TEXT timestamp is read by the module's reader");
        row.FirstFailingSequence.Should().BeGreaterThan(0);

        ParkedCounts counts = await service.GetCountsAsync(Store, Token);

        counts.Availability.Should().Be(ParkedAvailability.Available);
        counts.Error.Should().BeNull();
        counts.CountOf("ParkTally").Should().Be(1, "the healthy stream is not parked");
        counts.CountOf("ParkTally", "All").Should().Be(1);
        counts.Rows.Should().ContainSingle().Which.OldestParkedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task The_list_pages_with_one_row_more_than_the_page_and_a_place_past_the_end_names_the_last_page()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"), (null, "poison-2"), (null, "poison-3"));
        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);

        ParkedIdentityPage first = await service.ListAsync(Store, Query(0, 2), Token);
        ParkedIdentityPage second = await service.ListAsync(Store, Query(2, 2), Token);
        ParkedIdentityPage beyond = await service.ListAsync(Store, Query(10, 2), Token);

        first.Rows.Should().HaveCount(2, "the extra row only answers 'is there another page'");
        first.HasMore.Should().BeTrue();
        second.Rows.Should().HaveCount(1);
        second.HasMore.Should().BeFalse();
        first.Rows.Concat(second.Rows).Select(static x => x.Identity).Should().BeEquivalentTo(["poison-1", "poison-2", "poison-3"]);
        first.Rows.Concat(second.Rows).Select(static x => x.ParkedAt).Should().BeInDescendingOrder("newest first");
        beyond.Rows.Should().BeEmpty();
        beyond.LastPageOffset.Should().Be(2);
        beyond.Total.Should().Be(3, "the page says how many are parked when it is past the end of them");
        first.Total.Should().BeNull("only a page past the end asks for the count");
    }

    [Fact]
    public async Task Only_the_projections_current_version_is_counted_and_listed()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        await using (SqliteConnection write = new("Data Source=" + file.PathOf("store.db") + ";Pooling=False"))
        {
            await write.OpenAsync(Token);
            await using SqliteCommand command = write.CreateCommand();
            command.CommandText =
                "insert into fi_parked_identities (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after) " +
                "values ('ParkTally', 2, 'All', '*DEFAULT*', 'older', 'string', 1, 1), ('Gone', 1, 'All', '*DEFAULT*', 'gone', 'string', 1, 1), ('Gone', 0, 'All', '*DEFAULT*', 'gone-at-zero', 'string', 1, 1)";
            await command.ExecuteNonQueryAsync(Token);
        }

        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);

        ParkedCounts counts = await service.GetCountsAsync(Store, Token);
        ParkedIdentityPage page = await service.ListAsync(Store, Query(), Token);
        ParkedIdentityPage gone = await service.ListAsync(Store, new ParkedIdentityQuery { ProjectionName = "Gone" }, Token);

        counts.Rows.Should().ContainSingle().Which.Should().Match<ParkedCount>(x => x.ProjectionName == "ParkTally" && x.Count == 1);
        page.Rows.Should().ContainSingle().Which.Identity.Should().Be("poison-1");
        gone.Availability.Should().Be(ParkedAvailability.UnknownProjection, "a projection the store does not register is not an empty list of one it does");
        gone.Rows.Should().BeEmpty("a projection the store no longer registers has no current version, and the read never falls back to version 0");
    }

    // ---- tenancy ----

    [Fact]
    public async Task A_conjoined_store_writes_the_tenants_own_id_and_a_pinned_scope_sees_only_its_own()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Conjoined, (FisherStoreFile.Acme, "poison-acme"), (FisherStoreFile.Globex, "poison-globex"));
        (await file.ParkedRowsAsync()).Should().Equal([(FisherStoreFile.Acme, "poison-acme"), (FisherStoreFile.Globex, "poison-globex")], "the daemon writes each identity's own tenant");

        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);
        StudioScope acme = Store with { TenantId = FisherStoreFile.Acme };

        ParkedIdentityPage all = await service.ListAsync(Store, Query(), Token);
        ParkedIdentityPage own = await service.ListAsync(acme, Query(), Token);
        ParkedCounts ownCounts = await service.GetCountsAsync(acme, Token);

        all.Rows.Select(static x => x.Identity).Should().BeEquivalentTo(["poison-acme", "poison-globex"]);
        own.Availability.Should().Be(ParkedAvailability.Available);
        own.Rows.Should().ContainSingle().Which.Identity.Should().Be("poison-acme");
        ownCounts.CountOf("ParkTally").Should().Be(1, "the count is the tenant's own, never the store-wide parked_count");
        (await service.GetCountsAsync(Store, Token)).CountOf("ParkTally").Should().Be(2);
    }

    [Fact]
    public async Task What_Fisher_writes_in_tenant_id_where_the_events_are_not_conjoined_is_the_default_tenant_not_the_tenants_own()
    {
        using FisherParkingFile perTenant = await FisherParkingFile.CreateAsync(ParkingLayout.FilePerTenant, (FisherStoreFile.Acme, "poison-acme"), (FisherStoreFile.Globex, "poison-globex"));
        using FisherParkingFile unlisted = await FisherParkingFile.CreateAsync(ParkingLayout.UnlistedSource, (FisherStoreFile.Acme, "poison-acme"), (null, "poison-default"));

        (await perTenant.ParkedRowsAsync("acme.db")).Should().Equal([("*DEFAULT*", "poison-acme")]);
        (await perTenant.ParkedRowsAsync("globex.db")).Should().Equal([("*DEFAULT*", "poison-globex")]);

        // Fisher 2.0.0-rc.6 refuses non-conjoined events in a file two tenants share, so the files of a dynamic tenancy are apart, and each says the default tenant all the same.
        (await unlisted.ParkedRowsAsync("acme.db")).Should().Equal([("*DEFAULT*", "poison-acme")]);
        (await unlisted.ParkedRowsAsync("default.db")).Should().Equal([("*DEFAULT*", "poison-default")]);
    }

    [Fact]
    public async Task A_file_that_is_exclusively_the_pinned_tenants_lists_its_rows_unfiltered()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.FilePerTenant, (FisherStoreFile.Acme, "poison-acme"), (FisherStoreFile.Globex, "poison-globex"));
        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);
        StudioScope acme = new("default", FisherStoreFile.Acme, FisherStoreFile.Acme);

        ParkedIdentityPage page = await service.ListAsync(acme, Query(), Token);
        ParkedCounts counts = await service.GetCountsAsync(acme, Token);

        page.Availability.Should().Be(ParkedAvailability.Available);
        page.Rows.Should().ContainSingle().Which.Identity.Should().Be("poison-acme", "the file is acme's alone, and its rows say *DEFAULT*");
        counts.Availability.Should().Be(ParkedAvailability.Available);
        counts.CountOf("ParkTally").Should().Be(1);
    }

    [Fact]
    public async Task A_pinned_scope_on_a_file_that_is_not_exclusively_its_tenants_is_told_so_and_nothing_is_read()
    {
        // The studio lists only the default tenant's file of an unlisted source, and cannot say its tenant list is whole.
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.UnlistedSource, (FisherStoreFile.Acme, "poison-acme"), (null, "poison-default"));
        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        StudioScope sharedFile = new("default", "*DEFAULT*", null);
        StudioScope acme = sharedFile with { TenantId = "*DEFAULT*" };

        ParkedIdentityPage page = await service.ListAsync(acme, Query(), Token);
        ParkedCounts counts = await service.GetCountsAsync(acme, Token);

        page.Availability.Should().Be(ParkedAvailability.NotAttributable);
        page.Rows.Should().BeEmpty("another tenant's failure may be in a file whose tenant list is not whole, and 'nothing parked' would be a false healthy");
        counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
        counts.Rows.Should().BeEmpty();
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));

        // The visitor with no tenant reads the file whole.
        (await service.ListAsync(sharedFile, Query(), Token)).Rows.Select(static x => x.Identity).Should().BeEquivalentTo(["poison-default"]);
        (await service.GetCountsAsync(sharedFile, Token)).CountOf("ParkTally").Should().Be(1);
    }

    // ---- the cap on the counts ----

    private static async Task InsertShardsAsync(FisherParkingFile file, int shards)
    {
        // One group per shard key: the cap is on (projection, shard, tenant) groups, and the projection is the registered one at its current version.
        await using SqliteConnection write = new("Data Source=" + file.PathOf("store.db") + ";Pooling=False");
        await write.OpenAsync(Token);
        await using SqliteCommand command = write.CreateCommand();
        command.CommandText =
            "with recursive n(i) as (select 1 union all select i + 1 from n where i < $shards) " +
            "insert into fi_parked_identities (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after) " +
            "select 'ParkTally', 1, 'S' || i, '*DEFAULT*', 'id' || i, 'string', 1, 1 from n";
        command.Parameters.AddWithValue("$shards", shards);
        await command.ExecuteNonQueryAsync(Token);
    }

    [Fact]
    public async Task Counts_that_reach_the_cap_say_they_were_cut_and_counts_at_exactly_the_cap_do_not()
    {
        using FisherParkingFile exact = await FisherParkingFile.CreateAsync(ParkingLayout.Single);
        await InsertShardsAsync(exact, ParkedIdentityLimits.MaxCountGroups);
        using FisherParkingFile over = await FisherParkingFile.CreateAsync(ParkingLayout.Single);
        await InsertShardsAsync(over, ParkedIdentityLimits.MaxCountGroups + 1);

        using ServiceProvider exactHost = exact.Host();
        using IServiceScope exactScope = exactHost.CreateScope();
        using ServiceProvider overHost = over.Host();
        using IServiceScope overScope = overHost.CreateScope();

        ParkedCounts atTheCap = await ServiceOf(exactScope).GetCountsAsync(Store, Token);
        ParkedCounts cut = await ServiceOf(overScope).GetCountsAsync(Store, Token);

        atTheCap.Error.Should().BeNull();
        atTheCap.Rows.Should().HaveCount(ParkedIdentityLimits.MaxCountGroups);
        atTheCap.Truncated.Should().BeFalse("exactly the cap is not a cut");
        cut.Error.Should().BeNull();
        cut.Rows.Should().HaveCount(ParkedIdentityLimits.MaxCountGroups, "the extra group is never kept");
        cut.Truncated.Should().BeTrue("a projection past the cut would otherwise look healthy");
    }

    [Fact]
    public async Task A_pinned_scope_answered_not_attributable_reads_nothing_not_even_a_file_that_cannot_be_read()
    {
        // The file is made by the test and opened by no one before the assertions: no daemon, no session, no Fisher call. So there is no handle or memory map of SQLite's to race, and nothing to wait on.
        using TempFiles files = new();
        string path = files.FileNamed("default.db");
        await File.WriteAllBytesAsync(path, "this is not a SQLite database, and no read may touch it"u8.ToArray(), Token);

        // The file is there, so the scope resolves, but it is not a database: any statement run on it fails.
        using ServiceProvider host = FisherHost.Build(
            static o => o.Capabilities = FisherCapabilities.All(),
            services =>
            {
                services.AddSingleton(new global::DataStudio.Database.Services.Live.StudioSnapshotCache(TimeProvider.System, TimeSpan.Zero));
                services.AddFisher(o => FisherParkingFile.Configure(o, files.Path, ParkingLayout.UnlistedSource));
            });
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);
        StudioScope sharedFile = new("default", "*DEFAULT*", null);
        StudioScope acme = sharedFile with { TenantId = "*DEFAULT*" };

        byte[] bytes = await File.ReadAllBytesAsync(path, Token);
        DateTime modified = new FileInfo(path).LastWriteTimeUtc;
        string[] entries = files.Entries();

        ParkedIdentityPage page = await service.ListAsync(acme, Query(), Token);
        ParkedCounts counts = await service.GetCountsAsync(acme, Token);

        page.Availability.Should().Be(ParkedAvailability.NotAttributable);
        page.Error.Should().BeNull("nothing was read, so nothing could fail");
        page.Rows.Should().BeEmpty();
        counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
        counts.Error.Should().BeNull();
        counts.Rows.Should().BeEmpty();
        (await File.ReadAllBytesAsync(path, Token)).Should().Equal(bytes, "no byte of the file may change (D54)");
        new FileInfo(path).Length.Should().Be(bytes.Length);
        new FileInfo(path).LastWriteTimeUtc.Should().Be(modified);
        files.Entries().Should().Equal(entries, "the pinned calls added no file beside it");

        // The control, last: the same file read for no tenant does fail, so the pinned answers above are not a file that happens to read.
        (await service.ListAsync(sharedFile, Query(), Token)).Error.Should().NotBeNull();
        (await service.GetCountsAsync(sharedFile, Token)).Error.Should().NotBeNull();
    }

    // ---- a file with no table ----

    [Fact]
    public async Task A_file_with_no_parked_table_is_not_created_and_the_read_creates_nothing()
    {
        using TempFiles files = new();
        string path = files.FileNamed("store.db");

        await using (SqliteConnection make = new(UnpooledSqlite.For(path)))
        {
            await make.OpenAsync(Token);
            await using SqliteCommand command = make.CreateCommand();
            command.CommandText = "create table unrelated (id integer primary key)";
            await command.ExecuteNonQueryAsync(Token);
        }

        using ServiceProvider host = FisherHost.Build(
            static o => o.Capabilities = FisherCapabilities.All(),
            services => services.AddFisher(o => FisherParkingFile.Configure(o, files.Path, ParkingLayout.Single)));
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = ServiceOf(scope);
        FisherFileProof before = FisherFileProof.Of(files.Path);
        FileInfo info = new(path);
        long size = info.Length;
        DateTime modified = info.LastWriteTimeUtc;

        ParkedIdentityPage page = await service.ListAsync(Store, Query(), Token);
        ParkedCounts counts = await service.GetCountsAsync(Store, Token);

        page.Availability.Should().Be(ParkedAvailability.NotCreated);
        page.Error.Should().BeNull();
        counts.Availability.Should().Be(ParkedAvailability.NotCreated);
        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(files.Path));
        new FileInfo(path).Length.Should().Be(size);
        new FileInfo(path).LastWriteTimeUtc.Should().Be(modified);

        await using SqliteConnection look = new("Data Source=" + path + ";Pooling=False;Mode=ReadOnly");
        await look.OpenAsync(Token);
        await using SqliteCommand tables = look.CreateCommand();
        tables.CommandText = "select group_concat(name) from sqlite_master where type = 'table' order by name";
        (await tables.ExecuteScalarAsync(Token)).Should().Be("unrelated", "the read made no table");
    }

    [Fact]
    public async Task A_read_of_a_file_with_parked_rows_leaves_it_as_it_found_it()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.Single, (null, "poison-1"));
        using ServiceProvider host = file.Host();
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        _ = await ServiceOf(scope).ListAsync(Store, Query(), Token);
        _ = await ServiceOf(scope).GetCountsAsync(Store, Token);

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }
}
