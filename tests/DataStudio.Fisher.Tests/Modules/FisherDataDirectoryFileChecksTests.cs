using Fisher;
using Fisher.Storage;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Task fcdz: every check of a file on disk reads the path Microsoft.Data.Sqlite opens, <c>DataDirectory</c> included (10.0.15, <c>SqliteConnectionInternal</c>). With the host's <c>AppDomain</c> data
/// <c>DataDirectory</c> set, a file named <c>|DataDirectory|a.db</c> that exists is there, a registry at <c>|DataDirectory|registry.db</c> that exists is read, and the Schema page measures the file.
/// </summary>
[Collection(DataDirectoryIsolation.Name)]
public class FisherDataDirectoryFileChecksTests
{
    private static readonly FisherTenancyReader Reader = new(Options.Create(new FisherOptions()), NullLogger<FisherTenancyReader>.Instance);

    private static async Task With(string directory, Func<Task> body)
    {
        object? before = AppDomain.CurrentDomain.GetData("DataDirectory");
        AppDomain.CurrentDomain.SetData("DataDirectory", directory);

        try
        {
            await body();
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", before);
        }
    }

    [Fact]
    public async Task A_file_named_by_the_macro_that_exists_is_listed_as_existing_by_its_file_name()
    {
        using TempFiles files = new();
        files.Touch("orders.db");

        await With(files.Path, async () =>
        {
            await using DocumentStore store = DocumentStore.For(options => options.Connection(UnpooledSqlite.For("|DataDirectory|orders.db")));

            FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

            FisherFile file = listing.Files.Should().ContainSingle().Subject;
            file.Identity.Should().Be("orders.db", "the file's name is the resolved path's, not the macro's text");
            file.FileName.Should().Be("orders.db");
            file.Exists.Should().BeTrue("SQLite opens it under the data directory");
        });
    }

    [Fact]
    public async Task A_file_named_by_the_macro_that_is_not_there_is_still_not_created_and_nothing_is_made()
    {
        using TempFiles files = new();

        await With(files.Path, async () =>
        {
            await using DocumentStore store = DocumentStore.For(options => options.Connection(UnpooledSqlite.For("|DataDirectory|orders.db")));

            FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

            listing.Files.Should().ContainSingle().Which.Exists.Should().BeFalse();
            files.Entries().Should().BeEmpty();
        });
    }

    [Fact]
    public async Task A_registry_named_by_the_macro_that_exists_is_read_and_is_not_not_created()
    {
        using TempFiles files = new();

        await With(files.Path, async () =>
        {
            MasterTableTenantSource? registry = null;
            await using DocumentStore store = DocumentStore.For(options => registry = options.MultiTenantedDatabasesInRegistry(x =>
            {
                x.ConnectionString = UnpooledSqlite.For("|DataDirectory|registry.db");
                x.SeedDatabases.RegisterDefault(UnpooledSqlite.For("|DataDirectory|default.db"));
            }));
            await registry!.AddTenantAsync("one", UnpooledSqlite.For("|DataDirectory|one.db"), TestContext.Current.CancellationToken);
            File.Exists(files.FileNamed("registry.db")).Should().BeTrue("Fisher made the registry under the data directory");

            FisherTenancyListing listing = await Reader.ListAsync("default", store, TestContext.Current.CancellationToken);

            listing.State.Should().Be(FisherTenantListing.Complete);
            listing.Files.Select(static x => x.Identity).Should().Contain("one");
        });
    }

    [Fact]
    public async Task The_schema_page_measures_a_file_named_by_the_macro()
    {
        using TempFiles files = new();
        files.Touch("store.db");

        await With(files.Path, async () =>
        {
            using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => FisherStoreFile.Configure(o, "|DataDirectory|store.db", tenanted: false)));
            using IServiceScope scope = host.CreateScope();

            FisherSchemaCheck check = await scope.ServiceProvider.GetRequiredService<IFisherSchemaService>().CheckAsync(new StudioScope("default", "store.db", null), TestContext.Current.CancellationToken);

            check.Refusal.Should().BeNull();
            check.File!.FileName.Should().Be("store.db");
            check.File.SizeBytes.Should().Be(0, "the file is there and empty: its size is known, not unknown");
            check.Status.Should().Be(FisherSchemaStatus.Differs, "an empty file is not a Fisher database, not a missing one");
        });
    }
}
