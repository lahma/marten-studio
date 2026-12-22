using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Events;

// EV's members: DCB tags and natural keys. The defaults are the answers of a store with none of
// them, so a page test that is not about them renders exactly what it rendered before.
internal sealed partial class FakeEventDataService
{
    /// <summary>What the tag-type list answers.</summary>
    public EventTagTypeList TagTypes { get; set; } = EventTagTypeList.None;

    /// <summary>What an explicit tag read answers.</summary>
    public EventTagRead TagRead { get; set; } = EventTagRead.Empty;

    /// <summary>The sequences every explicit tag read was asked about.</summary>
    public List<IReadOnlyList<long>> TagReads { get; } = [];

    /// <summary>What the natural-key lookup answers.</summary>
    public NaturalKeyLookup NaturalKeys { get; set; } = NaturalKeyLookup.None;

    /// <summary>The values the natural-key lookup was asked about.</summary>
    public List<string> NaturalKeyLookups { get; } = [];

    /// <summary>The tenant restriction every natural-key lookup was given (Find by id).</summary>
    public List<IReadOnlyList<string>?> NaturalKeyTenants { get; } = [];

    public Task<EventTagTypeList> ListTagTypesAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(TagTypes);

    public Task<EventTagRead> GetEventTagsAsync(
        StudioScope scope,
        IReadOnlyList<long> sequences,
        CancellationToken cancellationToken = default)
    {
        TagReads.Add(sequences);
        return Task.FromResult(TagRead);
    }

    public Task<NaturalKeyLookup> FindStreamsByNaturalKeyAsync(
        StudioScope scope,
        string value,
        bool includeArchived,
        IReadOnlyList<string>? tenants,
        CancellationToken cancellationToken = default)
    {
        NaturalKeyLookups.Add(value);
        NaturalKeyTenants.Add(tenants);
        return Task.FromResult(NaturalKeys);
    }
}
