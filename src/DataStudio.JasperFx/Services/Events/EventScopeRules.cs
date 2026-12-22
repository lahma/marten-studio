using System.Globalization;
using JasperFx.Events;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>
/// What a read of events, a skip and a rewind need of the scope they are asked in, as pure functions and sentences: a tenant where the
/// store numbers its events per tenant, and a stream id that is one.
/// </summary>
internal static class EventScopeRules
{
    /// <summary>
    /// The one sentence for a read that has no order across tenants on a store whose events are numbered per tenant
    /// (<c>UseTenantPartitionedEvents</c>), when no tenant is selected: the feed's (SEC1-fix3).
    /// </summary>
    /// <param name="read">What cannot be read, as the sentence names it: "the feed".</param>
    public static string ReadNeedsTenant(string read) =>
        "This store numbers events per tenant (UseTenantPartitionedEvents): choose a tenant to read " + read + ".";

    /// <summary>
    /// Why Skip event is refused on such a store when the scope names no tenant: from Marten 9.51 the skip is one
    /// tenant's, and a sequence alone names an event in every tenant. The page pins the dead letter's own tenant, so
    /// only a caller that did not is told this.
    /// </summary>
    public const string SkipNeedsTenant =
        "This store numbers events per tenant (UseTenantPartitionedEvents), so a sequence names an event in every "
        + "tenant: choose the dead letter's tenant to skip its event.";

    /// <summary>The same for Rewind subscription, which from Marten 9.51 rewinds one tenant's agents.</summary>
    public const string RewindNeedsTenant =
        "This store numbers events per tenant (UseTenantPartitionedEvents), so a rewind's floor names a position in one "
        + "tenant's events: choose the dead letter's tenant to rewind its subscription.";

    /// <summary>
    /// Why a per-tenant rewind is refused for a tenant whose agents' shard identity does not read back as that tenant's
    /// - an id with a <c>:</c> in it. JasperFx hard-stops the tenant's agents and only then has Marten parse the identity,
    /// which fails; so it is refused before the daemon is asked. The service's refusal and the page's title.
    /// </summary>
    /// <param name="text">The module's words for the store's tables, columns and behaviour.</param>
    /// <param name="tenant">The tenant.</param>
    public static string RewindTenantNotAddressable(StoreText text, string tenant) => text.RewindTenantNotAddressable(tenant);

    /// <summary>
    /// What a rewind Marten or JasperFx refused as an unknown subscription is reported as - in place of their own message,
    /// which lists every subscription the store has (D5).
    /// </summary>
    /// <param name="text">The module's words for the store's tables, columns and behaviour.</param>
    /// <param name="projection">The projection the rewind was asked for.</param>
    /// <param name="tenantId">The tenant, for a per-tenant rewind; <see langword="null" /> otherwise.</param>
    public static string SubscriptionNotRecognised(StoreText text, string projection, string? tenantId) => text.SubscriptionNotRecognised(projection, tenantId);

    /// <summary>
    /// Why a per-tenant rewind is refused when the daemon in this process does not run that tenant's agent of the
    /// projection: JasperFx's per-tenant rewind starts the tenant's agents here whether or not this process ran them, so
    /// under HotCold or a distributed host it would run a second agent beside the one on the node that has it.
    /// </summary>
    /// <param name="projection">The projection.</param>
    /// <param name="tenant">The tenant.</param>
    public static string RewindNeedsTenantAgentHere(string projection, string tenant) =>
        "The async daemon in this process does not run '" + projection + "' for tenant " + tenant + ". A per-tenant "
        + "rewind starts that tenant's agents in the daemon it is asked of, so asking this one would run a second agent "
        + "beside the one wherever it runs now. Rewind it from the process that runs it.";

    /// <summary>
    /// Whether a stream id, as text, is the one Marten's stream fetch reads as "no stream filter":
    /// <see cref="Guid.Empty" /> on a GUID-identified store, an empty key on a string-identified one.
    /// </summary>
    /// <remarks>
    /// On a string-identified store a key that merely <em>looks</em> like the empty GUID is an ordinary key:
    /// <c>StreamKey.IsNotEmpty()</c> is true for it and the predicate is emitted.
    /// </remarks>
    public static bool IsWholeLogId(StreamIdentity identity, string? streamId) =>
        identity == StreamIdentity.AsString
            ? string.IsNullOrEmpty(streamId)
            : Guid.TryParse(streamId, CultureInfo.InvariantCulture, out Guid guid) && guid == Guid.Empty;

    /// <summary>The same question of an id already parsed to a <see cref="Guid" /> or a string.</summary>
    public static bool IsWholeLogId(object? parsedStreamId) => parsedStreamId switch
    {
        Guid guid => guid == Guid.Empty,
        string key => key.Length == 0,
        _ => true,
    };
}
