using DataStudio.Database.Services.Settings;

namespace DataStudio.StoreKit.Services.Settings;

/// <summary>
/// What the store kit reads from a host's options beyond what every database module answers (<see cref="IDatabaseSettings" />): how long a rebuild gives each shard, the host's per-projection lag
/// thresholds, and the module's words for the store's own tables and behaviour.
/// </summary>
/// <remarks>
/// Live, never a copy, like <see cref="IDatabaseSettings" />: an implementation reads its options object on every access. Never connects and never throws for a value the host set.
/// </remarks>
internal interface IStoreSettings : IDatabaseSettings
{
    /// <summary>How long a rebuild gives each shard to replay (the module's <c>RebuildShardTimeout</c>).</summary>
    TimeSpan RebuildShardTimeout { get; }

    /// <summary>The host's lag thresholds by projection name, as frozen at startup; empty when the host set none.</summary>
    IReadOnlyDictionary<string, StoreLagThreshold> ProjectionLagThresholds { get; }

    /// <summary>The module's words for the store's own tables, columns, options and behaviour.</summary>
    StoreText StoreText { get; }
}

/// <summary>
/// How far behind the event sequence's high-water mark one projection may fall, in events, before it is amber and red: the kit's own copy of a module's public threshold type, so that the kit has no
/// public API and a module maps its public type onto it.
/// </summary>
/// <param name="WarningBehind">Amber above this many events behind. Greater than zero.</param>
/// <param name="CriticalBehind">Red above this many events behind. At least <paramref name="WarningBehind" />.</param>
internal sealed record StoreLagThreshold(long WarningBehind, long CriticalBehind);
