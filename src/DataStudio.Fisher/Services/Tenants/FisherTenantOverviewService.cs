using System.Globalization;

using Fisher;

using JasperFx.MultiTenancy;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Services.Tenants;

/// <summary>
/// The Tenants overview of a Fisher store: the tenants the visitor may address, placed in their files, with the volumes that compare them. Read-only, and the volumes are a read authorized like a
/// write (hard rule 5): SQLite keeps no per-tenant estimate, so each number is a <c>count(*)</c>, a scan of a table.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who sees what.</b> A tenant's id is the picker's own gate: each <c>(store, database, tenant)</c> goes through the store policy as the header's listing does. The columns that put tenants side
/// by side - documents, events and streams, and the newest event - need <c>BrowseDatabase</c> on and the write policy passing for the database as a whole, and <b>nothing is read for a visitor below
/// it</b>: no count runs, and the page says which option to set. The first read of a database's volumes in a circuit is one Activity entry and event 9807; a read that fails is recorded too.
/// </para>
/// <para>
/// <b>Nothing provisions (D54).</b> The files are listed by <see cref="FisherTenancyReader" /> (no tenant is registered, nothing migrated), a file that does not exist is shown and never opened, and
/// every count runs on the SQLite module's guarded read connection under <c>QueryTimeout</c> and one budget for the whole page.
/// </para>
/// <para>
/// <b>Bounded.</b> A page is 25 rows; the counts are read for those rows' tenants only, one file after another, and the document tables counted for one tenant are bounded at
/// <see cref="FisherTenantVolumeQueries.MaxTables" />. A file not reached in time shows "not read in time".
/// </para>
/// </remarks>
internal sealed class FisherTenantOverviewService : ITenantOverviewService
{
    /// <summary>The whole read's budget, past which the remaining files are "not read in time".</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(20);

    private const string LedgerSchema = "(tenants)";
    private const string LedgerRelation = "volumes";
    private const string LedgerKind = "volumes";
    private const string LedgerFailedKind = "volumes-failed";

    private readonly FisherScope scope;
    private readonly FisherTenancyReader reader;
    private readonly FisherTenantDiscovery discovery;
    private readonly FisherReadSession session;
    private readonly StudioAuthorization authorization;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioActionLog audit;
    private readonly DataStudio.Database.Services.Settings.IDatabaseSettings settings;
    private readonly ILogger<FisherTenantOverviewService> logger;
    private readonly TableRowAuditLedger ledger = new();
    private readonly TimeSpan readBudget;

    /// <summary>The service a container builds.</summary>
    public FisherTenantOverviewService(
        FisherScope scope,
        FisherTenancyReader reader,
        FisherTenantDiscovery discovery,
        FisherReadSession session,
        StudioAuthorization authorization,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        DataStudio.Database.Services.Settings.IDatabaseSettings settings,
        ILogger<FisherTenantOverviewService> logger)
        : this(scope, reader, discovery, session, authorization, capabilities, audit, settings, logger, null)
    {
    }

