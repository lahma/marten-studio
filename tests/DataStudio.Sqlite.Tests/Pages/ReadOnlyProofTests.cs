using System.Security.Cryptography;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages;
using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Components.Pages.Relationships;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>
/// Opening every page of the module in a host that reads a database file leaves the file as it was (P204D): byte for byte, and with no <c>-wal</c>, <c>-shm</c> or <c>-journal</c> beside
/// it that was not there before. The studio reads through a connection of its own that is read-only and never writes a journal (D52); this is the proof that no page of the browser
/// asks for more than that.
/// </summary>
public sealed class ReadOnlyProofTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    private string[] Files() =>
    [
        .. Directory.GetFiles(Path.GetDirectoryName(database.Path)!).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal),
    ];

    private string Digest() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(database.Path)));

    [Fact]
    public async Task Every_page_and_every_read_of_the_module_leaves_the_file_byte_identical_and_creates_no_sidecar_file()
    {
        string[] before = Files();
        string digest = Digest();
        DateTime modified = File.GetLastWriteTimeUtc(database.Path);

        await using (SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                // Everything on that a read may be: the pages, the rows and the definitions are the readings under test.
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true, ViewDefinitions = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync())
        {
            // The overview, the browser's three lists, Connection, Storage and Relationships.
            context.Navigate("studio/sqlite");
            IRenderedComponent<StudioHome> home = context.Render<StudioHome>();
            home.WaitForAssertion(() => home.Markup.Should().Contain("SQLite"), Wait);

            foreach (string kind in new[] { "tables", "views", "triggers" })
            {
                context.Navigate("studio/sqlite/database?kind=" + kind);
                IRenderedComponent<DatabaseObjects> list = context.Render<DatabaseObjects>();
                list.WaitForAssertion(() => list.FindAll(".ms-db-kind-tabs a").Should().HaveCount(3), Wait);
                list.WaitForAssertion(() => (list.FindAll(".ms-db-relations tbody tr").Count + list.FindAll(".ms-db-triggers tbody tr, table tbody tr").Count).Should().BeGreaterThan(0), Wait);
            }

            context.Navigate("studio/sqlite/database/connection");
            IRenderedComponent<SqliteConnectionPage> connection = context.Render<SqliteConnectionPage>();
            connection.WaitForAssertion(() => connection.Markup.Should().Contain("SQLite"), Wait);

            context.Navigate("studio/sqlite/storage");
            IRenderedComponent<SqliteStoragePage> storage = context.Render<SqliteStoragePage>();
            storage.WaitForElement("[data-tile='in-use']", Wait);

            context.Navigate("studio/sqlite/relationships");
            IRenderedComponent<Relationships> graph = context.Render<Relationships>();
            graph.WaitForAssertion(() => graph.Markup.Should().Contain("child_covered"), Wait);

            // A table's object page, each tab; a view's; and a table with no key, by rowid.
            foreach (string tab in new[] { "rows", "columns", "keys", "triggers", "relationships", "definition" })
            {
                foreach (string name in new[] { "t", "pairs", "loose", "v_t", "docs" })
                {
                    context.Navigate("studio/sqlite/database/object?schema=main&name=" + name + "&tab=" + tab);
                    IRenderedComponent<ObjectDetail> detail = context.Render<ObjectDetail>();
                    detail.WaitForAssertion(() => detail.FindAll(".ms-db-object-tab").Should().NotBeEmpty(), Wait);
                }
            }

            // A row's detail and its references, by a key, by a rowid and a blob's.
            foreach (string row in new[] { "t&key.id=i:1", "pairs&key.a=i:1&key.b=t:x", "loose&key.rowid=i:2", "blobs&key.rowid=i:1", "codes&key.rowid=i:1" })
            {
                context.Navigate("studio/sqlite/database/row?schema=main&name=" + row);
                IRenderedComponent<RowDetail> detail = context.Render<RowDetail>();
                detail.WaitForAssertion(() => detail.FindAll(".ms-row-detail-header, .ms-page-header").Should().NotBeEmpty(), Wait);
            }

            // The services under the pages: rows by key, by a rowid and by offset, a row's references, a definition of each kind of object and a measurement of the tables.
            using IServiceScope scope = context.Services.CreateScope();
            StudioScope studioScope = context.State.ActiveScope!;
            ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
            IDatabaseObjectService objects = scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>();
            CancellationToken token = Xunit.TestContext.Current.CancellationToken;

            (await rows.ListRowsAsync(studioScope, "main", "t", new TableRowRequest(), token)).State.Should().Be(TableRowPageState.Loaded);
            (await rows.ListRowsAsync(studioScope, "main", "loose", new TableRowRequest(), token)).State.Should().Be(TableRowPageState.Loaded);
            (await rows.ListRowsAsync(studioScope, "main", "loose", new TableRowRequest { Paging = TableRowPagingPreference.Offset, Offset = 1 }, token)).State.Should().Be(TableRowPageState.Loaded);
            (await rows.ListRowsAsync(studioScope, "main", "loose", new TableRowRequest { Filter = "label = twenty" }, token)).State.Should().Be(TableRowPageState.Loaded);
            (await rows.GetRowAsync(studioScope, "main", "t", new Dictionary<string, string> { ["id"] = "i:1" }, token)).Found.Should().BeTrue();
            (await rows.GetRowAsync(studioScope, "main", "loose", new Dictionary<string, string> { ["rowid"] = "i:1" }, token)).Found.Should().BeTrue();
            (await rows.GetReferencesAsync(studioScope, "main", "child_covered", new Dictionary<string, string> { ["id"] = "i:1" }, token)).Should().NotBeNull();
            (await objects.GetDefinitionAsync(studioScope, new DatabaseObjectRef(DatabaseObjectKind.Table, "main", "pairs"), token)).Refusal.Should().Be(DatabaseRefusal.None);
            (await objects.GetDefinitionAsync(studioScope, new DatabaseObjectRef(DatabaseObjectKind.View, "main", "v_t"), token)).Refusal.Should().Be(DatabaseRefusal.None);
            (await objects.GetDefinitionAsync(studioScope, new DatabaseObjectRef(DatabaseObjectKind.Trigger, "main", "trg_t_ai", Table: "t"), token)).Refusal.Should().Be(DatabaseRefusal.None);
            (await scope.ServiceProvider.GetRequiredService<ISqliteStorageReader>().MeasureTablesAsync(studioScope, token)).Refusal.Should().BeNull("it ran: measured, or said this library has no dbstat");
        }

        Files().Should().Equal(before, "no -wal, -shm or -journal file was created");
        Digest().Should().Be(digest, "the file is byte-identical");
        File.GetLastWriteTimeUtc(database.Path).Should().Be(modified);
    }
}
