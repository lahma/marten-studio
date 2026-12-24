using DataStudio.Database.Services;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>Reads the storage facts of the database behind a scope, for the Firebird module's storage page.</summary>
internal interface IFirebirdStorageReader
{
    /// <summary>
    /// The database's settings, indexes, record formats and pointer pages, from the catalog and the monitoring tables alone, behind the source policy: it reads no row of
    /// the host's own tables. Never throws but for cancellation and a source that will not build. The measure, which reads every page, is <see cref="IFirebirdMeasureService" />'s.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdPageRead<FirebirdStorageFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IFirebirdStorageReader" />, through the module's reader (D58).</summary>
internal sealed class FirebirdStorageReader(FirebirdPageSource pages) : IFirebirdStorageReader
{
    /// <inheritdoc />
    public Task<FirebirdPageRead<FirebirdStorageFacts>> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        pages.ReadAsync(
            scope,
            FirebirdWords.StorageSubject,
            FirebirdWords.StorageUnreadable,
            (database, reader, token) => reader.ReadAsync(database, FirebirdPageQueries.ReadStorageAsync, token),
            cancellationToken);
}
