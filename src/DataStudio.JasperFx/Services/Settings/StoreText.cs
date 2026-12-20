namespace DataStudio.StoreKit.Services.Settings;

/// <summary>
/// The sentences and names the store kit's pages and services say in a store module's own words: the engine's name, the tables and columns it keeps events and documents in,
/// the options a remedy spells, and every sentence that names how the store itself behaves.
/// </summary>
/// <remarks>
/// <para>
/// <b>One per store module, read through <see cref="IStoreSettings.StoreText" />.</b> A sentence that is true of every store module is written once, in the kit; a sentence that names
/// the store library, its tables or its options is a member here, and each module says it in its own words. The kit never falls back to one module's words: it reads the registered
/// settings'. Nothing here is a new sentence: each member is the exact string the Marten module's pages and services said before the kit existed, so the move changed no word a visitor
/// reads (D49).
/// </para>
/// <para>
/// Prose that a page wrote across several lines of markup is one member whose value joins those lines with single spaces. A member that takes parameters takes them already formatted
/// (a count, a version, a name); what it composes is the sentence, never the formatting of its values.
/// </para>
/// </remarks>
internal abstract class StoreText
{
    // ---- The store engine and the names it gives its things ----

    /// <summary>The store library's name, as a sentence says it: <c>Marten</c>.</summary>
    public abstract string EngineName { get; }

    /// <summary>
    /// The JSON viewer's menu item that copies a node as the store's LINQ member path, in full (<c>Copy Marten LINQ path</c>), or <see langword="null" /> for a store
    /// whose LINQ takes no such path: the item is then not offered.
    /// </summary>
    public abstract string? LinqPathLabel { get; }

    /// <summary>The store's own aggregator, as the time-travel and stepper notes name it.</summary>
    public abstract string OwnAggregator { get; }

    /// <summary>What the event flow calls the event types the store itself declares (the heading, the toggle).</summary>
    public abstract string OwnEventsLabel { get; }

    /// <summary>What leads a list of the event types the store itself declares, in the flow's read summary.</summary>
    public abstract string OwnEventsPrefix { get; }

    /// <summary>The table every event is stored in.</summary>
    public abstract string EventsTable { get; }

    /// <summary>The table every stream is stored in.</summary>
    public abstract string StreamsTable { get; }

    /// <summary>The table the async daemon keeps each shard's position in.</summary>
    public abstract string ProgressionTable { get; }

    /// <summary>The table a projection's start floors are stored in.</summary>
    public abstract string FloorsTable { get; }

    /// <summary>The side table the boundary versions of DCB saves are kept in.</summary>
    public abstract string TagVersionTable { get; }

    /// <summary>The sequence event numbers are drawn from.</summary>
    public abstract string EventsSequence { get; }

    /// <summary>What every tag table's name starts with.</summary>
    public abstract string TagTablePrefix { get; }

    /// <summary>What every natural-key lookup table's name starts with.</summary>
    public abstract string NaturalKeyTablePrefix { get; }

    /// <summary>The GIN index over the hstore tag column of the events table.</summary>
    public abstract string HStoreTagIndexName { get; }

    /// <summary>The document table's last-modified metadata column.</summary>
    public abstract string LastModifiedColumn { get; }

    /// <summary>
    /// What the Documents page calls the <c>_recent</c> pseudo-collection wherever a visitor sees it (the rail's chip, the page's title and heading): the key is only its address. True of every store module, so it is the kit's.
    /// </summary>
    public virtual string RecentCollectionLabel => "Recently modified";

    /// <summary>The document table's soft-delete metadata column.</summary>
    public abstract string DeletedColumn { get; }

    /// <summary>The metadata column whose value is an assembly-qualified .NET type name.</summary>
    public abstract string DotNetTypeColumn { get; }

    /// <summary>The metadata column that names a document's subclass.</summary>
    public abstract string DocTypeColumn { get; }

