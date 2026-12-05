using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Shapes;

namespace DataStudio.Fisher.Services.Shapes;

/// <summary>
/// The event shape check for a Fisher store: a first cut. Reading a stored event back through its CLR type needs Fisher's serializer and event registry, which the studio reaches only through a Fisher session
/// (D54), so a check answers <see cref="ShapeCoverage.NotChecked" /> with a sentence that says so. The other two questions are answered for real, from the guarded read: whether the events table has an index
/// leading with <c>type</c> (the shape check's remedy), and, for a visitor of a conjoined store's one tenant, that the unregistered aliases are not listed for a tenant.
/// </summary>
internal sealed class FisherEventShapeCheck : IEventShapeCheck
{
    private readonly FisherScope scope;
    private readonly FisherReadSession reads;
    private readonly TimeProvider timeProvider;

    /// <param name="scope">The typed scope resolver.</param>
    /// <param name="reads">The guarded read.</param>
    /// <param name="timeProvider">The clock; the system's when <see langword="null" />.</param>
    public FisherEventShapeCheck(FisherScope scope, FisherReadSession reads, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reads);

        this.scope = scope;
        this.reads = reads;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<ShapeCheckResult> CheckAsync(StudioScope scope, string eventTypeName, bool force, CancellationToken cancellationToken) =>
        CheckAsync(scope, eventTypeName, force, listing: null, cancellationToken);

    /// <inheritdoc />
    public async Task<ShapeCheckResult> CheckAsync(StudioScope scope, string eventTypeName, bool force, EventTypeList? listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // The store policy applies first, as it does to every read: a refused scope learns nothing, not even that a check is unavailable.
        await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        return ShapeCheckResult.NotChecked(eventTypeName, FisherWords.EventShapeNotChecked, timeProvider.GetUtcNow());
    }

    /// <inheritdoc />
    public async Task<bool> HasTypeIndexAsync(StudioScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        return await reads.ReadAsync(
            resolved,
            (connection, schema) => FisherEventTypeQueries.BuildLeadsAnIndex(schema.Events, "type") is { } statement && FisherReads.Scalar(connection, statement) is not null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<UnregisteredAliases> ListUnregisteredAsync(StudioScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        // sqlite_stat1 counts every tenant's events and names no types, and a group-by over the log is the scan the page never starts on its own: nothing is read, and a tenant of a conjoined store is told that
        // the list is not one of theirs.
        FisherSchema schema = await reads.ReadAsync(resolved, static (_, schema) => schema, cancellationToken).ConfigureAwait(false);

        return new UnregisteredAliases([], schema.ConjoinedEvents && resolved.TenantId is not null ? UnregisteredAliasSource.NotForATenant : UnregisteredAliasSource.NotRead, timeProvider.GetUtcNow());
    }
}
