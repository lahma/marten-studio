using System.Runtime.CompilerServices;

namespace DataStudio.Marten.Services;

/// <summary>The host's per-projection lag thresholds (the public <see cref="ProjectionLagThreshold" />) as the store kit's own record reads them.</summary>
internal static class MartenLagThresholds
{
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, ProjectionLagThreshold>, IReadOnlyDictionary<string, StoreLagThreshold>> Mapped = new();

    extension(IReadOnlyDictionary<string, ProjectionLagThreshold> thresholds)
    {
        /// <summary>The same thresholds as the kit's record, mapped once for each dictionary (they are frozen at startup).</summary>
        public IReadOnlyDictionary<string, StoreLagThreshold> AsStore() =>
            Mapped.GetValue(
                thresholds,
                static source => source.ToDictionary(static x => x.Key, static x => new StoreLagThreshold(x.Value.WarningBehind, x.Value.CriticalBehind), StringComparer.Ordinal));
    }
}
