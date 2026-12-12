using System.Security.Cryptography;

using AngleSharp.Dom;

using Bunit;

using Microsoft.Data.Sqlite;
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
/// Opening every page of the module in a host that reads a database file leaves the file as it was (P204D, P204E): byte for byte, and with no <c>-wal</c>, <c>-shm</c> or <c>-journal</c>
/// beside it that was not there before. The studio reads through a connection of its own that is read-only and never writes a journal (D52); this is the proof that no page of the
/// browser asks for more than that. Each page waits for <b>its own content</b> - the rows' cells, the definition's text, Relationships' tables - never for its frame, so the read it
/// means to exercise has run before the files are compared; and the walk is made twice, over a rollback-journal file and over a WAL file whose <c>-wal</c> and <c>-shm</c> a host
/// connection keeps.
/// </summary>
public sealed class ReadOnlyProofTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    /// <summary>Everything about one file of the database that a read could change: how big it is, when it was last written, and what is in it.</summary>
    private sealed record Print(long Length, DateTime LastWriteUtc, string Hash);

    private static SortedDictionary<string, Print> Prints(string path)
    {
        SortedDictionary<string, Print> prints = new(StringComparer.Ordinal);

        foreach (string candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(candidate))
            {
                // Shared for reading: a host's connection may hold the file open.
                using FileStream stream = new(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                prints[Path.GetFileName(candidate)] = new Print(stream.Length, File.GetLastWriteTimeUtc(candidate), Convert.ToHexString(SHA256.HashData(stream)));
            }
        }

        return prints;
    }

    private static string[] Files(string path) =>
    [
        .. Directory.GetFiles(Path.GetDirectoryName(path)!).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal),
    ];

    [Fact]
    public async Task Every_page_and_every_read_of_the_module_leaves_a_rollback_journal_file_byte_identical_and_creates_no_sidecar_file()
    {
        using BrowserDatabase database = new(analyze: true);

        string[] before = Files(database.Path);
        SortedDictionary<string, Print> printed = Prints(database.Path);

        await WalkAsync(database.Path);

        Files(database.Path).Should().Equal(before, "no -wal, -shm or -journal file was created");
        Prints(database.Path).Should().BeEquivalentTo(printed, "the file is byte-identical, as big as it was and last written when it was");
    }

    [Fact]
    public async Task Every_page_and_every_read_of_the_module_leaves_a_WAL_file_its_wal_and_its_shm_as_they_were()
    {
        using BrowserDatabase database = new(analyze: true, wal: true);

        // The host keeps a connection open, as an application does, so the -wal and the -shm are there when the studio reads: a write it leaves in the WAL, never checkpointed.
        using SqliteConnection host = new(TestDatabase.HostString(database.Path));
        host.Open();
        TestDatabase.Execute(host, "PRAGMA wal_autocheckpoint = 0");
        TestDatabase.Execute(host, "INSERT INTO seq (label) VALUES ('in the wal')");

        string[] before = Files(database.Path);
        SortedDictionary<string, Print> printed = Prints(database.Path);

        before.Should().Contain([Path.GetFileName(database.Path) + "-wal", Path.GetFileName(database.Path) + "-shm"], "the premise: the host's connection keeps both");

        await WalkAsync(database.Path);

        Files(database.Path).Should().Equal(before);

        // The database and its log are the data: the main file and the -wal keep their size, their last write and every byte. The -shm is neither - it is the wal-index, the memory the
        // connections of one machine share, in which every reader, the host's own included, records which part of the log it is reading - so its bytes and its time move with any read
        // at all and prove nothing; its existence and its size are what is held.
        SortedDictionary<string, Print> after = Prints(database.Path);
        after.Keys.Should().Equal(printed.Keys);
        after.Where(static x => !x.Key.EndsWith("-shm", StringComparison.Ordinal)).Should().BeEquivalentTo(printed.Where(static x => !x.Key.EndsWith("-shm", StringComparison.Ordinal)), "the main file and the -wal: same size, same last write, same bytes");
        after[Path.GetFileName(database.Path) + "-shm"].Length.Should().Be(printed[Path.GetFileName(database.Path) + "-shm"].Length, "the wal-index is not grown or shrunk by a read");
    }

    /// <summary>
    /// What a tab of an object's page has when its own read has answered: no spinner in it, and its content - the rows' cells, the definition's text, the tables a graph draws, or the
    /// placeholder an empty list says.
    /// </summary>
    private static void WaitForTab(IRenderedComponent<ObjectDetail> page, string tab, string name)
    {
        page.WaitForAssertion(
            () =>
            {
                IElement body = page.Find(".ms-db-object-tab");
                body.QuerySelectorAll(".ms-loading-spinner").Should().BeEmpty("the tab's own read has not answered");

                switch (tab)
                {
                    case "rows":
                        body.QuerySelectorAll(".ms-row-grid tbody td").Should().NotBeEmpty();
                        break;

                    case "definition":
                        body.TextContent.Should().Contain("CREATE");
                        break;

                    case "triggers":
                        // `t` and the view over it have triggers; the rest answer that they have none.
                        (name is "t" or "v_t" ? body.QuerySelectorAll(".ms-db-triggers tbody .ms-db-name") : body.QuerySelectorAll(".ms-db-triggers tbody .ms-table-empty")).Should().NotBeEmpty();
                        break;

                    case "relationships":
                        body.QuerySelectorAll(".ms-db-relationships *").Should().NotBeEmpty();
                        body.QuerySelectorAll(".ms-db-relationships .ms-loading-spinner").Should().BeEmpty();
                        break;

                    default:
                        body.QuerySelectorAll("tbody td, p, dl").Should().NotBeEmpty();
                        break;
                }
            },
            Wait);
    }

    private static async Task WalkAsync(string path)
    {
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                // Everything on that a read may be: the pages, the rows and the definitions are the readings under test.
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true, ViewDefinitions = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();

        // The overview, the browser's three lists, Connection, Storage and Relationships.
        context.Navigate("studio/sqlite");
        IRenderedComponent<StudioHome> home = context.Render<StudioHome>();
        home.WaitForAssertion(() => home.FindAll(".ms-sqlite-overview-facts").Should().NotBeEmpty(), Wait);

        foreach ((string kind, string cell) in new[] { ("tables", ".ms-db-relations tbody .ms-db-name"), ("views", ".ms-db-relations tbody .ms-db-name"), ("triggers", ".ms-db-triggers tbody .ms-db-name") })
        {
            context.Navigate("studio/sqlite/database?kind=" + kind);
            IRenderedComponent<DatabaseObjects> list = context.Render<DatabaseObjects>();
            list.WaitForAssertion(() => list.FindAll(cell).Should().NotBeEmpty(), Wait);
        }

        context.Navigate("studio/sqlite/database/connection");
        IRenderedComponent<SqliteConnectionPage> connection = context.Render<SqliteConnectionPage>();
        connection.WaitForElement("#conn-library", Wait);

        context.Navigate("studio/sqlite/storage");
        IRenderedComponent<SqliteStoragePage> storage = context.Render<SqliteStoragePage>();
        storage.WaitForAssertion(() => storage.FindAll(".ms-fact-line").Should().HaveCount(2), Wait);

        context.Navigate("studio/sqlite/relationships");
        IRenderedComponent<Relationships> graph = context.Render<Relationships>();
        graph.WaitForAssertion(() => graph.Markup.Should().Contain("child_covered"), Wait);

        // A table's object page, each tab; a view's; a virtual table's; and a table with no key, by rowid.
        foreach (string tab in new[] { "rows", "columns", "keys", "triggers", "relationships", "definition" })
        {
            foreach (string name in new[] { "t", "pairs", "loose", "v_t", "docs" })
            {
                // A view has no stored table text to show on its tab other than its query, which says CREATE as well.
                context.Navigate("studio/sqlite/database/object?schema=main&name=" + name + "&tab=" + tab);
                IRenderedComponent<ObjectDetail> detail = context.Render<ObjectDetail>();
                WaitForTab(detail, tab, name);
            }
        }

        // A row's detail and its references, by a key, by a rowid and a blob's.
        foreach (string row in new[] { "t&key.id=i:1", "pairs&key.a=i:1&key.b=t:x", "loose&key.rowid=i:2", "blobs&key.rowid=i:1", "codes&key.rowid=i:1" })
        {
            context.Navigate("studio/sqlite/database/row?schema=main&name=" + row);
            IRenderedComponent<RowDetail> detail = context.Render<RowDetail>();
            detail.WaitForAssertion(() => detail.FindAll(".ms-row-kv-row").Should().NotBeEmpty(), Wait);
            detail.WaitForAssertion(() => detail.FindAll(".ms-row-detail-references .ms-loading-spinner").Should().BeEmpty(), Wait);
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
}
