namespace DataStudio.Fisher.Tests.Conventions;

public partial class FisherStorageEnsuringCallTests
{
    /// <summary>
    /// The calls the store kit (<c>DataStudio.JasperFx</c>) makes on JasperFx's document-store diagnostics (<c>IDocumentStoreDiagnostics</c> and <c>IDocumentStoreDiagnosticsWriter</c>), which every
    /// store module's pages go through: the one preview of a save (<c>StoreEditPreview</c>), which the Fisher module reaches from <c>FisherDocumentWriteService.PreviewAsync</c> only, after the capability and both policies. This fence reads the kit's assembly
    /// as well as the module's, as the Marten module's does, because the kit's call is the one the module's own IL does not contain. The kit's calls on the daemon types are the projections area's, and its own fence.
    /// </summary>
    internal static readonly (string Type, string Member, string Target, string Needs)[] AllowedKitDocumentCalls =
    [
        ("DataStudio.StoreKit.Services.Documents.StoreEditPreview", "PreviewDocumentJsonAsync", "IDocumentStoreDiagnosticsWriter",
            "EditDocuments, on the preview's audit entry: Fisher deserializes the edit with the store's serializer, refuses an id that disagrees, and serializes it back (v2.0.0-rc.4: no write lock, no current row, no connection; the session it opens to resolve the id's identity is never saved); asked with no tenant, so it resolves the default database and registers no tenant"),
    ];

    [Fact]
    public void The_store_kit_calls_nothing_on_the_document_diagnostics_but_the_one_preview_and_makes_it()
    {
        IlScan.Result kit = IlScan.Scan(typeof(DataStudio.StoreKit.StoreKitAssembly).Assembly, static target => Provisions(target) && target.DeclaringType!.Name.StartsWith("IDocumentStoreDiagnostics", StringComparison.Ordinal));

        kit.Unresolved.Should().BeEmpty("a call the scan cannot judge is a failure, never a skip");
        kit.Calls.Keys.Where(x => !AllowedKitDocumentCalls.Any(a => a.Type == x.Type && a.Member == x.Member && a.Target == x.Target)).Should().BeEmpty("the kit's own calls into a store are named here, with what gates them");
        AllowedKitDocumentCalls.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.Needs));
        Stale(AllowedKitDocumentCalls, kit.Calls.Keys).Should().BeEmpty("an entry no kit call uses is stale");
    }
}