    /// <summary>The metadata column optimistic concurrency checks.</summary>
    public abstract string VersionColumn { get; }

    /// <summary>What the Overview and Stores name the database server.</summary>
    public abstract string ServerLabel { get; }

    /// <summary>
    /// What a database is identified by on the Configuration page, as the sentence's list says it (<c>server, port, name and schema</c>): the fields the module's databases have, which a
    /// database file does not share with a database server.
    /// </summary>
    public abstract string DatabaseIdentityFields { get; }

    /// <summary>The Configuration page's header of a duplicated field's column type.</summary>
    public abstract string ColumnTypeHeader { get; }

    /// <summary>The call a host adds to register the module, as a remedy spells it.</summary>
    public abstract string RegistrationCall { get; }

    /// <summary>The option that names the policy deciding which store a visitor may see.</summary>
    public abstract string ScopePolicyOption { get; }

    /// <summary>The option that sets a projection's lag thresholds.</summary>
    public abstract string ProjectionThresholdsOption { get; }

    /// <summary>
    /// Whether the store module has an option that sets a projection's lag thresholds at all (<see cref="ProjectionThresholdsOption" /> then names it). <see langword="false" /> for a module that has none:
    /// the projections page then does not say that an option may name the shard's projection, only that the shard's own progression row may carry thresholds.
    /// </summary>
    public virtual bool HasProjectionThresholdsOption => true;

    /// <summary>The option that sets how long a rebuild gives each shard.</summary>
    public abstract string RebuildShardTimeoutOption { get; }

    /// <summary>The hover on the daemon's mode badge: which option does not change it.</summary>
    public abstract string DaemonModeTitle { get; }

    /// <summary>The title of the empty state of a page with no store to show.</summary>
    public abstract string NoStoreTitle { get; }

    /// <summary>A page's empty state when nothing is selected or no store is authorized.</summary>
    public abstract string NoStoreSelected { get; }

    /// <summary>A page's empty state when no store is authorized to the visitor.</summary>
    public abstract string NoStoreAuthorized { get; }

    /// <summary>The call that makes a document type keep a row per tenant, as the Tenants page spells it.</summary>
    public abstract string ConjoinedCall { get; }

    /// <summary>The option a host lists its tenants' ids in, as the Tenants page names it.</summary>
    public abstract string KnownTenantIdsName { get; }

    /// <summary>
    /// Whether a database that is not one tenant's alone can hold a collection that is not tenanted, so that the Tenants page says where those are counted (<see cref="UntenantedCollectionsNote" />).
    /// <see langword="false" /> for a module whose shared database cannot: it refuses such a collection there, and the page never says it.
    /// </summary>
    public virtual bool SharedDatabaseHoldsUntenantedCollections => true;

    /// <summary>The Tenants page's one sentence on the collections that are not tenanted, in a database that is not one tenant's alone: no footer counts them and no tenant's row does.</summary>
    public virtual string UntenantedCollectionsNote =>
        "A tenant's row counts the collections that are not tenanted only where its database is that tenant's alone; the others are counted on their database's own pages.";

    // ---- The Tenants page's notice for a list that is empty (#215): one of these three, as a visible line ----

    /// <summary>The Tenants page's notice when the list could not be made at all: discovery is off for the module that has a switch, and no table of the store holds rows per tenant for the one that has none.</summary>
    /// <param name="knownTenantIdsName">The option a host lists its tenants' ids in (<see cref="KnownTenantIdsName" />).</param>
    public abstract string TenantListUnavailableNotice(string knownTenantIdsName);

    /// <summary>The Tenants page's notice when the tables that hold rows per tenant were read and hold none, or do not exist yet: "no tenant yet", which refuses every typed tenant.</summary>
    public abstract string TenantListNothingYetNotice { get; }

    /// <summary>The Tenants page's notice when the read that lists the tenants failed: not off, not empty, and no tenant can be chosen until it succeeds.</summary>
    public abstract string TenantListFailedNotice { get; }

