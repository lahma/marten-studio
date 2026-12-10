using DataStudio.Database.Services.Database;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Database;

using Marten;
using Marten.Schema.Identity;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Integration.Tests.Database;

/// <summary>
/// CT-3 against a real Postgres: a Marten document table's id says how Marten fills it (read from <c>StoreOptions</c>), the catalog's own
/// "any length" note on a duplicated <c>varchar</c> column is not displaced by it, and a stored document's detail carries both.
/// </summary>
public class StoreColumnNoteLiveTests(StoreColumnNoteLiveTests.Fixture fixture) : IClassFixture<StoreColumnNoteLiveTests.Fixture>
{
    /// <summary>This class's schemas, and the two document types it adds to the store.</summary>
    public sealed class Fixture(PostgresFixture postgres) : DatabaseBrowserFixture(postgres)
    {
        private protected override void ConfigureStore(StoreOptions options)
        {
            options.Schema.For<NoteSequentialDoc>().Duplicate(static x => x.Email);
            options.Schema.For<NoteRandomDoc>().IdStrategy(new GuidIdGeneration());
        }
    }

    [PostgresFact]
    public async Task A_document_tables_id_says_how_Marten_fills_it_and_a_duplicated_varchar_says_it_has_no_length()
    {
        await using BrowserHost host = fixture.Host();

        string sequentialTable = host.Store.Options.FindOrResolveDocumentType(typeof(NoteSequentialDoc)).TableName.Name;
        string randomTable = host.Store.Options.FindOrResolveDocumentType(typeof(NoteRandomDoc)).TableName.Name;

        DatabaseObjectDetail sequential = await host.ObjectsAsync(x => x.GetObjectAsync(BrowserHost.Scope, fixture.DocumentSchema, sequentialTable));
        sequential.Found.Should().BeTrue(sequential.Reason);

        DatabaseColumnInfo id = sequential.Columns.Single(static x => x.Name == "id");
        id.Type.Should().Be("uuid");
        id.TypeNote.Should().NotBeNull();
        id.TypeNote!.Label.Should().Be("sequential");
        id.TypeNote.Title.Should().Be(MartenColumnTypeText.SequentialIdTitle);

        DatabaseColumnInfo email = sequential.Columns.Single(static x => x.Name == "email");
        email.Type.Should().Be("character varying");
        email.TypeNote.Should().NotBeNull("CT-1's catalog note: the column declares no length");
        email.TypeNote!.Label.Should().Be(PostgresTypeWords.AnyLengthLabel);

        sequential.Columns.Single(static x => x.Name == "data").TypeNote.Should().BeNull();

        DatabaseObjectDetail random = await host.ObjectsAsync(x => x.GetObjectAsync(BrowserHost.Scope, fixture.DocumentSchema, randomTable));
        random.Found.Should().BeTrue(random.Reason);
        random.Columns.Single(static x => x.Name == "id").TypeNote!.Label.Should().Be("v4");
    }

    [PostgresFact]
    public async Task A_stored_documents_detail_spells_the_id_column_as_the_catalog_does_and_carries_the_stores_note()
    {
        await using BrowserHost host = fixture.Host();

        Guid id = Guid.NewGuid();

        await using (IDocumentSession session = host.Store.LightweightSession())
        {
            session.Store(new NoteSequentialDoc { Id = id, Email = "note@example.test" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        string alias = host.Store.Options.FindOrResolveDocumentType(typeof(NoteSequentialDoc)).Alias;

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        IDocumentDataService documents = scope.ServiceProvider.GetRequiredService<IDocumentDataService>();

        DocumentDetailResult result = await documents.GetDocumentAsync(
            BrowserHost.Scope, alias, id.ToString(), TestContext.Current.CancellationToken);

        result.Found.Should().BeTrue(result.NotFound?.Message);
        result.Detail!.IdColumnTypeText.Should().Be("uuid");
        result.Detail.IdNote.Should().NotBeNull();
        result.Detail.IdNote!.Label.Should().Be("sequential");
    }

    /// <summary>A document type whose Guid id Marten fills sequentially, with a duplicated string field.</summary>
    public class NoteSequentialDoc
    {
        /// <summary>The id.</summary>
        public Guid Id { get; set; }

        /// <summary>A duplicated field Marten declares <c>varchar</c>.</summary>
        public string Email { get; set; } = string.Empty;
    }

    /// <summary>A document type whose Guid id is <c>Guid.NewGuid()</c>.</summary>
    public class NoteRandomDoc
    {
        /// <summary>The id.</summary>
        public Guid Id { get; set; }
    }
}
