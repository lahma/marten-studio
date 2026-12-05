using DataStudio.Fisher.Tests.Sql;

using Fisher;
using Fisher.Projections.Flattened;

using JasperFx.Events;
using JasperFx.Events.Projections;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Support;

public sealed class Shipment
{
    public Guid Id { get; set; }

    public Guid CustomerId { get; set; }

    public string Title { get; set; } = string.Empty;
}

public sealed class Article
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
}

/// <summary>A flat table projection: a table the projection declares, which carries no Fisher prefix.</summary>
public sealed class QuestMetricsProjection : FlatTableProjection
{
    public const string TableName = "quest_metrics";

    public QuestMetricsProjection() : base(TableName)
    {
        Table.AddColumn("id", "TEXT").AsPrimaryKey();
        Table.AddColumn("customer", "TEXT");

        Project<OrderPlaced>(map => map.Map(x => x.Customer, "customer"));
    }
}

/// <summary>
/// A real SQLite file made by Fisher with the option variety the classification has to tell apart - documents (a foreign key, soft delete, a duplicated field, a hierarchy, an integer id), a full-text
/// index with its view, shadow tables and triggers, a tag type, a natural key, a flat table - and, beside them, a table of the application's own and (optionally) a document table left behind by a
/// type the configuration no longer has. The store handed back is the file's <em>current</em> configuration: it does not declare the left-over type.
/// </summary>
internal sealed class ClassifiedFisherFile : IAsyncDisposable
{
    public const string ApplicationTable = "app_notes";

    private ClassifiedFisherFile(string folder, DocumentStore store, string? schemaName)
    {
        Folder = folder;
        Store = store;
        SchemaName = schemaName;
    }

    public string Folder { get; }

    public DocumentStore Store { get; }

    public string? SchemaName { get; }

    public string FilePath => Path.Combine(Folder, "store.db");

    public string ConnectionString => "Data Source=" + FilePath;

    /// <summary>The prefix of Fisher's tables for this file's schema name.</summary>
    public string Prefix => SchemaName is null ? "fi_" : SchemaName + "_fi_";

    /// <summary>The flat table's physical name: the projection's own, folded with the schema name.</summary>
    public string FlatTable => SchemaName is null ? QuestMetricsProjection.TableName : SchemaName + "_" + QuestMetricsProjection.TableName;

    public static void Configure(StoreOptions options, string file, string? schemaName, bool withGhost)
    {
        options.Connection("Data Source=" + file);

        if (schemaName is not null)
        {
            options.DatabaseSchemaName = schemaName;
        }

        options.Schema.For<Customer>().SoftDeleted().Duplicate(x => x.Name);
        options.Schema.For<Shipment>().ForeignKey<Customer>(x => x.CustomerId);
        options.Schema.For<Article>().FullTextIndex(x => x.Title);
        options.Schema.For<Animal>().AddSubClass<Dog>().AddSubClass<Cat>();
        options.Schema.For<DataStudio.Fisher.Tests.Sql.Counter>();
        options.Events.StreamIdentity = StreamIdentity.AsString;
        options.Events.RegisterTagType<BasketId>("basket");
        options.Schema.For<Booking>();
        options.Projections.Snapshot<Booking>(SnapshotLifecycle.Inline);
        options.Projections.Add(new QuestMetricsProjection(), ProjectionLifecycle.Async);

        if (withGhost)
        {
            options.Schema.For<Ghost>();
        }
    }

    public static async Task<ClassifiedFisherFile> CreateAsync(string? schemaName = null, bool leftOver = false)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "store.db");

        if (leftOver)
        {
            // A store that had one more document type made the file; the configuration that follows no longer has it.
            await using DocumentStore before = DocumentStore.For(o => Configure(o, path, schemaName, withGhost: true));
            await before.ApplyAllConfiguredChangesToDatabaseAsync();
        }

        DocumentStore store = DocumentStore.For(o => Configure(o, path, schemaName, withGhost: false));
        await store.ApplyAllConfiguredChangesToDatabaseAsync();

        await using (IDocumentSession session = store.LightweightSession())
        {
            session.Store(new Customer { Id = Guid.NewGuid(), Name = "Ada", City = "Turku" });
            await session.SaveChangesAsync();
        }

        await using (SqliteConnectionScope connection = new("Data Source=" + path))
        {
            connection.Execute("create table " + ApplicationTable + " (id integer primary key, body text)");
            connection.Execute("insert into " + ApplicationTable + " (body) values ('hello')");
        }

        return new ClassifiedFisherFile(folder, store, schemaName);
    }

    /// <summary>Every table, view and trigger the file holds, as <c>(type, name, table)</c>, SQLite's own tables left out.</summary>
    public List<(string Type, string Name, string Table)> Objects()
    {
        using SqliteConnection connection = new("Data Source=" + FilePath + ";Mode=ReadOnly;Pooling=False");
        connection.Open();

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select type, name, tbl_name from sqlite_master where type in ('table', 'view', 'trigger') and name not like 'sqlite!_%' escape '!' order by name";

        List<(string, string, string)> found = [];
        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            found.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return found;
    }

    public async ValueTask DisposeAsync()
    {
        await Store.DisposeAsync();
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // The machine cleans the temporary folder.
        }
    }
}
