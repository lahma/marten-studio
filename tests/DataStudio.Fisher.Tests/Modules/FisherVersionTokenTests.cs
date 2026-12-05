using JasperFx.Documents;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services.Documents;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.StoreKit.Services.Documents;

using Counter = DataStudio.Fisher.Tests.Sql.Counter;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// O3: the studio's version of a document row, pinned against Fisher's own (<c>IDocumentStoreDiagnostics.LoadDocumentAsync(...).Version</c>) over a real file, for each of the three kinds of version
/// - a Guid column, a numeric revision and the content hash of a type with neither. If Fisher changes its recipe these fail, and a save would refuse every edit as a conflict.
/// </summary>
public class FisherVersionTokenTests
{
    private static async Task<(FisherWriteRow Row, FisherWriteTarget Target, StoredDocument Stored)> ReadAsync(FisherStoreFile file, Type type, object id, string idText, string? tenant)
    {
        FisherWriteTarget target = FisherWriteTarget.Find(file.Store, file.Store.Options.Schema.AllMappings().Single(x => x.DocumentType == type).Alias)!;
        FisherSchema schema = await file.SchemaAsync();
        FisherWriteRow row = (await file.RowsAsync(FisherDocumentQueries.BuildOne(schema.Document(target.Alias), id, tenant), FisherWriteRow.Read)).Single();
        StoredDocument stored = (await ((IDocumentStoreDiagnostics) file.Store).LoadDocumentAsync(type.FullName!, idText, tenant, TestContext.Current.CancellationToken))!;

        return (row, target, stored);
    }

    [Fact]
    public async Task A_type_with_no_version_column_has_the_content_hash_fisher_computes_live_and_soft_deleted()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();

        foreach ((Type type, object id, string text) in new (Type, object, string)[] { (typeof(Counter), 7L, "7"), (typeof(Customer), file.CustomerId, file.CustomerId.ToString()), (typeof(Customer), file.DeletedCustomerId, file.DeletedCustomerId.ToString()) })
        {
            (FisherWriteRow row, FisherWriteTarget target, StoredDocument stored) = await ReadAsync(file, type, id, text, null);

            target.Kind.Should().Be(FisherVersionKind.Content);
            FisherVersionToken.ContentVersion(row.LastModified, row.Json, row.DeletedAt).Should().Be(stored.Version, type.Name + " " + text);
            FisherVersionToken.Expected(target.Kind, FisherVersionToken.Of(target.Kind, row)).Should().Be(stored.Version);
            FisherVersionToken.Parse(target.Kind, stored.Version).Should().Be(FisherVersionToken.Of(target.Kind, row));
        }

        (FisherWriteRow deleted, _, _) = await ReadAsync(file, typeof(Customer), file.DeletedCustomerId, file.DeletedCustomerId.ToString(), null);
        deleted.IsDeleted.Should().BeTrue();
        deleted.DeletedAt.Should().NotBeNull("a soft-deleted row folds deleted_at into its hash (fisher#471)");
    }

    [Fact]
    public async Task A_guid_column_and_a_numeric_revision_are_what_fisher_reports()
    {
        await using FisherStoreFile plain = await FisherStoreFile.PlainAsync();
        (FisherWriteRow part, FisherWriteTarget partTarget, StoredDocument partStored) = await ReadAsync(plain, typeof(Part), "p-1", "p-1", null);

        partTarget.Kind.Should().Be(FisherVersionKind.GuidColumn);
        FisherVersionToken.Expected(partTarget.Kind, FisherVersionToken.Of(partTarget.Kind, part)).Should().BeEquivalentTo(partStored.Version);
        FisherVersionToken.Of(partTarget.Kind, part).Should().Be(FisherVersionToken.Parse(partTarget.Kind, partStored.Version));

        await using FisherStoreFile tenanted = await FisherStoreFile.TenantedAsync();
        (FisherWriteRow invoice, FisherWriteTarget invoiceTarget, StoredDocument invoiceStored) = await ReadAsync(tenanted, typeof(Invoice), "inv-1", "inv-1", FisherStoreFile.Acme);

        invoiceTarget.Kind.Should().Be(FisherVersionKind.Revision);
        invoiceTarget.Conjoined.Should().BeTrue();
        FisherVersionToken.Expected(invoiceTarget.Kind, FisherVersionToken.Of(invoiceTarget.Kind, invoice)).Should().Be(invoiceStored.Version);
        invoice.TenantId.Should().Be(FisherStoreFile.Acme);
    }

    [Fact]
    public void A_content_version_travels_in_the_kits_guid_token_and_comes_back_as_the_same_32_hex_digits()
    {
        string hash = FisherVersionToken.ContentVersion("2026-12-05T10:00:00.000Z", "{\"Id\":7}", null);
        DocumentConcurrencyToken token = FisherVersionToken.Parse(FisherVersionKind.Content, hash);

        hash.Should().MatchRegex("^[0-9a-f]{32}$");
        token.Version.Should().NotBeNull();
        FisherVersionToken.Expected(FisherVersionKind.Content, token).Should().Be(hash);
        FisherVersionToken.ContentVersion("2026-12-05T10:00:00.000Z", "{\"Id\":7}", "2026-12-05T11:00:00.000Z").Should().NotBe(hash, "a soft delete moves the token");
        FisherVersionToken.Parse(FisherVersionKind.Content, "not a hash").Should().Be(DocumentConcurrencyToken.None);
        FisherVersionToken.Expected(FisherVersionKind.Revision, DocumentConcurrencyToken.ForVersion(Guid.NewGuid())).Should().BeNull("a token of another kind is no version for this one");
    }
}