    /// <summary>The heading of the connection page's section on how the store uses the connection, which the Configuration page links to.</summary>
    public abstract string ConnectionSectionTitle { get; }

    /// <summary>The call that duplicates a member into a column of its own, as the Configuration page spells it.</summary>
    public abstract string DuplicatedFieldCall { get; }


    // ---- Documents ----

    /// <summary>The rail's hover on the optimistic-concurrency flag.</summary>
    public abstract string OptimisticConcurrencyFlagTitle { get; }

    /// <summary>The rail's hover on a collection whose table has no statistics.</summary>
    public abstract string NeverAnalysedLabel { get; }

    /// <summary>The rail's hover on an estimated count.</summary>
    public abstract string EstimatedCountLabel { get; }

    /// <summary>The list's hover on an estimated count.</summary>
    public abstract string EstimatedCountTitle { get; }

    /// <summary>The list's hover on a count that is unknown because the table has no statistics.</summary>
    public abstract string NeverAnalysedEstimateTitle { get; }

    /// <summary>The empty state of the documents page, up to the word that names where the studio learned it.</summary>
    public abstract string PickCollectionLead { get; }

    /// <summary>The banner on a soft-deleted document.</summary>
    public abstract string SoftDeletedBanner { get; }

    /// <summary>What a soft delete of one document does, after the sentence's lead.</summary>
    public abstract string SoftDeleteDocumentTail(string table);

    /// <summary>The bulk delete's confirmation for a soft-deleted collection.</summary>
    public abstract string BulkSoftDeleteMessage(string alias);

    /// <summary>Why an edit of a document its projection writes is refused: what the edit would move off the stream's version, and what to do instead.</summary>
    /// <param name="id">The document's id, which is also the id of the stream its projection reads, escaped and bounded.</param>
    public abstract string ProjectionOwnedEditRefusal(string id);

    /// <summary>The note on a document a projection writes: whose events it comes from, and that the studio does not edit it.</summary>
    /// <param name="id">The document's id, as the page shows it.</param>
    public abstract string ProjectionOwnedNote(string id);

    /// <summary>What the JSON editor's hint says about how the store keeps what is saved (after <c>Ctrl+Enter saves, Esc cancels.</c>), or <see langword="null" /> when it has nothing to add.</summary>
    public abstract string? EditorStorageNote { get; }

    /// <summary>The footnote of the raw JSON view of a document or an event: what the stored copy is and is not.</summary>
    public abstract string RawJsonNote { get; }

    /// <summary>The search syntax help's line for the store's JSON containment filter (<c>@&gt;</c>), or <see langword="null" /> where the store has no such filter and the line is not drawn.</summary>
    public abstract string? ContainmentFilterNote { get; }

    /// <summary>The hover on a soft-deleted row's badge.</summary>
    public abstract string SoftDeletedBadgeTitle { get; }

    /// <summary>The hover on the filter that shows the live documents only.</summary>
    public abstract string LiveDocumentsTitle { get; }

    /// <summary>What the Recent region says when the scan ran out of time.</summary>
    public abstract string TooLargeNotice { get; }

    /// <summary>What follows the stored and mapped type names in the type-mismatch alert.</summary>
    public abstract string DeserializesIntoMappedType { get; }

    /// <summary>The hover on a collection's upsert function.</summary>
    public abstract string UpsertFunctionTitle { get; }

    /// <summary>The hover on a collection that has no upsert function.</summary>
    public abstract string NoUpsertFunctionTitle { get; }

    /// <summary>The hover on a document's stored size.</summary>
    public abstract string StoredSizeTitle { get; }

    /// <summary>What an agreement check says when a duplicated column and its JSON differ.</summary>
    public abstract string ColumnJsonDisagree { get; }

    /// <summary>The write-preview dialog's heading over the store's own preview.</summary>
    public abstract string PreviewHeading { get; }

