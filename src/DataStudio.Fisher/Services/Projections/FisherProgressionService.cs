using Fisher;
using Fisher.Storage;

using JasperFx.Events;
using JasperFx.Events.Daemon.HighWater;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>What the high-water advance did to one file, in the studio's terms.</summary>
/// <param name="Outcome">What Fisher answered.</param>
/// <param name="PreviousMark">The mark before the call.</param>
/// <param name="NewMark">The mark after it.</param>
/// <param name="SkippedSequences">How many sequences the advance skipped.</param>
internal sealed record FisherHighWaterAdvance(HighWaterAdvanceOutcome Outcome, long PreviousMark, long NewMark, long SkippedSequences);

/// <summary>
/// The three calls that change a file's progression, each aimed at one file: the high-water advance, the correction of progress and the removal of one orphaned row. Nothing else calls them, and
/// each is named in the allow-list of <c>FisherStorageEnsuringCallTests</c> under <c>CorrectProgression</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Never reached with a file the studio has not proved.</b> <see cref="FisherProjectionDataService" /> requires the capability, both policies and the reach (the whole file, and for a call
/// that reaches every file of the store, every one), and refuses a runtime tenant's file (whose database Fisher builds when it is asked, which registers the tenant) before any of these.
/// </para>
/// <para>
/// What each does, read at Fisher 2.0.0-rc.4: the advance ensures the event storage of the file under the file's own <c>AutoCreate</c> and then moves its one mark (Fisher keeps one for every
/// tenant); the correction ensures the same and rewrites every progression row of the file; the removal runs one <c>delete</c> of the row by its exact name on the file's own connection
/// (and, for a name that was a subscription, deletes its parked identities and slice-index rows above it) and ensures no storage: a table that is missing is left as it is. Only a dynamic tenant's
/// file migrates on first use, and the module refuses that file.
/// </para>
/// </remarks>
internal static class FisherProgressionService
{
    /// <summary>Advances the file's high-water mark to the highest committed sequence. The file's database is the one its tenancy held from construction.</summary>
    /// <param name="eventStore">The store's registered event store.</param>
    /// <param name="database">The file's database.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    internal static async Task<FisherHighWaterAdvance> AdvanceHighWaterMarkAsync(IEventStore eventStore, FisherDatabase database, CancellationToken cancellationToken)
    {
        IReadOnlyList<HighWaterMarkAdvance> advanced = await eventStore.AdvanceHighWaterMarkToLatestAsync(database, null, null, cancellationToken).ConfigureAwait(false);

        HighWaterMarkAdvance one = advanced.Single();
        return new FisherHighWaterAdvance(one.Outcome, one.PreviousMark, one.NewMark, one.SkippedSequenceCount);
    }

    /// <summary>
    /// Pulls progression back to the highest real sequence: for the one file of a store that has one, or for the file Fisher picks for <paramref name="tenantId" />. With no tenant on a store with
    /// several files it reaches every one of them, which the caller has proved the visitor may change.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="tenantId">The tenant whose file to correct, or <see langword="null" /> for the store's files.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    internal static Task CorrectProgressionAsync(IDocumentStore store, string? tenantId, CancellationToken cancellationToken) =>
        tenantId is null
            ? store.Advanced.TryCorrectProgressInDatabaseAsync(cancellationToken)
            : store.Advanced.TryCorrectProgressInDatabaseAsync(tenantId, cancellationToken);

    /// <summary>Removes one row of the file's progression table by its exact name.</summary>
    /// <param name="database">The file's database.</param>
    /// <param name="rowName">The row's name, as the table holds it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    internal static Task RemoveRowAsync(FisherDatabase database, string rowName, CancellationToken cancellationToken) =>
        ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync(rowName, cancellationToken);
}
