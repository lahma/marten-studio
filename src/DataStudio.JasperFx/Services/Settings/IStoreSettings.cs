using DataStudio.Database.Services.Settings;

namespace DataStudio.StoreKit.Services.Settings;

/// <summary>
/// What the store kit reads beyond what every database module answers (<see cref="IDatabaseSettings" />): the module's words for the store's own tables and behaviour.
/// </summary>
/// <remarks>
/// Live, never a copy, like <see cref="IDatabaseSettings" />: an implementation reads its options object on every access. Never connects and never throws for a value the host set.
/// </remarks>
internal interface IStoreSettings : IDatabaseSettings
{
    /// <summary>The module's words for the store's own tables, columns, options and behaviour.</summary>
    StoreText StoreText { get; }
}
