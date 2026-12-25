using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Services;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>What a measure of a database's tables gave: the tables, or why there are none.</summary>
/// <param name="Tables">The tables, when the measure ran.</param>
/// <param name="Message">Why it did not, in a sentence for the page.</param>
/// <param name="MeasuredAt">When it was asked for.</param>
internal sealed record FirebirdMeasureResult(IReadOnlyList<FirebirdTableSize>? Tables, string? Message, DateTimeOffset MeasuredAt);

/// <summary>Measures the tables and indexes of the database behind a scope.</summary>
internal interface IFirebirdMeasureService
{
    /// <summary>
    /// Asks the server's statistics service for the database's tables and indexes. It reads every page of the database and cannot be stopped, so it is a read authorized like
    /// a write (AGENTS.md hard rule 5): it needs <c>BrowseDatabase</c> and the write policy with it, one runs at a time for a database, a database above
    /// <see cref="FirebirdMeasureService.MostBytes" /> is refused, and the studio stops waiting after <see cref="FirebirdMeasureService.Patience" />. Every outcome,
    /// refusals included, is audited with the database's name alone.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Stops the wait: the server reads on.</param>
    Task<FirebirdMeasureResult> MeasureAsync(StudioScope scope, CancellationToken cancellationToken = default);
}

/// <summary>Which databases are being measured: a database is everybody's, so one measure of it runs at a time for the whole process.</summary>
internal sealed class FirebirdMeasureFlights
{
    private readonly ConcurrentDictionary<string, byte> running = new(StringComparer.Ordinal);

    /// <summary>Takes the database, or says another measure holds it.</summary>
    /// <param name="database">The database, by the server and path it is at.</param>
    public bool TryStart(string database) => running.TryAdd(database, 0);

    /// <summary>Lets the database go.</summary>
    /// <param name="database">The database.</param>
    public void End(string database) => running.TryRemove(database, out _);
}

/// <summary><see cref="IFirebirdMeasureService" />.</summary>
internal sealed class FirebirdMeasureService : IFirebirdMeasureService
{
    /// <summary>The largest database the studio measures.</summary>
    internal const long MostBytes = 4L << 30;

    /// <summary>How long the studio waits for a measure before it stops waiting; the server reads on.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly DatabaseAccess access;
    private readonly IFirebirdStatisticsRunner statistics;
    private readonly FirebirdMeasureFlights flights;
    private readonly StudioActionLog audit;
    private readonly ILogger<FirebirdMeasureService> logger;
    private readonly TimeProvider time;

    public FirebirdMeasureService(
        DatabaseAccess access,
        IFirebirdStatisticsRunner statistics,
        FirebirdMeasureFlights flights,
        StudioActionLog audit,
        ILogger<FirebirdMeasureService> logger,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(statistics);
        ArgumentNullException.ThrowIfNull(flights);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(logger);

        this.access = access;
        this.statistics = statistics;
        this.flights = flights;
        this.audit = audit;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<FirebirdMeasureResult> MeasureAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        DateTimeOffset now = time.GetUtcNow();

        // The kit's own gate for a read authorized like BrowseDatabase: the capability, both policies and the scope. It audits every refusal itself.
        DatabaseBrowseGrant grant = await access
            .RequireBrowseAsync(scope, FirebirdWords.MeasureAction, static x => StudioLogValue.Cap(x.DatabaseId ?? x.StoreKey) ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);

        if (grant.Resolved is not { } resolved)
        {
            return new FirebirdMeasureResult(null, grant.Reason, now);
        }

        if (resolved.Target is not FirebirdDatabase database)
        {
            throw new FirebirdModuleException(FirebirdWords.ReadsOnlyItsOwnDatabases);
        }

        StudioScope whole = new(resolved.Source.Key, database.Identity, null);

        if (!flights.TryStart(database.Target))
        {
            Record(whole, StudioActionOutcome.Refused, FirebirdWords.MeasureRunning);
            return new FirebirdMeasureResult(null, FirebirdWords.MeasureRunning, now);
        }

        // Nobody's to cancel, and it lets the database go when the server is done, however long after the studio stopped waiting.
        Task<Outcome> run = Task.Run(() => RunAsync(database), CancellationToken.None);

        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task patience = Task.Delay(Patience, time, waiting.Token);

        if (await Task.WhenAny(run, patience).ConfigureAwait(false) != run)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                Record(whole, StudioActionOutcome.Failed, FirebirdWords.MeasureLeft);
                cancellationToken.ThrowIfCancellationRequested();
            }

            string late = FirebirdWords.MeasureNotWaitedFor(Patience);
            Record(whole, StudioActionOutcome.Failed, late);
            return new FirebirdMeasureResult(null, late, now);
        }

        await waiting.CancelAsync().ConfigureAwait(false);
        Outcome outcome = await run.ConfigureAwait(false);
        Record(whole, outcome.Result, outcome.Entry);

        return new FirebirdMeasureResult(outcome.Tables, outcome.Message, now);
    }

    /// <summary>The measure itself: the size first, then the statistics service. It never throws: what went wrong is its answer.</summary>
    private async Task<Outcome> RunAsync(FirebirdDatabase database)
    {
        try
        {
            FirebirdDatabaseSize size = await statistics.SizeAsync(database).ConfigureAwait(false);

            if (size.Bytes > MostBytes)
            {
                string message = FirebirdWords.MeasureTooLarge(SchemaFormat.Bytes(size.Bytes), SchemaFormat.Bytes(MostBytes), size.Database);
                return new Outcome(null, message, StudioActionOutcome.Refused, FirebirdWords.MeasureTooLargeEntry);
            }

            IReadOnlyList<FirebirdTableSize> tables = FirebirdStatisticsOutput.Parse(await statistics.RunAsync(database.Settings).ConfigureAwait(false));
            return new Outcome(tables, null, StudioActionOutcome.Succeeded, FirebirdWords.Measured(tables.Count));
        }
        catch (FbException exception) when (exception.ErrorCode == FirebirdReader.NoDatabaseTriggersRefused)
        {
            string message = FirebirdWords.MeasureRefused(MissingPrivilege(exception.Message));
            return new Outcome(null, message, StudioActionOutcome.Failed, message);
        }
        catch (Exception exception)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not measure the Firebird database {DatabaseId}", database.Identity);
            }

            string message = FirebirdWords.MeasureFailed(StudioHostFailure.Words(exception, FirebirdText.Instance));
            return new Outcome(null, message, StudioActionOutcome.Failed, message);
        }
        finally
        {
            flights.End(database.Target);
        }
    }

    /// <summary>The system privilege the server's words name as missing, among the two the statistics service asks for, or <see langword="null" />.</summary>
    private static string? MissingPrivilege(string words) =>
        words.Contains("USE_GSTAT_UTILITY", StringComparison.Ordinal) ? "USE_GSTAT_UTILITY"
        : words.Contains("IGNORE_DB_TRIGGERS", StringComparison.Ordinal) ? "IGNORE_DB_TRIGGERS"
        : null;

    private void Record(StudioScope whole, StudioActionOutcome outcome, string message) =>
        audit.Record(FirebirdWords.MeasureAction, whole.DatabaseId!, outcome, message, StudioCapability.BrowseDatabase, whole);

    /// <summary>What a measure that ran gave, and what the audit says of it, which names no path.</summary>
    private sealed record Outcome(IReadOnlyList<FirebirdTableSize>? Tables, string? Message, StudioActionOutcome Result, string Entry);
}
