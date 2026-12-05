using JasperFx.Descriptors;

namespace DataStudio.StoreKit.Services;

/// <summary>One database of a store, as the Overview page draws it.</summary>
/// <param name="Identity">
/// The store's <c>DatabaseId.Identity</c> - the key everything else is scoped by. Empty on the one card that
/// says the store's databases could not be listed, which has no database to name.
/// </param>
/// <param name="Name">The database name.</param>
/// <param name="Server">
/// The server it lives on, never a connection string; <see langword="null" /> for a database that is not on a server (a file), which the pages then draw no server for.
/// </param>
/// <param name="SchemaNames">Every schema this store owns objects in.</param>
/// <param name="Error">
/// What went wrong reading this one, or <see langword="null" />. A database that cannot be reached breaks
/// its own region of the page and nothing else (plan section 4.8).
/// </param>
/// <param name="Remark">What the module says about this database beside its name (a file that does not exist yet), computed by the module, or <see langword="null" /> for none.</param>
internal sealed record DatabaseOverview(
    string Identity,
    string Name,
    string? Server,
    IReadOnlyList<string> SchemaNames,
    string? Error,
    string? Remark = null);

/// <summary>The event store's configuration, as three facts a person can act on.</summary>
internal sealed record EventStoreFacts(
    string StreamIdentity,
    string AppendMode,
    string TenancyStyle,
    string SchemaName,
    int KnownEventTypeCount);

/// <summary>One store on the Overview page and the Stores page.</summary>
/// <param name="Key">The store's registered key.</param>
/// <param name="DisplayName">What a person reads.</param>
/// <param name="IsAvailable">Whether the store built.</param>
/// <param name="UnavailableMessage">Why it did not, when it did not.</param>
/// <param name="Cardinality">How many databases the tenancy has.</param>
/// <param name="DocumentTypeCount">Visible document types.</param>
/// <param name="ServerVersion">The database server's version, read once per circuit.</param>
/// <param name="Events">The event store's configuration.</param>
/// <param name="Databases">The databases the visitor may see.</param>
/// <param name="Tenancy">How the store lays its tenants out, in words (1.2).</param>
/// <param name="Daemon">What configuration says about hosting its async daemon (1.2).</param>
/// <param name="ConjoinedDocumentTypes">Visible conjoined document types (1.2).</param>
/// <param name="TenantPartitionedEvents">Whether the event store is partitioned by tenant (<c>UseTenantPartitionedEvents</c>, 1.2).</param>
/// <param name="ServerNote">What the module says about the server's version beside it (for one below what the studio supports), computed by the module, or <see langword="null" /> for none.</param>
internal sealed record StoreOverview(
    string Key,
    string DisplayName,
    bool IsAvailable,
    string? UnavailableMessage,
    DatabaseCardinality Cardinality,
    int DocumentTypeCount,
    string? ServerVersion,
    EventStoreFacts? Events,
    IReadOnlyList<DatabaseOverview> Databases,
    StoreTenancy Tenancy,
    StoreDaemonHosting Daemon,
    int ConjoinedDocumentTypes,
    bool TenantPartitionedEvents,
    string? ServerNote = null);

/// <summary>Everything the Overview page renders.</summary>
internal sealed record StudioOverview(IReadOnlyList<StoreOverview> Stores);

/// <summary>
/// What the Overview page and the Stores page read. An interface so a component test can hand the page facts without a
/// database.
/// </summary>
internal interface IStoreInfoService
{
    /// <summary>
    /// Every store the visitor may see, with the databases of each they may see - or, with <paramref name="storeKey" />,
    /// only that store, and no other is built or enumerated.
    /// </summary>
    /// <param name="storeKey">The one store wanted (ordinal, ignoring case), or <see langword="null" /> for every one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<StudioOverview> GetOverviewAsync(string? storeKey = null, CancellationToken cancellationToken = default);
}
