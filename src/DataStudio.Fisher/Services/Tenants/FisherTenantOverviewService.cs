using System.Globalization;

using Fisher;

using JasperFx.MultiTenancy;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services.Projections;
using DataStudio.StoreKit.Services.Tenants;
using DataStudio.Services;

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
/// <b>The audit rule for a gate that says no.</b> A visitor below the capability (it is off, or the master switch is on) is told which option to set and is not audited: nothing was attempted, and a
/// page that records every load of a region nobody asked for would bury the Activity log, as the kit does not for its own. A visitor the policies refuse <em>was</em> asked: <see cref="FisherWriteGate" />
/// audits that refusal itself, so this service never records it again - nor a file that does not exist, which the gate audits as a refused read too. Only a read that ran is recorded here.
/// </para>
/// <para>
/// <b>The gate is asked on every call.</b> Its answers are kept for one call only, per (store, database): a policy is a question about this visitor now, and two stores of one host may share a
/// database identity (<c>app.db</c>, or the same tenants).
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
    private readonly FisherWriteGate gate;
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
        FisherWriteGate gate,
        DataStudio.Database.Services.Settings.IDatabaseSettings settings,
        ILogger<FisherTenantOverviewService> logger)
        : this(scope, reader, discovery, session, authorization, capabilities, gate, settings, logger, null)
    {
    }

    internal FisherTenantOverviewService(
        FisherScope scope,
        FisherTenancyReader reader,
        FisherTenantDiscovery discovery,
        FisherReadSession session,
        StudioAuthorization authorization,
        StudioCapabilityGuard capabilities,
        FisherWriteGate gate,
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
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.reader = reader;
        this.discovery = discovery;
        this.session = session;
        this.authorization = authorization;
        this.capabilities = capabilities;
        this.gate = gate;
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
            return TenantOverview.Refused(TenantOverviewRefusal.Unavailable, StudioHostFailure.Words(exception, FisherText.Instance));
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
        (List<Candidate> candidates, TenantListSource? rowsSource, bool rowsEmpty, bool listTruncated) =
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
        List<RowDraft> drafts = [.. shown.Select(x => new RowDraft(x.File, x.TenantId, PlacementOf(kind, x.File, x.TenantId, rowsPerTenant)))];

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(readBudget);

        Dictionary<string, VolumeGate> asked = new(StringComparer.OrdinalIgnoreCase);
        bool anyVolumes = false;
        string? withheldReason = null;
        bool softDeleted = false;
        bool archived = false;

        foreach (IGrouping<string, RowDraft> group in drafts.GroupBy(static x => x.File.Identity, StringComparer.OrdinalIgnoreCase))
        {
            FisherFile file = group.First().File;
            StudioScope whole = new(storeKey, file.Identity, null);
            VolumeGate opened = await GateAsync(asked, whole, cancellationToken).ConfigureAwait(false);
            withheldReason ??= opened.Reason;

            if (opened.Resolved is null)
            {
                foreach (RowDraft draft in group)
                {
                    draft.Volumes = TenantCell.Dash(opened.Missing ?? FisherWords.VolumesWithheldCell);
                }

                continue;
            }

            anyVolumes = true;

            try
            {
                FisherVolumeRead read = await ReadFileAsync(opened.Resolved, [.. group], rowsPerTenant, budget.Token).ConfigureAwait(false);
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
                    logger.LogDebug(exception, "Data Studio could not read the volumes of database {DatabaseId} of Fisher store {StoreKey}", StudioLogValue.Cap(file.Identity), StudioLogValue.Cap(storeKey));
                }

                foreach (RowDraft draft in group)
                {
                    draft.Problem = FisherWords.VolumesCouldNotBeRead(StudioHostFailure.Words(exception, FisherText.Instance));
                }

                await RecordVolumesReadAsync(whole, group.Count(), succeeded: false).ConfigureAwait(false);
            }
        }

        // The footer: the collections no tenant owns, counted whole, which is a scan and so under the same gate as the volumes.
        //
        // Only what every tenant really shares, which is a single-file store's untenanted collections. On a store of several files no one file is shared by every tenant, so there is no footer, no read and
        // no audit entry (not even the gate's): a file a tenant has to itself holds that tenant's collections, tenanted or not, and its row already counts every one of them whole (UI-610 defect 2); a
        // file several tenants share holds none with no tenant column, because Fisher refuses one there (fisher#257); and a file whose tenant list is not whole cannot say who else is in it, so it must not
        // call its collections shared. The figure also never changes with the database the visitor selected.
        //
        // That leaves one file, the store's, and it is always the one the shown rows are in (a single-file store lists every tenant in it), so the footer's file is never one that has no tenant on the
        // page: the footer is recorded under the file's own ledger key beside the volumes and never twice, and a footer for a file that is not on the page cannot happen.
        StudioScope own = new(storeKey, resolved.File.Identity, null);
        VolumeGate? ownGate = kind is FisherTenancyKind.Single ? await GateAsync(asked, own, cancellationToken).ConfigureAwait(false) : null;
        TenantSharedRow? shared = null;

        if (anyVolumes && ownGate?.Resolved is { } ownScope)
        {
            SharedRead footer = await SharedRowAsync(ownScope, budget.Token, cancellationToken).ConfigureAwait(false);
            shared = footer.Row;

            if (footer.Ran)
            {
                await RecordVolumesReadAsync(own, 0, footer.Succeeded, FisherWords.VolumesFooterRead).ConfigureAwait(false);
            }
        }

        string? scopeReason = anyVolumes ? null : withheldReason ?? ownGate?.Reason;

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
            ListUnavailable = rowsSource == TenantListSource.Unavailable && candidates.Count == 0,
            // The file's own read failed: said above any rows other files list (#215). It says nothing about tenants, so a policy hides nothing by it.
            ListFailed = rowsSource == TenantListSource.Failed,
            // "No tenant yet" is never said under a store policy (a visitor must not tell "no tenant rows" from "tenants I may not address") and never beside a cut list.
            ListNothingYet = rowsSource == TenantListSource.Queried && rowsEmpty && candidates.Count == 0 && !truncated && !underPolicy,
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
    private async Task<(List<Candidate> Candidates, TenantListSource? RowsSource, bool RowsEmpty, bool Truncated)> ListCandidatesAsync(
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
        TenantListSource? rowsSource = null;
        bool rowsEmpty = false;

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
                rowsSource = rows.Source;
                rowsEmpty = rows.Ids.Count == 0;
                truncated |= rows.IsTruncated;
                candidates.AddRange(rows.Ids.Select(x => new Candidate(file, x)));
            }
        }

        // A tenant listed twice is one row: the page keys its rows by (database, tenant), and two siblings under one @key end the circuit.
        HashSet<(string Database, string Tenant)> seen = new(DatabaseTenantComparer.Instance);

        return ([.. candidates.Where(x => seen.Add((x.File.Identity, x.TenantId)))], rowsSource, rowsEmpty, truncated);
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

    /// <summary>What the gate answered for one database: the scope to read it through, or why not. A refusal the gate audited is not audited again.</summary>
    /// <param name="Resolved">The scope, resolved with the capability named, when the read may go on.</param>
    /// <param name="Reason">The sentence for the page, naming the option (D4).</param>
    /// <param name="Missing">The sentence for a database whose file nothing has created, which is shown and never opened.</param>
    private sealed record VolumeGate(FisherResolvedScope? Resolved, string? Reason, string? Missing);

    /// <summary>
    /// Whether the volumes may be read for <paramref name="whole" />, asked once per (store, database) in one call, never longer: <paramref name="asked" /> is the call's own. The capability is looked at first, as the page's own words need it: off, or the
    /// master switch on, nothing is attempted and so nothing is refused or audited. With it on the question is <see cref="FisherWriteGate" />'s - the write gate's order, a read authorized like a
    /// write - which audits every refusal it makes itself (the capability's, each policy's, a file nothing has created), so nothing is audited here.
    /// </summary>
    private async Task<VolumeGate> GateAsync(Dictionary<string, VolumeGate> asked, StudioScope whole, CancellationToken cancellationToken)
    {
        string key = whole.StoreKey + '\u001f' + whole.DatabaseId;

        if (asked.TryGetValue(key, out VolumeGate? known))
        {
            return known;
        }

        string option = capabilities.OptionFor(StudioCapability.BrowseDatabase);
        VolumeGate answer;

        if (!capabilities.IsEnabled(StudioCapability.BrowseDatabase))
        {
            answer = new VolumeGate(null, FisherWords.VolumesWithheld(option, FisherWords.VolumesCapabilityOff(capabilities.ReadOnly)), null);
        }
        else
        {
            try
            {
                answer = new VolumeGate(
                    await gate.AuthorizeAsync(StudioCapability.BrowseDatabase, whole, FisherWords.VolumesAuditAction, FisherWords.VolumesAuditTarget, wholeDatabase: true, cancellationToken).ConfigureAwait(false),
                    null,
                    null);
            }
            catch (StudioCapabilityDeniedException)
            {
                // Turned off between the look above and the gate's: the gate has audited it.
                answer = new VolumeGate(null, FisherWords.VolumesWithheld(option, FisherWords.VolumesCapabilityOff(capabilities.ReadOnly)), null);
            }
            catch (StudioNotAuthorizedException refused)
            {
                // A policy said no, and the gate has audited which. Write is the question that names the capability: the store policy answers it when the host set no write policy.
                string reason = refused.RefusedBy == StudioPolicyKind.Scope
                    ? FisherWords.VolumesStorePolicyRefused
                    : FisherWords.VolumesWithheld(option, FisherWords.VolumesWritePolicyRefused);

                answer = new VolumeGate(null, reason, null);
            }
            catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
            {
                // The file is not there, or the store will not build: the gate has audited the refused read.
                answer = new VolumeGate(null, null, StudioHostFailure.Words(exception, FisherText.Instance));
            }
        }

        asked[key] = answer;

        return answer;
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

    /// <summary>
    /// Where a tenant's rows are. A file that is exclusively the tenant's (<see cref="FisherReach.IsExclusivelyTenants(FisherTenancyKind, FisherFile, string)" />, the one rule) is its own database; one that lists the
    /// tenant beside others is shared; one that lists the tenant alone but whose list may be missing a tenant is a shard that says so, and is not singled out for a count of the whole file.
    /// </summary>
    private static (TenantPlacement, string) PlacementOf(FisherTenancyKind kind, FisherFile file, string tenantId, bool rowsPerTenant)
    {
        if (file.TenantIds.Contains(tenantId, StringComparer.Ordinal))
        {
            if (FisherReach.IsExclusivelyTenants(kind, file, tenantId))
            {
                return (TenantPlacement.OwnDatabase, FisherWords.PlacementOwnDatabase);
            }

            if (file.IsShared || file.TenantIds.Count > 1)
            {
                return (TenantPlacement.Shard, FisherWords.PlacementSharedDatabase);
            }

            // Alone in the list as far as it goes, and not exclusively the tenant's: only a Separate or a Dynamic tenancy lists a tenant in its files (a Single store's file lists none, and a tenancy of the
            // application's own lists no file), so what is left is a list that is not whole. The file is not said to be shared, and not said to be the tenant's own.
            return (TenantPlacement.Shard, FisherWords.PlacementTenantsNotAllListed);
        }

        return rowsPerTenant ? (TenantPlacement.SharedTables, FisherWords.PlacementSharedTables) : (TenantPlacement.Shard, FisherWords.PlacementSharedDatabase);
    }

    /// <summary>What reading one file's volumes saw about the tables, for the page's captions.</summary>
    private sealed record FisherVolumeRead(bool SoftDeleted, bool Archived);

    /// <summary>
    /// One file's volumes for the rows of this page that are in it, on one guarded connection: a tenant that is the file's alone is counted whole, a tenant of a conjoined table by its column, and a
    /// tenant of a file it shares by nothing at all (a count of one's rows is not the file's).
    /// </summary>
    private async Task<FisherVolumeRead> ReadFileAsync(FisherResolvedScope forFile, List<RowDraft> rows, bool rowsPerTenant, CancellationToken cancellationToken)
    {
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
                row.Volumes = TenantCell.Dash(row.PlacementText == FisherWords.PlacementTenantsNotAllListed ? FisherWords.VolumeNotSingledOutNotAllListed : FisherWords.VolumeNotSingledOut);
                continue;
            }

            bool whole = row.Placement == TenantPlacement.OwnDatabase;
            string title = whole ? FisherWords.VolumeDatabaseTitle : FisherWords.VolumeTenantTitle;
            bool eventsKept = whole || forFile.Store.Options.Events.TenancyStyle == TenancyStyle.Conjoined;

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
    private async Task<SharedRead> SharedRowAsync(FisherResolvedScope resolved, CancellationToken budgetToken, CancellationToken callerToken)
    {
        if (!resolved.File.Exists)
        {
            return new SharedRead(null, false, true);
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

            return new SharedRead(tables == 0 ? null : new TenantSharedRow(tables, new TenantCell(Number(total), FisherWords.SharedRowTitle)), true, true);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            // The budget is spent, not the visitor gone: the page says so rather than going blank.
            return new SharedRead(new TenantSharedRow(1, new TenantCell(FisherWords.NotReadInTime, FisherWords.BudgetSpentTitle((int) Budget.TotalSeconds))), true, false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not count the single-tenanted collections of Fisher store {StoreKey} for the Tenants page ({ExceptionType})", StudioLogValue.Cap(resolved.StoreKey), exception.GetType().Name);
            }

            return new SharedRead(null, true, false);
        }
    }

    /// <summary>What the footer's read came to: the row, whether a read ran at all, and whether it completed.</summary>
    private sealed record SharedRead(TenantSharedRow? Row, bool Ran, bool Succeeded);

    // -------------------------------------------------------------------------------------------------
    // The audit
    // -------------------------------------------------------------------------------------------------

    /// <summary>One ring entry (and, for a read that completed, one event 9807) for the first read, in this circuit, of a database's volumes - and one more for the first that failed.</summary>
    private async Task RecordVolumesReadAsync(StudioScope whole, int tenants, bool succeeded, string? outcome = null)
    {
        string kind = succeeded ? LedgerKind : LedgerFailedKind;

        if (!ledger.TryRecord(TableRowAuditLedger.Key(whole.StoreKey, whole.DatabaseId, LedgerSchema, LedgerRelation, kind), kind, out _))
        {
            return;
        }

        gate.Record(
            FisherWords.VolumesAuditAction,
            FisherWords.VolumesAuditTarget,
            succeeded ? StudioActionOutcome.Succeeded : StudioActionOutcome.Failed,
            succeeded ? outcome ?? FisherWords.VolumesRead(tenants) : FisherWords.VolumesReadFailed,
            StudioCapability.BrowseDatabase,
            whole);

        if (succeeded && logger.IsEnabled(LogLevel.Information))
        {
            logger.TenantVolumesRead(await authorization.UserNameAsync().ConfigureAwait(false), tenants, whole.StoreKey, whole.DatabaseId);
        }
    }
}