    internal FisherTenantOverviewService(
        FisherScope scope,
        FisherTenancyReader reader,
        FisherTenantDiscovery discovery,
        FisherReadSession session,
        StudioAuthorization authorization,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        DataStudio.Database.Services.Settings.IDatabaseSettings settings,
        ILogger<FisherTenantOverviewService> logger,
        TimeSpan? budget)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.reader = reader;
        this.discovery = discovery;
        this.session = session;
        this.authorization = authorization;
        this.capabilities = capabilities;
        this.audit = audit;
        this.settings = settings;
        this.logger = logger;
        readBudget = budget ?? Budget;
    }

    /// <inheritdoc />
    public async Task<TenantOverview> GetAsync(StudioScope requested, TenantOverviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(request);

        FisherResolvedScope resolved;

        try
        {
            // No tenant: the store policy for the database as a whole comes first; the scope's own tenant only picks the page that holds it.
            resolved = await scope.ResolveAsync(requested with { TenantId = null }, null, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException exception)
        {
            return TenantOverview.Refused(TenantOverviewRefusal.StorePolicy, exception.Message);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            return TenantOverview.Refused(TenantOverviewRefusal.Unavailable, exception.Message);
        }

        IDocumentStore store = resolved.Store;
        string storeKey = resolved.StoreKey;
        FisherTenancyKind kind = FisherTenancyReader.KindOf(store);
        bool rowsPerTenant = FisherTenancyReader.KeepsRowsPerTenant(store);

        if (!rowsPerTenant && kind is not (FisherTenancyKind.Separate or FisherTenancyKind.Dynamic))
        {
            return new TenantOverview { KeepsNoTenants = true };
        }

        // 1. The tenants, per file, from one listing of the tenancy.
        FisherTenancyListing listing = await reader.ListAsync(storeKey, store, cancellationToken).ConfigureAwait(false);
        List<FisherFile> files = Distinct(listing.Files);
        (List<Candidate> candidates, bool listUnavailable, bool listTruncated) =
            await ListCandidatesAsync(storeKey, store, resolved, files, rowsPerTenant, listing.IsTruncated, cancellationToken).ConfigureAwait(false);

        // 2. The picker's gate, for each (store, database, tenant): the same question the header asks of its listing.
        List<Candidate> admitted = await authorization
            .FilterAsync(candidates, x => new StudioScope(storeKey, x.File.Identity, x.TenantId), take: null, cancellationToken)
            .ConfigureAwait(false);

        admitted.Sort(static (a, b) =>
        {
            int byTenant = string.CompareOrdinal(a.TenantId, b.TenantId);
            return byTenant != 0 ? byTenant : string.Compare(a.File.Identity, b.File.Identity, StringComparison.OrdinalIgnoreCase);
        });

        bool truncated = listTruncated || admitted.Count > TenantList.MaxListedTenants;
        if (admitted.Count > TenantList.MaxListedTenants)
        {
            admitted.RemoveRange(TenantList.MaxListedTenants, admitted.Count - TenantList.MaxListedTenants);
        }

        // 3. The prefix, then the page.
        string? filter = request.Filter?.Trim() is { Length: > 0 } typed ? typed[..Math.Min(typed.Length, TenantOverviewRequest.MaxFilterLength)] : null;
        List<Candidate> matching = string.IsNullOrEmpty(filter) ? admitted : [.. admitted.Where(x => x.TenantId.StartsWith(filter, StringComparison.OrdinalIgnoreCase))];

        int page = PageOf(matching, request.Page, requested.TenantId);
        List<Candidate> shown = [.. matching.Skip(page * TenantOverviewRequest.PageSize).Take(TenantOverviewRequest.PageSize)];
        bool hasNext = matching.Count > (page + 1) * TenantOverviewRequest.PageSize;

        // 4. What the page's files say, one after another, under one budget.
        List<RowDraft> drafts = [.. shown.Select(x => new RowDraft(x.File, x.TenantId, PlacementOf(x.File, x.TenantId, rowsPerTenant)))];

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(readBudget);

        bool anyVolumes = false;
        string? withheldReason = null;
        bool softDeleted = false;
        bool archived = false;

        foreach (IGrouping<string, RowDraft> group in drafts.GroupBy(static x => x.File.Identity, StringComparer.OrdinalIgnoreCase))
        {
            FisherFile file = group.First().File;
            StudioScope whole = new(storeKey, file.Identity, null);
            (bool allowed, string? reason) = await GateAsync(whole, cancellationToken).ConfigureAwait(false);
            withheldReason ??= reason;

            if (!allowed)
            {
                foreach (RowDraft draft in group)
                {
                    draft.Volumes = TenantCell.Dash(FisherWords.VolumesWithheldCell);
                }

                continue;
            }

            anyVolumes = true;

            try
            {
                FisherVolumeRead read = await ReadFileAsync(resolved, file, [.. group], rowsPerTenant, budget.Token).ConfigureAwait(false);
                softDeleted |= read.SoftDeleted;
                archived |= read.Archived;
                await RecordVolumesReadAsync(whole, group.Count(), succeeded: true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                foreach (RowDraft draft in group)
                {
                    draft.Problem = FisherWords.NotReadInTime;
                }

                await RecordVolumesReadAsync(whole, group.Count(), succeeded: false).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug("Data Studio could not read the volumes of database {DatabaseId} of Fisher store {StoreKey} ({ExceptionType})", StudioLogValue.Cap(file.Identity), StudioLogValue.Cap(storeKey), exception.GetType().Name);
                }

                foreach (RowDraft draft in group)
                {
                    draft.Problem = FisherWords.VolumesCouldNotBeRead(StudioHostFailure.Words(exception, FisherText.Instance));
                }

                await RecordVolumesReadAsync(whole, group.Count(), succeeded: false).ConfigureAwait(false);
            }
        }

        // The footer: the collections no tenant owns, counted whole, which is a scan and so under the same gate as the volumes.
        StudioScope own = new(storeKey, resolved.File.Identity, null);
        bool ownAllowed = anyVolumes && (await GateAsync(own, cancellationToken).ConfigureAwait(false)).Allowed;
        TenantSharedRow? shared = ownAllowed ? await SharedRowAsync(resolved, budget.Token, cancellationToken).ConfigureAwait(false) : null;

        string? scopeReason = anyVolumes ? null : withheldReason ?? (await GateAsync(own, cancellationToken).ConfigureAwait(false)).Reason;

        List<string> captions = [];
        if (anyVolumes && softDeleted)
        {
            captions.Add(FisherWords.CaptionSoftDeleted);
        }

        if (anyVolumes && archived)
        {
            captions.Add(FisherWords.CaptionArchived);
        }

        List<TenantRow> rows = [.. drafts.Select(static x => x.ToRow())];
        bool underPolicy = !string.IsNullOrWhiteSpace(settings.ScopePolicy);

        return new TenantOverview
        {
            Rows = rows,
            Page = page,
            HasNext = hasNext,
            // Under a store policy the listing is never claimed complete, and "more than 200" is said to nobody: it would tell a visitor that a policy filters that discovery hit its cap.
            ListTruncated = truncated && !underPolicy,
            EventsNotPerTenant = rows.Any(static x => x.Events.Title == FisherWords.EventsNotPerTenant),
            UnderPolicy = underPolicy,
            ListUnavailable = listUnavailable && candidates.Count == 0,
            IdsWithoutDatabases = false,
            VolumesShown = anyVolumes,
            VolumesWithheldReason = scopeReason,
            HasProjectionsColumn = false,
            ProjectionsAreShared = rowsPerTenant && drafts.Exists(static x => x.Placement == TenantPlacement.SharedTables),
            Captions = captions,
            Shared = shared,
        };
    }

    // -------------------------------------------------------------------------------------------------
    // The list
    // -------------------------------------------------------------------------------------------------

    private sealed record Candidate(FisherFile File, string TenantId);

    /// <summary>Databases compare by identity ignoring case, as the studio scopes them; tenant ids compare ordinally, as Fisher does.</summary>
    private sealed class DatabaseTenantComparer : IEqualityComparer<(string Database, string Tenant)>
    {
        public static DatabaseTenantComparer Instance { get; } = new();

        public bool Equals((string Database, string Tenant) x, (string Database, string Tenant) y) =>
            string.Equals(x.Database, y.Database, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Tenant, y.Tenant, StringComparison.Ordinal);

        public int GetHashCode((string Database, string Tenant) value) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.Database), StringComparer.Ordinal.GetHashCode(value.Tenant));
    }

    private static List<FisherFile> Distinct(IReadOnlyList<FisherFile> listed)
    {
        List<FisherFile> distinct = [];
        HashSet<string> identities = new(StringComparer.OrdinalIgnoreCase);

        foreach (FisherFile file in listed)
        {
            if (identities.Add(file.Identity))
            {
                distinct.Add(file);
            }
        }

        return distinct;
    }

    /// <summary>
    /// The tenants of every file the store policy admits for the database as a whole: those the tenancy places in the file, and - for the scope's own file only, so that no tenant-column scan runs in
    /// N files - the tenant ids found in its rows.
    /// </summary>
    private async Task<(List<Candidate> Candidates, bool ListUnavailable, bool Truncated)> ListCandidatesAsync(
        string storeKey,
        IDocumentStore store,
        FisherResolvedScope resolved,
        List<FisherFile> files,
        bool rowsPerTenant,
        bool listingTruncated,
        CancellationToken cancellationToken)
    {
        List<Candidate> candidates = [];
        bool truncated = listingTruncated;
        bool unavailable = false;

        foreach (FisherFile file in files)
        {
            bool own = string.Equals(file.Identity, resolved.File.Identity, StringComparison.OrdinalIgnoreCase);

            // The header's database picker hides a file the store policy refuses for the file as a whole, and so does this page (the scope's own was asked by the resolver).
            if (!own && !await authorization.IsAuthorizedAsync(new StudioScope(storeKey, file.Identity, null), capability: null, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (file.TenantIds.Count > 0)
            {
                candidates.AddRange(file.TenantIds.Select(x => new Candidate(file, x)));
                truncated |= file.TenantIds.Count > TenantList.MaxListedTenants;
            }
            else if (own && rowsPerTenant)
            {
                TenantList rows = await discovery.RowTenantsAsync(storeKey, store, file, cancellationToken).ConfigureAwait(false);
                unavailable |= rows.Source == TenantListSource.Unavailable;
                truncated |= rows.IsTruncated;
                candidates.AddRange(rows.Ids.Select(x => new Candidate(file, x)));
            }
        }

        // A tenant listed twice is one row: the page keys its rows by (database, tenant), and two siblings under one @key end the circuit.
        HashSet<(string Database, string Tenant)> seen = new(DatabaseTenantComparer.Instance);

        return ([.. candidates.Where(x => seen.Add((x.File.Identity, x.TenantId)))], unavailable, truncated);
    }

    /// <summary>The page requested; or, with none requested, the one that holds the scope's tenant, else the first.</summary>
    private static int PageOf(List<Candidate> matching, int? requested, string? scopeTenant)
    {
        int last = Math.Max(0, (matching.Count - 1) / TenantOverviewRequest.PageSize);

        if (requested is { } page)
        {
            return Math.Clamp(page, 0, last);
        }

        if (scopeTenant is not null)
        {
            int index = matching.FindIndex(x => string.Equals(x.TenantId, scopeTenant, StringComparison.Ordinal));

            if (index >= 0)
            {
                return index / TenantOverviewRequest.PageSize;
            }
        }

        return 0;
    }

    // -------------------------------------------------------------------------------------------------
    // The gate
    // -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the volumes may be read for <paramref name="whole" />: the capability on (and the master switch off), the store policy for the database, and the write policy with the capability
    /// named. The reason names the option (D4) when it is not.
    /// </summary>
    private async Task<(bool Allowed, string? Reason)> GateAsync(StudioScope whole, CancellationToken cancellationToken)
    {
        string option = capabilities.OptionFor(StudioCapability.BrowseDatabase);

        if (!capabilities.IsEnabled(StudioCapability.BrowseDatabase))
        {
            return (false, FisherWords.VolumesWithheld(option, FisherWords.VolumesCapabilityOff(capabilities.ReadOnly)));
        }

        if (!await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false)
            || !await authorization.IsAuthorizedAsync(whole, StudioCapability.BrowseDatabase, cancellationToken).ConfigureAwait(false))
        {
            return (false, FisherWords.VolumesWithheld(option, FisherWords.VolumesWritePolicyRefused));
        }

        return (true, null);
    }

    // -------------------------------------------------------------------------------------------------
    // Placement and volumes
    // -------------------------------------------------------------------------------------------------

    private sealed class RowDraft(FisherFile file, string tenantId, (TenantPlacement Placement, string Text) place)
    {
        public FisherFile File { get; } = file;

        public string TenantId { get; } = tenantId;

        public TenantPlacement Placement { get; } = place.Placement;

        public string PlacementText { get; } = place.Text;

        public TenantCell Documents { get; set; } = NotRead;

        public TenantCell Events { get; set; } = NotRead;

        public TenantCell Streams { get; set; } = NotRead;

        public TenantCell LastEvent { get; set; } = NotRead;

        /// <summary>One cell for the four columns, for a row whose volumes are withheld or not singled out.</summary>
        public TenantCell? Volumes { get; set; }

        public string? Problem { get; set; }

        public TenantRow ToRow()
        {
            TenantCell? all = Volumes;

            return new TenantRow(File.Identity, TenantId, Placement, PlacementText, all ?? Documents, all ?? Events, all ?? Streams, all ?? LastEvent, null, Problem);
        }
    }

    private static readonly TenantCell NotRead = TenantCell.Dash(FisherWords.VolumeNotRead);

    private static (TenantPlacement, string) PlacementOf(FisherFile file, string tenantId, bool rowsPerTenant)
    {
        if (file.TenantIds.Contains(tenantId, StringComparer.Ordinal))
        {
            return file.IsShared || file.TenantIds.Count > 1
                ? (TenantPlacement.Shard, FisherWords.PlacementSharedDatabase)
                : (TenantPlacement.OwnDatabase, FisherWords.PlacementOwnDatabase);
        }

        return rowsPerTenant ? (TenantPlacement.SharedTables, FisherWords.PlacementSharedTables) : (TenantPlacement.Shard, FisherWords.PlacementSharedDatabase);
    }

    /// <summary>What reading one file's volumes saw about the tables, for the page's captions.</summary>
    private sealed record FisherVolumeRead(bool SoftDeleted, bool Archived);

    /// <summary>
    /// One file's volumes for the rows of this page that are in it, on one guarded connection: a tenant that is the file's alone is counted whole, a tenant of a conjoined table by its column, and a
    /// tenant of a file it shares by nothing at all (a count of one's rows is not the file's).
    /// </summary>
    private async Task<FisherVolumeRead> ReadFileAsync(FisherResolvedScope resolved, FisherFile file, List<RowDraft> rows, bool rowsPerTenant, CancellationToken cancellationToken)
    {
        if (!file.Exists)
        {
            foreach (RowDraft row in rows)
            {
                row.Volumes = TenantCell.Dash(FisherWords.DatabaseNotCreated(StudioLogValue.Cap(file.Identity), file.FileName, resolved.StoreKey));
            }

            return new FisherVolumeRead(false, false);
        }

        FisherResolvedScope forFile = new(new StudioScope(resolved.StoreKey, file.Identity, null), resolved.Registration, resolved.Store, file, file.Database);

        (Dictionary<string, FisherVolume> volumes, bool softDeleted, bool archived) = await session.ReadAsync(
            forFile,
            (connection, schema) =>
            {
                Dictionary<string, FisherVolume> counted = new(StringComparer.Ordinal);

                foreach (RowDraft row in rows)
                {
                    bool exclusive = row.Placement == TenantPlacement.OwnDatabase;

                    if (exclusive)
                    {
                        counted[row.TenantId] = FisherTenantVolumeQueries.Read(connection, schema, null, eventsPerTenant: false);
                    }
                    else if (row.Placement == TenantPlacement.SharedTables)
                    {
                        counted[row.TenantId] = FisherTenantVolumeQueries.Read(connection, schema, row.TenantId, schema.ConjoinedEvents);
                    }
                }

                return (counted, schema.Documents.Any(static x => x.Created && x.Has("is_deleted")), schema.ConjoinedEvents && schema.Events.Created && schema.Events.Has("is_archived"));
            },
            cancellationToken).ConfigureAwait(false);

        foreach (RowDraft row in rows)
        {
            if (!volumes.TryGetValue(row.TenantId, out FisherVolume? volume))
            {
                row.Volumes = TenantCell.Dash(FisherWords.VolumeNotSingledOut);
                continue;
            }

            bool whole = row.Placement == TenantPlacement.OwnDatabase;
            string title = whole ? FisherWords.VolumeDatabaseTitle : FisherWords.VolumeTenantTitle;
            bool eventsKept = whole || resolved.Store.Options.Events.TenancyStyle == TenancyStyle.Conjoined;

            row.Documents = volume.Documents is { } documents
                ? new TenantCell(Number(documents), volume.DocumentTablesLeftOut > 0 ? FisherWords.TablesLeftOut(volume.DocumentTablesLeftOut) : title)
                : TenantCell.Dash(FisherWords.NoCollectionOfTenant);

            row.Events = EventCell(volume.Events, eventsKept, title);
            row.Streams = EventCell(volume.Streams, eventsKept, title);

            row.LastEvent = !eventsKept
                ? TenantCell.Dash(FisherWords.EventsNotPerTenant)
                : volume.LastSeqId is { } seq
                    ? new TenantCell("#" + Number(seq)) { At = volume.LastEventAt }
                    : TenantCell.Dash(volume.Events is null ? FisherWords.NoEventStorageYet : FisherWords.NoEventYet);
        }

        return new FisherVolumeRead(softDeleted, archived);
    }

    private static TenantCell EventCell(long? count, bool eventsKept, string title) =>
        !eventsKept
            ? TenantCell.Dash(FisherWords.EventsNotPerTenant)
            : count is { } number ? new TenantCell(Number(number), title) : TenantCell.Dash(FisherWords.NoEventStorageYet);

    private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Whole-table counts of the document collections no tenant owns (no tenant column) in the scope's own file.</summary>
    private async Task<TenantSharedRow?> SharedRowAsync(FisherResolvedScope resolved, CancellationToken budgetToken, CancellationToken callerToken)
    {
        if (!resolved.File.Exists)
        {
            return null;
        }

        try
        {
            (int tables, long total) = await session.ReadAsync(
                resolved,
                static (connection, schema) =>
                {
                    int count = 0;
                    long sum = 0;

                    foreach (FisherTableInfo table in schema.Documents)
                    {
                        if (!table.Created || table.Has("tenant_id") || FisherTenantVolumeQueries.BuildCount(table, null) is not { } statement)
                        {
                            continue;
                        }

                        count++;
                        sum += Convert.ToInt64(FisherReads.Scalar(connection, statement), CultureInfo.InvariantCulture);
                    }

                    return (count, sum);
                },
                budgetToken).ConfigureAwait(false);

            return tables == 0 ? null : new TenantSharedRow(tables, new TenantCell(Number(total), FisherWords.SharedRowTitle));
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            // The budget is spent, not the visitor gone: the page says so rather than going blank.
            return new TenantSharedRow(1, new TenantCell(FisherWords.NotReadInTime, FisherWords.BudgetSpentTitle((int) Budget.TotalSeconds)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not count the single-tenanted collections of Fisher store {StoreKey} for the Tenants page ({ExceptionType})", StudioLogValue.Cap(resolved.StoreKey), exception.GetType().Name);
            }

            return null;
        }
    }

    // -------------------------------------------------------------------------------------------------
    // The audit
    // -------------------------------------------------------------------------------------------------

    /// <summary>One ring entry (and, for a read that completed, one event 9807) for the first read, in this circuit, of a database's volumes - and one more for the first that failed.</summary>
    private async Task RecordVolumesReadAsync(StudioScope whole, int tenants, bool succeeded)
    {
        string kind = succeeded ? LedgerKind : LedgerFailedKind;

        if (!ledger.TryRecord(TableRowAuditLedger.Key(whole.StoreKey, whole.DatabaseId, LedgerSchema, LedgerRelation, kind), kind, out _))
        {
            return;
        }

        audit.Record(
            FisherWords.VolumesAuditAction,
            FisherWords.VolumesAuditTarget,
            succeeded,
            succeeded ? FisherWords.VolumesRead(tenants) : FisherWords.VolumesReadFailed,
            StudioCapability.BrowseDatabase,
            whole);

        if (succeeded && logger.IsEnabled(LogLevel.Information))
        {
            logger.TenantVolumesRead(await authorization.UserNameAsync().ConfigureAwait(false), tenants, whole.StoreKey, whole.DatabaseId);
        }
    }
}