    /// <summary>The dialog's sentence when the store's own preview keeps what the round trip keeps.</summary>
    public abstract string PreviewAgrees { get; }

    /// <summary>The dialog's lead sentence when the store's own preview keeps something else.</summary>
    public abstract string PreviewDisagrees { get; }

    /// <summary>The dialog's title of what only the store's own preview keeps.</summary>
    public abstract string PreviewOnlyStoreKeeps { get; }

    /// <summary>The dialog's lead when the store's own preview refused the edit; the reason follows.</summary>
    public abstract string PreviewRefusedLead { get; }

    /// <summary>The reason the store's own preview is not available.</summary>
    public abstract string PreviewUnavailable { get; }


    // ---- Streams, events and tags ----

    /// <summary>Time travel's note when it folds one tenant's events only.</summary>
    public abstract string TimeTravelTenantNote { get; }

    /// <summary>The stepper's note when it folds one tenant's events only.</summary>
    public abstract string StepperTenantNote { get; }

    /// <summary>What Stream detail says an archived stream still is.</summary>
    public abstract string ArchivedStreamNote { get; }

    /// <summary>The note about archiving, said in the dialog that confirms it.</summary>
    public abstract string ArchiveNote { get; }

    /// <summary>The label of the menu a detail page's rare and destructive actions are in (D55): it is true of every store module.</summary>
    public virtual string MoreActions => "More actions";

    /// <summary>The archive confirmation.</summary>
    public abstract string ArchiveMessage(string id);

    /// <summary>Why an archived stream replays to nothing.</summary>
    public abstract string AggregateStreamArchived { get; }

    /// <summary>Why a version past the stream's end replays to nothing; the stream's version is already <c>?</c> when unknown.</summary>
    public abstract string AggregateVersionPastEnd(string streamVersion, string version);

    /// <summary>The stepper's note under a failed step.</summary>
    public abstract string StepperStopsHere { get; }

    /// <summary>The stepper's note when the aggregate does not exist before a step.</summary>
    public abstract string NoAggregateYet { get; }

    /// <summary>The stepper's note when the aggregate is deleted at a step.</summary>
    public abstract string AggregateDeletedHere { get; }

    /// <summary>The stepper's change text for an event that deleted the aggregate.</summary>
    public abstract string EventDeletedAggregate { get; }

    /// <summary>The stepper's reason for an archived stream.</summary>
    public abstract string StepperArchived { get; }

    /// <summary>How Event types says an hstore store keeps its tags.</summary>
    public abstract string TagStorageHStore { get; }

    /// <summary>The feed's hover on the high-water figure.</summary>
    public abstract string HighWaterTitle { get; }

    /// <summary>The line under the streams list's heading: how it is ordered.</summary>
    public abstract string StreamOrderExplanation(bool tracksAppends, string appendMode);

    /// <summary>The verdict when a tag table has no index leading with the value.</summary>
    public abstract string TagTableNoIndex(string table);

    /// <summary>The verdict when the hstore column has its GIN index.</summary>
    public abstract string HStoreIndexBacked(string indexName);

    /// <summary>The verdict when the hstore column has no GIN index.</summary>
    public abstract string HStoreNoIndex { get; }

    /// <summary>Why a tag estimate is withheld for one tenant of a conjoined store.</summary>
    public abstract string CrossTenantEstimateNote { get; }

    /// <summary>Why a page's tags were not read with it.</summary>
    public abstract string TagsDeferred(string table, long threshold);

    /// <summary>Why a step is folded from the start because of a delete event.</summary>
    public abstract string DeleteEventReason(string eventTypeName);

    /// <summary>Why a step is folded from the start for a projection whose fold the studio has not read.</summary>
    public abstract string FoldedFromTheStartReason(string aggregateName, string runtimeName);

    /// <summary>Why a step is folded from the start for a projection that overrides a batch method.</summary>
    public abstract string BatchOverrideReason(string runtimeName, string overridden);


