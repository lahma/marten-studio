using Fisher;
using Fisher.Storage;

using JasperFx.Documents;
using JasperFx.Events;
using JasperFx.Events.Projections;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Documents;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Tests.Services.Documents;

/// <summary>A strong-typed id of the sample's own shape: a record struct with one <c>Value</c>.</summary>
public readonly record struct ParcelId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>A document whose id is a <see cref="ParcelId" />.</summary>
public sealed class Parcel
{
    public ParcelId Id { get; set; }

    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// The documents follow-ups of the browser walk (UI-4, D1 to D4) on real Fisher files: the recent rows carry their tenant, a strongly typed id is not an id change, a document any registered projection
/// writes is refused, and the words say SQLite's.
/// </summary>
public class FisherDocumentFollowUpTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    // ---- D1 ----

    [Fact]
    public async Task The_recent_rows_of_a_conjoined_collection_carry_their_tenant_one_id_under_two_tenants_being_two_rows()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true)));
        using IServiceScope scope = host.CreateScope();

        RecentDocuments recent = await scope.ServiceProvider.GetRequiredService<IDocumentDataService>().ListRecentAsync(Scope, 50, TestContext.Current.CancellationToken);

        recent.Rows.Where(static x => x.Alias == "invoice").Select(static x => (x.Id, x.TenantId)).Should().BeEquivalentTo(
            [("inv-1", FisherStoreFile.Acme), ("inv-1", FisherStoreFile.Globex), ("inv-2", FisherStoreFile.Acme), ("inv-2", FisherStoreFile.Globex)]);
        recent.Rows.Select(static x => (x.Alias, x.Id, x.TenantId)).Should().OnlyHaveUniqueItems("the page keys a row by all three");
        recent.Rows.Where(static x => x.Alias == "part").Should().NotBeEmpty().And.OnlyContain(static x => x.TenantId == null, "a collection that is not conjoined has no tenant");
    }

    [Fact]
    public async Task A_visitor_scoped_to_one_tenant_reads_only_that_tenants_recent_rows()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true)));
        using IServiceScope scope = host.CreateScope();

        RecentDocuments recent = await scope.ServiceProvider.GetRequiredService<IDocumentDataService>().ListRecentAsync(Scope with { TenantId = FisherStoreFile.Globex }, 50, TestContext.Current.CancellationToken);

        recent.Rows.Where(static x => x.Alias == "invoice").Should().OnlyContain(static x => x.TenantId == FisherStoreFile.Globex).And.HaveCount(2);
    }

    // ---- D2 ----

    private static void ConfigureWithParcels(StoreOptions options, string path)
    {
        FisherStoreFile.Configure(options, path, tenanted: false);
        options.Schema.For<Parcel>();
    }

    [Fact]
    public async Task A_document_with_a_strongly_typed_id_previews_an_edit_that_keeps_the_id_and_refuses_one_that_changes_it()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        ParcelId id = new(Guid.NewGuid());

        await using (DocumentStore app = DocumentStore.For(o => ConfigureWithParcels(o, file.FilePath)))
        {
            await app.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
            await using IDocumentSession session = app.LightweightSession();
            session.Store(new Parcel { Id = id, Label = "box" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using DocumentStore reader = DocumentStore.For(o => ConfigureWithParcels(o, file.FilePath));
        string alias = reader.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Parcel)).Alias;
        StoredDocument stored = (await ((IDocumentStoreDiagnostics) reader).LoadDocumentAsync(typeof(Parcel).FullName!, id.ToString(), null, TestContext.Current.CancellationToken))!;
        using ServiceProvider host = FisherHost.Build(
            o => o.Capabilities = new FisherCapabilities { EditDocuments = true },
            services => services.AddFisher(o => ConfigureWithParcels(o, file.FilePath)));
        using IServiceScope scope = host.CreateScope();
        IDocumentWriteService writes = scope.ServiceProvider.GetRequiredService<IDocumentWriteService>();

        // The document as stored, with nothing changed: the id is the id.
        WritePreview same = await writes.PreviewAsync(Scope, alias, id.ToString(), stored.Json, TestContext.Current.CancellationToken);
        WritePreview edited = await writes.PreviewAsync(Scope, alias, id.ToString(), stored.Json.Replace("box", "crate", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        WritePreview moved = await writes.PreviewAsync(Scope, alias, id.ToString(), stored.Json.Replace(id.ToString(), Guid.NewGuid().ToString(), StringComparison.OrdinalIgnoreCase), TestContext.Current.CancellationToken);

        same.Status.Should().Be(WritePreviewStatus.Ready, same.Reason);
        edited.Status.Should().Be(WritePreviewStatus.Ready, edited.Reason);
        edited.EditDiff.IsEmpty.Should().BeFalse();
        moved.Status.Should().NotBe(WritePreviewStatus.Ready, "an edit that moves the document to another id is refused");
        moved.Reason.Should().Contain("changes the document's id").And.NotContain("{\"value\"", "the wrapper's JSON is never an id");

        StudioActionLogEntry[] audited = [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Action == "PreviewDocumentEdit")];

        audited.Count(static x => x.Outcome == StudioActionOutcome.Succeeded).Should().Be(2);
        audited.Count(static x => x.Outcome == StudioActionOutcome.Refused).Should().Be(1, "only the edit that moved the id is a failed preview");
    }

    // ---- D3 ----

    private static string NewPath() => Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"), "store.db");

    [Theory]
    [InlineData(ProjectionLifecycle.Inline)]
    [InlineData(ProjectionLifecycle.Async)]
    [InlineData(ProjectionLifecycle.Live)]
    public void A_document_a_registered_projection_writes_is_projection_owned_in_every_lifecycle_with_no_revision_at_all(ProjectionLifecycle lifecycle)
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            using DocumentStore store = DocumentStore.For(o =>
            {
                o.Connection(UnpooledSqlite.For(path));
                o.Events.StreamIdentity = StreamIdentity.AsString;
                o.Schema.For<OrderTally>();
                o.Schema.For<Part>();
                o.Projections.Add(new OrdersTallyProjection(), lifecycle);
            });

            DocumentMapping tally = store.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(OrderTally));
            DocumentMapping part = store.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Part));

            tally.UseNumericRevisions.Should().BeFalse("the sample's inline projection keeps no revision either");
            FisherCollections.IsProjectionOwned(store, tally).Should().BeTrue();
            FisherCollections.IsProjectionOwned(store, part).Should().BeFalse("a document no projection writes is edited");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public async Task A_snapshot_is_projection_owned_with_or_without_numeric_revisions_and_the_other_documents_are_not()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        DocumentStore plain = file.Store;

        // Booking is a snapshot: owned, though it keeps no numeric revision.
        DocumentMapping booking = plain.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Booking));

        booking.UseNumericRevisions.Should().BeFalse();
        FisherCollections.IsProjectionOwned(plain, booking).Should().BeTrue();
        FisherCollections.IsProjectionOwned(plain, plain.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Invoice))).Should().BeFalse();
        FisherCollections.IsProjectionOwned(plain, plain.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Part))).Should().BeFalse();
    }

    // ---- D4 ----

    [Fact]
    public void Fishers_words_for_the_editor_the_raw_view_and_the_search_syntax_name_neither_jsonb_nor_an_index_SQLite_has_not()
    {
        StoreText text = FisherStoreText.Instance;

        text.EditorStorageNote.Should().NotBeNull();

        foreach (string sentence in new[] { text.EditorStorageNote!, text.RawJsonNote, text.ProjectionOwnedNote("x"), text.ProjectionOwnedEditRefusal("x") })
        {
            sentence.Should().NotContainEquivalentOf("jsonb").And.NotContain("GIN").And.NotContain("Postgres");
        }

        text.ContainmentFilterNote.Should().BeNull("SQLite has no JSON containment operator, so the search syntax draws no line for it");
        text.ProjectionOwnedNote("o-1").Should().Contain("o-1").And.NotContain("stream");
    }
}
