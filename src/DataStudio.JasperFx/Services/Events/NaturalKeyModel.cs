
namespace DataStudio.StoreKit.Services.Events;

/// <summary>One aggregate with a natural key, as the studio models it from the store's configuration.</summary>
/// <param name="AggregateName">The aggregate's CLR simple name.</param>
/// <param name="MemberName">The <c>[NaturalKey]</c> member.</param>
/// <param name="InnerType">The primitive the key is stored as: <c>int</c>, <c>long</c> or <c>string</c>.</param>
/// <param name="Table">
/// The lookup table, <c>mt_natural_key_{AggregateType.Name.ToLowerInvariant()}</c> - Marten's own
/// <c>NaturalKeyTable</c> and <c>FetchNaturalKeyPlan</c> name it that way at 9.39.0 and 9.50.2.
/// </param>
internal sealed record NaturalKeyModel(string AggregateName, string MemberName, Type InnerType, string Table)
{
    /// <summary>What the Streams page calls the key: <c>Order.Number</c>.</summary>
    public string Label => AggregateName + "." + MemberName;
}

/// <summary>One stream found by its natural key.</summary>
/// <param name="Key">Which natural key matched: <c>Order.Number</c>.</param>
/// <param name="Stream">The stream.</param>
internal sealed record NaturalKeyMatch(string Key, StreamRow Stream);

/// <summary>What a natural-key lookup from the Streams box found.</summary>
/// <param name="Matches">The streams, per key that matched.</param>
/// <param name="Searched">The keys the value was looked up under, for the line that says so.</param>
/// <param name="Error">What went wrong, when the lookup failed.</param>
internal sealed record NaturalKeyLookup(
    IReadOnlyList<NaturalKeyMatch> Matches,
    IReadOnlyList<string> Searched,
    EventDataError? Error = null)
{
    /// <summary>No natural key to look the value up under.</summary>
    public static NaturalKeyLookup None { get; } = new([], []);

    /// <summary>A lookup that failed.</summary>
    public static NaturalKeyLookup Failed(EventDataError error) => new([], [], error);

    /// <summary>Whether any key was searched at all.</summary>
    public bool Searchable => Searched.Count > 0;
}