    // ---- Dead letters and the event flow ----

    /// <summary>What a dead-letter group whose events are all skipped, or none of which the scope can see, says on its button.</summary>
    public abstract string DeadLetterNothingLeft { get; }

    /// <summary>How a dead-letter group names an event that is no longer in the events table.</summary>
    public abstract string DeadLetterNotInEvents { get; }

    /// <summary>What the Dead letters page says when failures park.</summary>
    public abstract string DeadLetterParkingNotice { get; }

    /// <summary>
    /// The one place a dead letter does come out of parking, said once for every store module: discarding a parked identity replays it, and dead-letters each event that still fails
    /// (JasperFx's identity rebuild, which Marten and Fisher both run).
    /// </summary>
    public virtual string DeadLetterDiscardNote => "Discarding a parked identity writes a dead letter for each of its events that still fails.";

    /// <summary>
    /// What the Dead letters page says when failures park, written from what this store does with each kind: when both are parked it is <see cref="DeadLetterParkingNotice" />, and otherwise it
    /// says, for each kind, whether the failure parks the identity, pauses the projection or is skipped into a dead letter that is listed here.
    /// </summary>
    /// <param name="apply">What the store does with an event whose apply throws.</param>
    /// <param name="serialization">What the store does with an event that cannot be deserialized.</param>
    public virtual string DeadLetterParkingNoticeFor(FailureHandling apply, FailureHandling serialization)
    {
        if (apply == FailureHandling.Park && serialization == FailureHandling.Park)
        {
            return DeadLetterParkingNotice;
        }

        return "On this store, " + FailureClause("a failing apply", apply) + ", and " + FailureClause("an event that cannot be deserialized", serialization)
            + " (StoreOptions.Projections.Errors.ApplyErrors and SerializationErrors). " + DeadLetterDiscardNote + " Parked identities are " + EngineName + "'s own list.";

        static string FailureClause(string failure, FailureHandling handling) => handling switch
        {
            // Park is the option's name for "park where it can": a projection that cannot find one identity's events again pauses instead.
            FailureHandling.Park => failure + " parks the identity (or pauses the projection where it cannot) and writes no dead letter",
            FailureHandling.Pause => failure + " pauses the projection and writes no dead letter",
            _ => failure + " is skipped and recorded as a dead letter, which is listed here",
        };
    }

    /// <summary>What the Dead letters page's link to the parked identities says, when the store parks failures.</summary>
    public abstract string DeadLetterParkedLink { get; }

    // ---- Parked identities ----

    /// <summary>What the parked identities page says about what the list is, above it.</summary>
    public abstract string ParkedIdentitiesIntro { get; }

    /// <summary>What the projections page and the parked identities page say when the store's list does not exist yet: one quiet sentence.</summary>
    public abstract string ParkedIdentitiesNotCreated { get; }

    /// <summary>
    /// What the projections page and the parked identities page say, in one quiet sentence, to a visitor pinned to one tenant when the store records its parked identities without a tenant in a database that
    /// is not that tenant's alone: it names no other tenant and gives no count.
    /// </summary>
    public abstract string ParkedIdentitiesNotAttributable { get; }

    /// <summary>
    /// What the projections page says when the parked identities are too many to count by projection, shard and tenant: the badges are what the first groups hold, and a projection may show none, or
    /// a count of at least, though identities are parked there. Said once, in the kit's words: it is true of every store module that lists them.
    /// </summary>
    public virtual string ParkedCountsTruncated =>
        "So many projections, shards and tenants have identities parked that the counts stop at the first of them: a projection may show no badge, or a smaller count, though identities are parked there. Open a projection's parked identities to see its own.";

    /// <summary>What the parked identities page says, reached by its address, for a store that does not park an identity.</summary>
    public abstract string ParkedIdentitiesUnsupported { get; }

