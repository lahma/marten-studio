using System.Globalization;

using DataStudio.Fisher.Tests.Sample;
using DataStudio.Sample.Fisher;
using DataStudio.Sample.Fisher.Domain;

using Fisher;

using JasperFx;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The plan's verification item and D54: a read never provisions. The test builds a folder of Fisher files through Fisher itself (the sample's own two stores and its seed), leaves one document
/// type's table out, settles the files, starts the sample over that folder (<c>FisherSample:Folder</c>: <c>AutoCreate.None</c>, no daemon, read-only studio) and walks every page as <c>admin</c>,
/// including the type with no table, the Audit store's tenant that has no file, and Schema's check and preview. Then it proves nothing was written: every database file has the same bytes, the same
/// <c>-wal</c> size and the same <c>PRAGMA data_version</c> (read on connections of the test's own that stayed open across the walk), the table is still absent, <c>audit/west.db</c> does not exist,
/// and the only files that appeared are the <c>-shm</c> and the empty <c>-wal</c> that a read-only open of a WAL database makes (D52, P208A).
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherReadNeverProvisionsBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    /// <summary>
    /// The table the test removes: <c>DROP TABLE</c> from the test's own connection, because Fisher builds every table of its configuration in one apply (<c>AutoCreate.All</c>) and has no way to
    /// leave one document type's table out of a store whose options declare it. Nothing references it, so no foreign key is touched.
    /// </summary>
    private const string AbsentTable = "fi_doc_mediaasset";

    private const string AbsentCollection = "mediaasset";

    private static readonly string[] FisherPages =
    [
        string.Empty,
        "stores",
        "tenants",
        "config",
        "documents",
        "documents/customer",
        "documents/_recent",
        "documents/order/doc?id=00000016-0005-0001-0000-000000000001",
        "events/streams",
        "events/feed",
        "events/types",
        "events/flow",
        "events/dead-letters",
        "projections",
        "schema",
    ];

    private static readonly string[] AuditPages =
    [
        "?store=IAuditStore&db=north",
        "?store=IAuditStore&db=west",
        "stores?store=IAuditStore&db=west",
        "tenants?store=IAuditStore&db=west",
        "config?store=IAuditStore&db=west",
        "documents/auditnote?store=IAuditStore&db=north",
        "documents/auditnote?store=IAuditStore&db=west",
        "events/streams?store=IAuditStore&db=west",
        "schema?store=IAuditStore&db=west",
    ];

    private static readonly string[] SchemaPages = ["schema", "schema?store=IAuditStore&db=west", "schema?store=IAuditStore&db=north"];

    private static readonly string[] SqlitePages = ["storage", "database", "database/connection", "relationships", "query"];

    [BrowserFact]
    public async Task Walking_every_page_over_files_with_a_table_and_a_tenant_file_missing_changes_nothing_and_provisions_nothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fisher-browser-readonly-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            await BuildFolderAsync(folder);

            DatabaseFiles initial = DatabaseFiles.Read(folder, null);
            initial.Files.Should().Contain(["orders.db", "audit/north.db", "audit/south.db"], "the folder was built through Fisher");
            initial.Files.Should().NotContain("audit/west.db", "nothing writes to the tenant the Audit store's directory names and no file backs");
            initial.Files.Should().NotContain(x => x.EndsWith("-wal", StringComparison.Ordinal) && initial.WalSizes[x] > 0, "the files were settled: a checkpoint left no log to read");
            await using (FisherSampleProcess host = await FisherSampleProcess.StartAsync(
                new Dictionary<string, string?> { ["FisherSample__Folder"] = folder },
                TestContext.Current.CancellationToken))
            {
                host.Folder.Should().BeNull("a configured folder makes no throwaway folder. Log: " + host.Log);
                SampleSite site = new(host, folder);

                await using (StudioPage warm = await StudioPage.SignInAsync(Fixture.Browser, site, "admin", StudioPage.WarmUpTimeout))
                {
                    // The first page of a fresh host pays for JIT and the circuit, and the studio's own read connections are the first to open the files.
                    await warm.GoAsync(site.ModuleUrl());
                    await ShowsAsync(Content(warm), "Overview");
                }

                using DatabaseFiles.Keeper keeper = new(folder);
                keeper.Count.Should().Be(3, "orders.db and the two tenant files of the Audit store");

                _ = keeper.DataVersions();
                DatabaseFiles before = DatabaseFiles.Read(folder, keeper);

                await BrowserScenario.RunAsync(Fixture.Browser, "fisher-read-never-provisions", site, "admin", async studio =>
                {
                    foreach (string page in FisherPages.Concat(AuditPages))
                    {
                        await studio.GoAsync(site.ModuleUrl(page));
                        await VisibleAsync(Content(studio).Locator("h1, h2, .ms-page, .ms-empty, .ms-alert").First);
                        await SettledAsync(studio);
                        studio.AssertClean("walking " + page);
                    }

                    // The type whose table is absent is shown as not created yet, and never created by looking at it.
                    await studio.GoAsync(site.ModuleUrl("documents/" + AbsentCollection));
                    await ShowsAsync(Content(studio), "has no table in this database yet");
                    await ShowsAsync(Content(studio), "Data Studio never creates one");

                    // It is an expected state: a neutral notice, never an error alert, and nothing to retry.
                    await VisibleAsync(Content(studio).Locator(".ms-alert-info.ms-doc-not-created[role=status]"));
                    await HasCountAsync(Content(studio).Locator(".ms-error-alert, [role=alert]"), 0);
                    await HasCountAsync(Content(studio).GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Retry" }), 0);

                    await studio.GoAsync(site.ModuleUrl("documents"));
                    await ShowsAsync(Content(studio), AbsentCollection);

                    // The Audit store's tenant with no file is shown, as one with no file.
                    await studio.GoAsync(site.ModuleUrl("tenants?store=IAuditStore&db=west"));
                    await ShowsAsync(Content(studio), "west");

                    foreach (string page in SqlitePages)
                    {
                        await studio.GoAsync(site.SqliteUrl(page));
                        await VisibleAsync(Content(studio).Locator("h1, h2, .ms-page, .ms-empty, .ms-alert").First);
                        await SettledAsync(studio);
                        studio.AssertClean("walking sqlite/" + page);
                    }

                    // Schema: check and preview, on the file with the missing table and on the tenant with no file. Never apply.
                    foreach (string schema in SchemaPages)
                    {
                        await studio.GoAsync(site.ModuleUrl(schema));
                        await studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Check schema" }).ClickAsync();
                        await ShowsNotAsync(Content(studio), "Not checked yet");
                        await studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Preview migration" }).ClickAsync();
                        await SettledAsync(studio);
                        studio.AssertClean("checking and previewing " + schema);
                    }

                    (await RailAsync(studio)).Should().NotContain("Query", "the studio is read-only over a folder somebody configured, so the console is not offered");
                    await AssertNoForeignWordsAsync(studio);
                });

                // Proof: nothing was written, nothing was provisioned.
                DatabaseFiles after = DatabaseFiles.Read(folder, keeper);

                after.Hashes.Should().NotBeEmpty();
                before.DataVersions.Should().HaveCount(3);
                ReadOnlyProof.AssertUnchanged(before, after, "a walk of every page, Schema's check and preview included");
                ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, after, "a walk of every page, Schema's check and preview included");

                after.Files.Should().NotContain("audit/west.db", "a read never creates the file of a tenant that has none");
                (await TableExistsAsync(Path.Combine(folder, "orders.db"), AbsentTable)).Should().BeFalse("a read never creates the table of a document type");

                await host.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Builds the folder through Fisher, as the sample's zero-config start does (the sample's own options and its own seed), with every
    /// connection unpooled so that no pool holds a file afterwards (P402-T), then drops the table of one document type and settles the files.
    /// </summary>
    private static async Task BuildFolderAsync(string folder)
    {
        string audit = Path.Combine(folder, SampleStore.AuditFolder);
        Directory.CreateDirectory(audit);

        ServiceCollection services = new();
        services.AddFisher(options =>
        {
            SampleStore.Configure(options, folder, createSchema: true);
            options.Connection(UnpooledPrimary(folder));
        });
        services.AddFisherStore<IAuditStore>(options =>
        {
            // The sample's own options with its schema creation on, but with the tenants named by connection string (which the options do when they may not create a directory): the folder is
            // made here, and the only pool is of those strings, which are cleared one by one below.
            SampleStore.ConfigureAudit(options, folder, createSchema: false);
            options.AutoCreateSchemaObjects = AutoCreate.All;
        });

        await using (ServiceProvider provider = services.BuildServiceProvider())
        {
            await DemoSeed.WriteAsync(provider.GetRequiredService<IDocumentStore>(), provider.GetRequiredService<IAuditStore>(), CancellationToken.None);
        }

        // Release the pools of the Audit store's tenant files, one string each, never every pool of the process.
        foreach (string tenant in SampleStore.AuditTenantIds)
        {
            using SqliteConnection pooled = new("Data Source=" + Path.Combine(audit, tenant + ".db"));
            SqliteConnection.ClearPool(pooled);
        }

        // Make one table absent, and settle each file: a TRUNCATE checkpoint leaves no log, and the last connection to close deletes it.
        foreach (string file in Directory.EnumerateFiles(folder, "*.db", SearchOption.AllDirectories))
        {
            await using SqliteConnection connection = new(UnpooledSqlite(file));
            await connection.OpenAsync();

            if (file.EndsWith("orders.db", StringComparison.Ordinal))
            {
                await ExecuteAsync(connection, "DROP TABLE " + AbsentTable);
            }

            await ExecuteAsync(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        }
    }

    private static string UnpooledPrimary(string folder) => UnpooledSqlite(Path.Combine(folder, SampleStore.PrimaryFile));

    private static string UnpooledSqlite(string path) => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        _ = await command.ExecuteNonQueryAsync();
    }

    private static async Task<bool> TableExistsAsync(string path, string table)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select count(*) from sqlite_schema where name = $name";
        command.Parameters.AddWithValue("$name", table);

        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) > 0;
    }
}
