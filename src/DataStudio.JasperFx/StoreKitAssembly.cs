namespace DataStudio.StoreKit;

/// <summary>
/// The store kit's anchor: the one type the assembly holds until the pages and services of the event-store modules move into it. It is what the tests name to reach the
/// assembly (a kit with no type cannot be named), and it grants no behaviour. Internal, like everything in the kit (D12).
/// </summary>
internal static class StoreKitAssembly
{
    /// <summary>The kit's assembly name, as the Marten module's version guard names it.</summary>
    internal const string Name = "DataStudio.JasperFx";
}