    /// <summary>What the parked identities page says when the projection and shard it was opened on hold none in this scope.</summary>
    public abstract string ParkedIdentitiesNone { get; }

    /// <summary>What the parked identities page's heading says when it was opened at a place beyond the last row of a list that holds rows.</summary>
    public virtual string ParkedIdentitiesPastEndTitle => "Past the end of the list";

    /// <summary>
    /// What the parked identities page says, under that heading: where the page starts and how many identities the list holds. The numbers are counts, formatted here (never from an <see cref="int" />,
    /// whose sum with an offset at its top would wrap).
    /// </summary>
    /// <param name="first">The row the page would start at.</param>
    /// <param name="total">How many identities are parked in this scope for the projection and shard.</param>
    public virtual string ParkedIdentitiesPastEnd(long first, long total) =>
        "This page starts at row " + first.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + ", and only " + total.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
        + (total == 1 ? " identity is" : " identities are") + " parked here for this projection and shard.";

    /// <summary>What the parked identities page's heading says for a projection name the store does not register.</summary>
    public virtual string ParkedIdentitiesUnknownProjectionTitle => "No such projection";

    /// <summary>What the parked identities page says under that heading; <paramref name="projection" /> is the name the address carried.</summary>
    /// <param name="projection">The name the address carried.</param>
    public virtual string ParkedIdentitiesUnknownProjection(string projection) =>
        "This store has no projection named " + projection + ", so there is no list of parked identities to show for it. Use the badge beside a projection on the projections page.";

    /// <summary>What the parked identities page's heading for an address that names no projection says.</summary>
    public abstract string ParkedIdentitiesNoProjectionTitle { get; }

    /// <summary>What the parked identities page says, under that heading, about naming a projection.</summary>
    public abstract string ParkedIdentitiesNoProjection { get; }

    /// <summary>What the parked identities page's heading says when the projection and shard it was opened on hold none in this scope.</summary>
    public abstract string ParkedIdentitiesNoneTitle { get; }

    /// <summary>The link on the parked identities page that goes back to the projections page.</summary>
    public abstract string ParkedBackToProjections { get; }

    /// <summary>What the projections page says when the parked identities could not be counted; <paramref name="detail" /> is what went wrong.</summary>
    public abstract string ParkedIdentitiesReadFailed(string detail);

    /// <summary>What the parked identities page's footer says of the rows on screen; both numbers are already formatted.</summary>
    public abstract string ParkedRowsRange(string first, string last);

    /// <summary>What the projections page's parked badge says on hover; <paramref name="count" /> is the number, already formatted.</summary>
    public abstract string ParkedBadgeTitle(string count);

    /// <summary>What the Dead letters page says when the host hides the dead-letter type.</summary>
    public abstract string DeadLettersHidden { get; }

    /// <summary>What the grouped view says, in the type column, of a group whose event is no longer in the events table.</summary>
    public abstract string DeadLetterGroupTypeMissing { get; }

    /// <summary>What a skip is refused with, and the skip button's hover says, on a store whose event skipping is off; it names the setting.</summary>
    public abstract string SkippingOffMessage { get; }

    /// <summary>What a skip is refused with, and the skip button's hover says, on a store whose events table has no column to record a skip in.</summary>
    public abstract string NoSkipColumnMessage { get; }


    // ---- Stream compaction and rewind ----

    /// <summary>Why a per-tenant rewind is refused for a tenant whose id has a colon.</summary>
    public abstract string RewindTenantNotAddressable(string tenant);

    /// <summary>What an unknown subscription's rewind is reported as.</summary>
    public abstract string SubscriptionNotRecognised(string projection, string? tenantId);

    /// <summary>The refusal a tagged stream gets back from the database, in the studio's words.</summary>
    public abstract string TaggedStreamRefused(string? table);

    /// <summary>The verdict when the stream was archived before the store read it.</summary>
    public abstract string CompactionArchivedBeforeRead { get; }

