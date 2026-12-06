using Fisher;

using JasperFx.Events.Projections;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Events;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Events;

using EventPage = DataStudio.StoreKit.Services.Events.EventPage;

namespace DataStudio.Fisher.Tests.Services.Events;

/// <summary>A strong-typed identity, which Fisher 2.0.0-rc.5 turns into a tag type on its own (<c>Events.AutoDiscoverTagTypes</c>, on by default).</summary>
public readonly record struct DiscoveredRoomId(Guid Value);

public record DiscoveredRoomOpened(string Name);

/// <summary>An aggregate keyed by <see cref="DiscoveredRoomId" />: the projection identity the discovery reads.</summary>
public class DiscoveredRoom
{
    public DiscoveredRoomId Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public static DiscoveredRoom Create(DiscoveredRoomOpened opened) => new() { Name = opened.Name };
}

/// <summary>
/// A tag type the store's options declare because Fisher 2.0.0-rc.5 discovered it, over a file that has no table for it (made with discovery off, as a file made before rc.5 or under
/// <c>AutoCreate.None</c> is): the tag model lists it as not created, the feed's tags load, a filter on it says the table is not in the file, the Schema page shows the table pending, and none of
/// that creates it (D54). Over a file migrated with discovery on, the same type has its table.
/// </summary>
public class FisherDiscoveredTagTypeTests
{
    private const string Suffix = "discovered_room_id";

    private static readonly StudioScope Plain = new("default", "store.db", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void Configure(StoreOptions options, string file, bool discover)
    {
        options.Connection(UnpooledSqlite.For(file));
        options.Events.AutoDiscoverTagTypes = discover;
        options.Projections.Snapshot<DiscoveredRoom>(SnapshotLifecycle.Inline);
    }

    /// <summary>Makes a file with one room opened, by a store that discovers tag types or not, and disposes the store.</summary>
    private static async Task<string> MakeFileAsync(bool discover)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "store.db");

        await using DocumentStore store = DocumentStore.For(o => Configure(o, file, discover));
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        await using IDocumentSession session = store.LightweightSession();
        session.Events.StartStream<DiscoveredRoom>(Guid.NewGuid(), new DiscoveredRoomOpened("North"));
        await session.SaveChangesAsync();

        return folder;
    }

    /// <summary>The host as the application has it after rc.5: the store the host declares discovers tag types, whatever the file was made with.</summary>
    private static ServiceProvider Host(string folder) =>
        FisherHost.Build(null, services => services.AddFisher(o => Configure(o, Path.Combine(folder, "store.db"), discover: true)));

    private static async Task<string> CatalogAsync(string folder)
    {
        await using SqliteConnection connection = new("Data Source=" + Path.Combine(folder, "store.db") + ";Pooling=False;Mode=ReadOnly");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select type || ' ' || name || ' ' || coalesce(sql, '') from sqlite_master order by type, name";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        List<string> rows = [];

        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return string.Join('\n', rows);
    }

    private static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // The machine cleans the temporary folder.
        }
    }

    [Fact]
    public async Task A_discovered_tag_type_the_file_has_no_table_for_is_listed_as_not_created_and_its_tags_load_and_a_filter_names_the_missing_table()
    {
        string folder = await MakeFileAsync(discover: false);

        try
        {
            (await CatalogAsync(folder)).Should().NotContain(Suffix, "the file was made before the type was discovered");

            using ServiceProvider host = Host(folder);
            using IServiceScope scope = host.CreateScope();
            FisherEventDataService events = scope.ServiceProvider.GetRequiredService<FisherEventDataService>();

            EventTagTypeList list = await events.ListTagTypesAsync(Plain, Token);

            list.Error.Should().BeNull();
            list.Storage.Should().Be(EventTagStorage.TagTables);
            EventTagTypeInfo room = list.Types.Should().ContainSingle().Subject;
            room.Suffix.Should().Be(Suffix);
            room.AggregateName.Should().Contain(nameof(DiscoveredRoom));
            room.TableExists.Should().BeFalse("nothing created the table, and nothing in a read will");

            EventPage page = await events.GetFeedAsync(Plain, new EventFeedRequest(), Token);

            page.Rows.Should().NotBeEmpty();
            page.TagLoad.State.Should().Be(EventTagLoadState.Loaded, "a type without a table is skipped, not a failure");
            page.Rows.Should().OnlyContain(static x => x.Tags.Count == 0);

            EventPage filtered = await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse(Suffix + "=" + Guid.NewGuid()) }, Token);

            filtered.Error.Should().NotBeNull();
            filtered.Error!.Message.Should().Be(FisherWords.TagTableNotInFile(room.Name, "fi_event_tag_" + Suffix));
            filtered.Rows.Should().BeEmpty();
        }
        finally
        {
            Delete(folder);
        }
    }

    [Fact]
    public async Task The_schema_page_shows_the_discovered_tag_table_as_pending_and_visiting_it_leaves_the_catalog_as_it_was()
    {
        string folder = await MakeFileAsync(discover: false);

        try
        {
            string before = await CatalogAsync(folder);
            FisherFileProof proof = FisherFileProof.Of(folder);

            using ServiceProvider host = Host(folder);
            using IServiceScope scope = host.CreateScope();
            IFisherSchemaService schema = scope.ServiceProvider.GetRequiredService<IFisherSchemaService>();

            FisherSchemaCheck check = await schema.CheckAsync(Plain, Token);
            FisherSchemaPreview preview = await schema.PreviewAsync(Plain, Token);

            check.Refusal.Should().BeNull();
            check.Status.Should().Be(FisherSchemaStatus.Differs);
            check.Differences.Should().ContainSingle(static x => x.Name.Contains(Suffix, StringComparison.Ordinal) && x.Difference == FisherWords.SchemaObjectMissing && x.Kind == "Table");
            preview.HasSql.Should().BeTrue();
            preview.Sql.Should().Contain(Suffix);

            // The tag reads too: a visit to the pages that read tags creates nothing.
            FisherEventDataService events = scope.ServiceProvider.GetRequiredService<FisherEventDataService>();
            await events.ListTagTypesAsync(Plain, Token);
            await events.GetFeedAsync(Plain, new EventFeedRequest(), Token);
            await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse(Suffix + "=" + Guid.NewGuid()) }, Token);

            (await CatalogAsync(folder)).Should().Be(before, "sqlite_master is what it was: no table was created (D54)");
            FisherFileProof.AssertOnlyReadSidecarsAdded(proof, FisherFileProof.Of(folder));
        }
        finally
        {
            Delete(folder);
        }
    }

    [Fact]
    public async Task On_a_file_migrated_with_discovery_on_the_discovered_type_is_listed_with_its_table()
    {
        string folder = await MakeFileAsync(discover: true);

        try
        {
            (await CatalogAsync(folder)).Should().Contain("fi_event_tag_" + Suffix, "rc.5's default migrates the discovered type's table");

            using ServiceProvider host = Host(folder);
            using IServiceScope scope = host.CreateScope();
            FisherEventDataService events = scope.ServiceProvider.GetRequiredService<FisherEventDataService>();

            EventTagTypeInfo room = (await events.ListTagTypesAsync(Plain, Token)).Types.Should().ContainSingle().Subject;

            room.Suffix.Should().Be(Suffix);
            room.TableExists.Should().BeTrue();

            EventPage filtered = await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse(Suffix + "=" + Guid.NewGuid()) }, Token);

            filtered.Error.Should().BeNull("the table is there, so the filter runs and finds nothing");
            filtered.Rows.Should().BeEmpty();
        }
        finally
        {
            Delete(folder);
        }
    }
}
