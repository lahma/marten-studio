using Fisher;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's one way to read a file: the SQLite module's guarded read-only connection (D52) over a file that exists (D54), with the store's declared tables settled against the
/// columns the file has.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a read never does.</b> It opens no Fisher session and no Fisher database, asks no tenancy for a database and creates no file: <see cref="FisherResolvedScope.File" /> exists, or
/// <see cref="FisherScope" /> would have refused the scope. The connection is the SQLite module's: read-only, never pooled and interruptible, so a statement that would write is refused by the
/// connection itself, and one that runs too long is interrupted at <c>QueryTimeout</c>.
/// </para>
/// <para>
/// The work runs synchronously on the runner's worker thread (Microsoft.Data.Sqlite completes every call synchronously), so a builder of <c>Internal/Sql</c> is called through
/// <see cref="FisherReads" /> with the connection this hands it.
/// </para>
/// </remarks>
internal sealed class FisherReadSession
{
    private readonly IDatabaseSettings settings;
    private readonly TimeProvider timeProvider;

    /// <param name="settings">The module's settings: the budget of a read is <c>QueryTimeout</c>.</param>
    /// <param name="timeProvider">The clock of a read's budget; the system's when <see langword="null" />.</param>
    public FisherReadSession(IDatabaseSettings settings, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Runs <paramref name="work" /> on the file's guarded read connection.</summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="scope">The file to read.</param>
    /// <param name="work">The reads: builders of <c>Internal/Sql</c>, run through <see cref="FisherReads" />.</param>
    /// <param name="cancellationToken">Interrupts the read.</param>
    /// <exception cref="KeyNotFoundException">The file is not there (it is never opened).</exception>
    /// <exception cref="StudioSourceTimeoutException">The read ran past the budget.</exception>
    public Task<T> ReadAsync<T>(FisherResolvedScope scope, Func<SqliteConnection, T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(work);

        if (!scope.File.Exists)
        {
            throw new KeyNotFoundException(FisherWords.DatabaseNotCreated(StudioLogValue.Cap(scope.File.Identity), scope.File.FileName, scope.StoreKey));
        }

        return new SqliteStatementRunner(settings.QueryTimeout, timeProvider).RunAsync(scope.Database, work, cancellationToken);
    }

    /// <summary>Runs <paramref name="work" /> with the store's declared tables settled against the columns this file has, which are read first on the same connection.</summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="scope">The file to read.</param>
    /// <param name="work">The reads, given the connection and the file's tables.</param>
    /// <param name="cancellationToken">Interrupts the read.</param>
    public Task<T> ReadAsync<T>(FisherResolvedScope scope, Func<SqliteConnection, FisherSchema, T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        IDocumentStore store = scope.Store;

        return ReadAsync(
            scope,
            connection => work(connection, FisherSchema.From(store, FisherReads.ActualColumns(connection))),
            cancellationToken);
    }
}