    /// <summary>The verdict when the compaction watermark did not move.</summary>
    public abstract string CompactionStillAt(string through, bool skipping, string planned);

    /// <summary>The unconfirmed reason when the watermark passed the planned version.</summary>
    public abstract string CompactionWatermarkPast(string through, string planned);

    /// <summary>Why events after the watermark stayed in the stream.</summary>
    public abstract string CompactionLeftOut(bool skipping, string left, bool single);

    /// <summary>What the dialog says when the events fold to no aggregate.</summary>
    public abstract string FoldsToNothing(string aggregateName, string version);

    /// <summary>The Compact button's title while it is disabled for <see cref="FoldsToNothing" />.</summary>
    public abstract string NothingToCompact(string aggregateName, string version);

    /// <summary>What the dialog says when the fold could not be run in advance; <paramref name="reason" /> is a clause, or empty.</summary>
    public abstract string FoldNotChecked(string aggregateName, string version, string reason);

    /// <summary>What a compaction that moved nothing because the events fold to no aggregate reports.</summary>
    public abstract string LeftAloneOutcome(string aggregateName, string version);

    /// <summary>Why an archived stream is not offered for compaction.</summary>
    public abstract string CompactionArchivedReason { get; }

    /// <summary>Why a stream whose aggregate has no single-stream projection is not offered.</summary>
    public abstract string CompactionNotRegisteredReason { get; }

    /// <summary>Why a stream with an empty id is not offered.</summary>
    public abstract string CompactionEmptyStreamIdReason { get; }

    /// <summary>What compaction does first, for the confirmation dialog.</summary>
    public abstract string CompactionReads(string version, string name, string compacted);

    /// <summary>What compaction deletes, for the confirmation dialog.</summary>
    public abstract string CompactionDeletesEarlier(string earlier, string compacted, bool wasCompacted, string compactedVersion);

    /// <summary>Why the folded events are gone, not moved.</summary>
    public abstract string CompactionNoArchiver { get; }

    /// <summary>What compaction leaves at the stream's version.</summary>
    public abstract string CompactionVersionStays(string version, string name);

    /// <summary>Why an event appended after the dialog opened is not folded.</summary>
    public abstract string CompactionBoundedAt(string version);

    /// <summary>What a conjoined store's compaction touches.</summary>
    public abstract string CompactionOneTenant(string tenant);

    /// <summary>What a store that keeps DCB tags in tag tables warns of.</summary>
    public abstract string CompactionTagTablesRefuse { get; }

    /// <summary>What a compaction does with the events the daemon was told to skip.</summary>
    public abstract string CompactionSkippedStay(string version);


    // ---- Projections and the async daemon ----

    /// <summary>The hover on the Explain button of the high-water banner.</summary>
    public abstract string ExplainHighWaterTitle { get; }

    /// <summary>The label of the count of transactions the daemon rules out.</summary>
    public abstract string RuledOutLabel { get; }

    /// <summary>The options object a host configures the store through, as the empty Projections screen names it: <c>StoreOptions</c>.</summary>
    public abstract string StoreOptionsName { get; }

    /// <summary>The call that adds a projection to the options, as the empty Projections screen shows it.</summary>
    public abstract string AddProjectionExample { get; }

    /// <summary>The call that adds a snapshot projection to the options, as the empty Projections screen shows it.</summary>
    public abstract string AddSnapshotExample { get; }

    /// <summary>What the stop dialog says when the drain timeout is not positive.</summary>
    public abstract string StopDrainUnbounded { get; }

    /// <summary>What the stop dialog says when the drain timeout is positive.</summary>
    public abstract string StopDrainBounded(string drain);

    /// <summary>What a correction with a tenant selected reaches.</summary>
    public abstract string CorrectionReachTenant(string tenantId);

    /// <summary>What a correction with no tenant selected reaches in a store of several databases; <paramref name="names" /> is <c>: a, b</c> or empty.</summary>
    public abstract string CorrectionReachEveryDatabase(string names);

