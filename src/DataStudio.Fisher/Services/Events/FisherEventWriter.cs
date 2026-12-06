using System.Reflection;

using Fisher;
using Fisher.Storage;

using JasperFx.Events;
using JasperFx.Events.Protected;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The only code of the module that opens a Fisher session: the archive and the compaction of a stream, made by the event data service after the capability, both policies, rule W-T, a read that
/// found the stream in the scope and, for a compaction, the typed confirmation. A separate class because <c>FisherStorageEnsuringCallTests</c> allows a call only in the file named after the type
/// that makes it (D54).
/// </summary>
/// <remarks>
/// <b>The session is pinned to the file the studio resolved</b>, never resolved from a tenant: <c>IEventStore.OpenSession(database, tenantId)</c> is the one Fisher gives its own daemon, which writes
/// to the database it is handed and stamps the tenant as the database's own where it has one. So a write cannot land on another file than the one the visitor was authorized for, whatever Fisher's
/// tenancy would have answered for the tenant.
/// </remarks>
internal static class FisherEventWriter
{
    private static readonly MethodInfo CompactClosed = typeof(FisherEventWriter).GetMethod(nameof(CompactTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>The store's session factory pinned to a database, or <see langword="null" /> when the store offers none.</summary>
    /// <param name="eventStore">The event store registered for the store, when there is one.</param>
    /// <param name="store">The store itself, tried when the registered one is not a session factory.</param>
    public static IEventStore<IDocumentSession, IQuerySession>? Factory(IEventStore? eventStore, IDocumentStore store) =>
        eventStore as IEventStore<IDocumentSession, IQuerySession> ?? store as IEventStore<IDocumentSession, IQuerySession>;

    /// <summary>Archives one stream: <c>session.Events.ArchiveStream</c> and <c>SaveChangesAsync</c> on a session pinned to <paramref name="database" />.</summary>
    /// <param name="factory">The session factory.</param>
    /// <param name="database">The file's database.</param>
    /// <param name="tenantId">The tenant the session runs as, or <see langword="null" /> for the default.</param>
    /// <param name="streamId">The stream's id, a <see cref="Guid" /> or the key text.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    public static async Task ArchiveAsync(IEventStore<IDocumentSession, IQuerySession> factory, FisherDatabase database, string? tenantId, object streamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(streamId);

        await using IDocumentSession session = factory.OpenSession(database, tenantId ?? JasperFx.StorageConstants.DefaultTenantId);

        if (streamId is Guid guid)
        {
            session.Events.ArchiveStream(guid);
        }
        else
        {
            session.Events.ArchiveStream((string) streamId);
        }

        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Compacts one stream into <paramref name="aggregate" /> through <paramref name="version" /> and no further: Fisher's typed <c>CompactStreamAsync&lt;T&gt;</c> on a session pinned to
    /// <paramref name="database" />, which commits on its own.
    /// </summary>
    /// <param name="factory">The session factory.</param>
    /// <param name="database">The file's database.</param>
    /// <param name="tenantId">The tenant the session runs as, or <see langword="null" /> for the default.</param>
    /// <param name="aggregate">The registered single-stream aggregate the stream's type names.</param>
    /// <param name="streamId">The stream's id, a <see cref="Guid" /> or the key text.</param>
    /// <param name="version">The version the dialog described.</param>
    /// <param name="cancellationToken">Cancels the compaction.</param>
    public static async Task CompactAsync(
        IEventStore<IDocumentSession, IQuerySession> factory,
        FisherDatabase database,
        string? tenantId,
        Type aggregate,
        object streamId,
        long version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(aggregate);
        ArgumentNullException.ThrowIfNull(streamId);

        await using IDocumentSession session = factory.OpenSession(database, tenantId ?? JasperFx.StorageConstants.DefaultTenantId);

        Task compacting = (Task) CompactClosed.MakeGenericMethod(aggregate).Invoke(null, [session, streamId, version, cancellationToken])!;
        await compacting.ConfigureAwait(false);
    }

    private static Task CompactTypedAsync<T>(IDocumentSession session, object streamId, long version, CancellationToken cancellationToken)
        where T : class
    {
        void Configure(StreamCompactingRequest<T> request)
        {
            request.Version = version;
            request.CancellationToken = cancellationToken;
        }

        return streamId is Guid guid
            ? session.Events.CompactStreamAsync<T>(guid, Configure)
            : session.Events.CompactStreamAsync<T>((string) streamId, Configure);
    }
}
