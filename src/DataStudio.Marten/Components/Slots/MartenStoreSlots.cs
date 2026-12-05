using DataStudio.StoreKit.Components.Slots;

namespace DataStudio.Marten.Components.Slots;

/// <summary>The store kit's holes (<see cref="StoreSlots" />) as the Marten module fills them: its own components, each deriving from the kit's contract for its slot.</summary>
internal static class MartenStoreSlots
{
    /// <summary>The slots <c>AddMarten()</c> registers.</summary>
    public static StoreSlots Instance { get; } = new()
    {
        HealthBanner = typeof(HealthBanner),
        OverviewHealth = typeof(OverviewHealth),
        StoresHealthCell = typeof(StoresHealthCell),
        DocumentsWhatIf = typeof(DocumentsWhatIf),
        ConfigurationAccepted = typeof(ConfigurationAccepted),
        ConfigurationConnection = typeof(ConfigurationConnection),
    };
}
