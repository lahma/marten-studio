namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// The calls each area's gated writes may make, one file an area (the packet that owns the area owns the file), composed into <see cref="FisherStorageEnsuringCallTests" />'s allow-list so that
/// no two packets edit one file.
/// </summary>
internal static partial class FisherAllowedCalls
{
    /// <summary>
    /// The Documents area's gated writes: the outermost type that makes each call (full name), the member it calls, the type that declares it (its name) and what gates it, as
    /// <see cref="FisherStorageEnsuringCallTests" />'s own list is written. All three are made by <c>FisherDocumentWriteService</c> (the source scan allows the names in that file only), after the
    /// capability, both policies, rule W-T (the file Fisher will pick is the file the scope resolved), a read that found the collection's table in the file and, for a conjoined collection, a tenant.
    /// The preview's call is the store kit's own (<see cref="FisherStorageEnsuringCallTests.AllowedKitDocumentCalls" />).
    /// </summary>
    public static (string Type, string Member, string Target, string Needs)[] Documents =>
    [
        ("DataStudio.Fisher.Services.Documents.FisherDocumentWriteService", "SaveDocumentJsonAsync", "IDocumentStoreDiagnosticsWriter",
            "EditDocuments: through a Fisher session under the writer's own BEGIN IMMEDIATE, with the version the editor was opened on checked inside it; ensures the document table under the store's AutoCreate (the service refuses a table the file lacks first); a tenant's own file is reached only with the tenant selected, and a runtime tenant is registered by Fisher's ExistingDatabaseFor, which the page's scope has already listed"),
        ("DataStudio.Fisher.Services.Documents.FisherDocumentWriteService", "DeleteDocumentAsync", "IDocumentStoreDiagnosticsWriter",
            "DeleteDocuments: a session Delete, so a soft-deleted type is soft-deleted; one document per call under its own write lock (a bulk delete is not one transaction); the same file and tenant rules"),
        ("DataStudio.Fisher.Services.Documents.FisherDocumentWriteService", "UndeleteDocumentAsync", "IDocumentStoreDiagnosticsWriter",
            "DeleteDocuments: clears is_deleted and deleted_at and moves last_modified without rewriting data; refused by the service for a type that deletes for good, and for a row that is not deleted; the same file and tenant rules"),
    ];
}
