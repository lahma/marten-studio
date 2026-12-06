namespace DataStudio.StoreKit;

/// <summary>
/// The store kit's anchor: the type the tests name to reach the assembly, and the one the module's version guard names it by. It grants no behaviour. Internal, like everything in the kit (D12).
/// </summary>
internal static class StoreKitAssembly
{
    /// <summary>The kit's assembly name, as the Marten module's version guard names it.</summary>
    internal const string Name = "DataStudio.JasperFx";
}