    /// <summary>The high-water advance's note when no tenant is selected on a store that numbers its events per tenant.</summary>
    public abstract string TenantPartitionedMarkAll { get; }

    /// <summary>The high-water advance's note for one tenant of such a store.</summary>
    public abstract string TenantPartitionedMark(string tenant);

    /// <summary>The reach of an advance with a tenant selected on such a store.</summary>
    public abstract string TenantReachMark(string tenant);

    /// <summary>What the advance's storage check says when the database's AutoCreate is None.</summary>
    public abstract string StorageEnsureNone { get; }

    /// <summary>What the advance's storage check may do in a tenant's database.</summary>
    public abstract string StorageEnsureTenant(string mode);

    /// <summary>What the advance's storage check may do across every database of the store.</summary>
    public abstract string StorageEnsureEveryDatabase(string mode);

    /// <summary>The hand-over block of the orphaned progression rows.</summary>
    public abstract string OrphanHandOver { get; }

    /// <summary>What introduces the store's own removal call in the hand-over block.</summary>
    public abstract string OrphanCallLead { get; }

    /// <summary>What the removal statements do and do not do.</summary>
    public abstract string OrphanSqlNote { get; }

    /// <summary>The store's own removal of one progression row by its exact name, as C# a person pastes into the host's code; <see langword="null" /> for a name that would not read on screen as what it is.</summary>
    public abstract string? OrphanRemovalCall(string name);

    /// <summary>What the Remove dialog says.</summary>
    public abstract string RemoveOrphanMessage(string name, string? databaseAutoCreate, string? lastWritten);

    /// <summary>The message for a row that was in the table at the re-check and not at the call.</summary>
    public abstract string RemovalAlreadyGone(string name);

    /// <summary>Why nothing advances one tenant's row on a store that does not number its events per tenant.</summary>
    public abstract string TenantRowWithoutPartitioning(string projection);

    /// <summary>Why nothing advances a row whose name is no shard name the store writes.</summary>
    public abstract string UnclaimedShardName { get; }

    /// <summary>Where a rebuild replays from when the floors table does not exist.</summary>
    public abstract string FloorsTableMissing { get; }

    /// <summary>What a start floor would do, when none is stored.</summary>
    public abstract string FloorNoneNote { get; }

    /// <summary>Why a shard that is being rebuilt is not judged.</summary>
    public abstract string RebuildingNotJudged { get; }

    /// <summary>What the high-water explanation says when no open transaction could hold the gap.</summary>
    public abstract string HighWaterNoReserver { get; }

    /// <summary>What the daemon card says of a coordinator with no leadership loop.</summary>
    public abstract string ExplicitCoordination(string running);

    /// <summary>What the daemon card says of a coordinator that is not the store's own.</summary>
    public abstract string ForeignCoordination(string running);


    // ---- Shape checks ----

    /// <summary>The finding for documents that name a subclass the type no longer registers.</summary>
    public abstract string ShapeUnknownSubclass(string head, string detail, string typeName);

    /// <summary>The finding for events with no registered type whose type is loaded.</summary>
    public abstract string ShapeUnregisteredEventLoaded(string count, string typeName, string? loaded, string clr);

    /// <summary>The finding for an events table that lacks columns the configuration reads.</summary>
    public abstract string ShapeEventColumnsMissing(string schema, IReadOnlyList<string> missing);

    /// <summary>What a shape check says of a table the database does not have.</summary>
    public abstract string ShapeTableMissing { get; }

    /// <summary>What a shape check says when the table has no statistics.</summary>
    public abstract string ShapeNotAnalysed { get; }

    // ---- Page anatomy (D55): short labels true of every store module ----

    /// <summary>The title of the Projections page's folded panel of the daemon's controls and explanations: <c>Daemon details</c>.</summary>
    public virtual string DaemonDetails => "Daemon details";
}
