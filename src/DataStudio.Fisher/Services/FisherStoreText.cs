using System.Globalization;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Services.Json;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's words for the store kit (<see cref="StoreText" />): what the kit's pages and services say about a Fisher store - its tables, its columns, the calls that spell its
/// options and how it behaves - in Fisher's own terms.
/// </summary>
/// <remarks>
/// <para>
/// <b>Table names are the default-schema names.</b> A store with <c>DatabaseSchemaName</c> set prefixes every table (<c>&lt;schema&gt;_fi_events</c>), and these words are process-wide, so a kit
/// sentence built around <see cref="EventsTable" /> says <c>fi_events</c> for such a store; every table a page lists comes from the file's own catalog with its real name. An accepted
/// limitation, said in the P402-0 report (O7).
/// </para>
/// <para>
/// <b>Members the Fisher pages do not reach.</b> Fisher keeps tags in tables only, numbers every event store-wide, skips no event and has no per-document upsert function, so a few members
/// of the kit's words are never drawn on a Fisher host. Each is still said, with a neutral and true sentence, because the member is abstract; <c>FisherStoreWordsTests</c> names them.
/// </para>
/// <para>Pinned by <c>WordsTests_DataStudioFisherStore</c>. No sentence names another module's product or driver (<c>FisherWordsTests</c>).</para>
/// </remarks>
internal sealed class FisherStoreText : StoreText
{
    /// <summary>The Fisher module's store words.</summary>
    public static StoreText Instance { get; } = new FisherStoreText();

    private FisherStoreText()
    {
    }

    // ---- The store engine and the names it gives its things ----

    /// <inheritdoc />
    public override string EngineName => "Fisher";

    /// <inheritdoc />
    /// <remarks>Fisher's LINQ provider (<c>session.Query&lt;T&gt;()</c>, Fisher 2.0.0-rc.4) reads members by their CLR names and indexes arrays, so a member path <c>x.Address.City</c> or <c>x.Items[0].Sku</c> is one a Fisher query takes.</remarks>
    public override string? LinqPathLabel => "Copy Fisher LINQ path";

    /// <inheritdoc />
    public override string OwnAggregator => "Fisher's own aggregator";

    /// <inheritdoc />
    public override string OwnEventsLabel => "Fisher's own events";

    /// <inheritdoc />
    public override string OwnEventsPrefix => "Fisher's own ";

    /// <inheritdoc />
    public override string EventsTable => "fi_events";

    /// <inheritdoc />
    public override string StreamsTable => "fi_streams";

    /// <inheritdoc />
    public override string ProgressionTable => "fi_event_progression";

    /// <inheritdoc />
    public override string FloorsTable => "fi_projection_floors";

    /// <inheritdoc />
    public override string TagVersionTable => "fi_dcb_tag_version";

    /// <inheritdoc />
    /// <remarks>SQLite has no sequence object: event numbers are the events table's own <c>AUTOINCREMENT</c> key.</remarks>
    public override string EventsSequence => "fi_events.seq_id";

    /// <inheritdoc />
    public override string TagTablePrefix => "fi_event_tag_";

    /// <inheritdoc />
    public override string NaturalKeyTablePrefix => "fi_natural_key_";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher keeps every tag in a table of its own, never in a column of the events table.</remarks>
    public override string HStoreTagIndexName => "fi_event_tag_*";

    /// <inheritdoc />
    public override string LastModifiedColumn => "last_modified";

    /// <inheritdoc />
    public override string DeletedColumn => "is_deleted";

    /// <inheritdoc />
    public override string DotNetTypeColumn => "dotnet_type";

    /// <inheritdoc />
    public override string DocTypeColumn => "doc_type";

    /// <inheritdoc />
    /// <remarks>The column under <c>UseOptimisticConcurrency</c>; a type on numeric revisions keeps <c>revision</c> instead.</remarks>
    public override string VersionColumn => "guid_version";

    /// <inheritdoc />
    public override string ServerLabel => "SQLite";

    /// <inheritdoc />
    public override string DatabaseIdentityFields => "identity, engine, file name and schema";

    /// <inheritdoc />
    public override string ColumnTypeHeader => "SQLite type";

    /// <inheritdoc />
    public override string RegistrationCall => "AddFisher(...)";

    /// <inheritdoc />
    public override string ScopePolicyOption => "FisherOptions.StoreAuthorizationPolicy";

    /// <inheritdoc />
    /// <remarks>Not reached: the module has no lag-threshold option, because each shard's own thresholds are stored in <c>fi_event_progression</c> (<see cref="HasProjectionThresholdsOption" />).</remarks>
    public override string ProjectionThresholdsOption => "the warning and critical thresholds a projection declares";

    /// <inheritdoc />
    public override bool HasProjectionThresholdsOption => false;

    /// <inheritdoc />
    public override string RebuildShardTimeoutOption => "FisherOptions.RebuildShardTimeout";

    /// <inheritdoc />
    public override string DaemonModeTitle => "FisherOptions cannot change this: it is the host's AddAsyncDaemon setting";

    /// <inheritdoc />
    public override string NoStoreTitle => "No Fisher store to show";

    /// <inheritdoc />
    public override string NoStoreSelected => "Nothing has been selected yet, or this application registered no Fisher store you are authorized to see.";

    /// <inheritdoc />
    public override string NoStoreAuthorized => "This application registered no Fisher store that you are authorized to see.";

    /// <inheritdoc />
    /// <remarks>The document type's own call; the event store's is <c>Events.TenancyStyle = TenancyStyle.Conjoined</c>.</remarks>
    public override string ConjoinedCall => "MultiTenanted()";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher has no such option; its tenants come from its tenancy (a directory of files, a registry or a list).</remarks>
    public override string KnownTenantIdsName => "the store's tenancy";

    /// <inheritdoc />
    /// <remarks>Fisher refuses a collection with no tenant column in a file several tenants share (fisher#257), so a shared file holds none and the Tenants page never says where they are counted.</remarks>
    public override bool SharedDatabaseHoldsUntenantedCollections => false;

    /// <inheritdoc />
    /// <remarks>Fisher has no discovery switch: its list is unavailable when no table of the store holds rows per tenant or the file does not exist yet, so the option's name is not said.</remarks>
    public override string TenantListUnavailableNotice(string knownTenantIdsName) =>
        "No table of this store holds rows per tenant yet: there is nothing to list.";

    /// <inheritdoc />
    public override string TenantListNothingYetNotice => "No tenant has a row yet in the tables of this store that keep rows per tenant: there is nothing to list.";

    /// <inheritdoc />
    public override string TenantListFailedNotice =>
        "The tenants of this file could not be read: none of them is listed, and none can be chosen until the read succeeds.";

    /// <inheritdoc />
    public override string ConnectionSectionTitle => "Connection";

    /// <inheritdoc />
    /// <remarks>A duplicated field is a generated column on a Fisher table.</remarks>
    public override string DuplicatedFieldCall => "StoreOptions.Schema.For<T>().Duplicate(x => x.Property)";

    // ---- Documents ----

    /// <inheritdoc />
    public override string OptimisticConcurrencyFlagTitle => "Optimistic concurrency: writes check guid_version";

    /// <inheritdoc />
    public override string NeverAnalysedLabel => "SQLite has never analysed this table";

    /// <inheritdoc />
    public override string EstimatedCountLabel => "Estimated from sqlite_stat1";

    /// <inheritdoc />
    public override string EstimatedCountTitle => "Estimated from sqlite_stat1 (D8)";

    /// <inheritdoc />
    public override string NeverAnalysedEstimateTitle => "SQLite has never analysed this table, so there is no estimate to report. Use the = button beside the collection for an exact count.";

    /// <inheritdoc />
    public override string PickCollectionLead => "Every document type this application registered with Fisher is on the left, with the tables the database has that no mapping claims underneath them. Everything the studio shows here it learned from";

    /// <inheritdoc />
    public override string SoftDeletedBanner => "This document is soft-deleted: the row is still in the table, and Fisher's own queries do not return it.";

    /// <inheritdoc />
    public override string ProjectionOwnedEditRefusal(string id) => FisherWords.WriteProjectionOwned(id);

    /// <inheritdoc />
    public override string ProjectionOwnedNote(string id) => FisherWords.ProjectionOwnedNote(id);

    /// <inheritdoc />
    public override string? EditorStorageNote => "Fisher saves the document as its type serializes it, so member order and whitespace follow the type.";

    /// <inheritdoc />
    public override string RawJsonNote => "Fisher keeps documents and events as JSON text in SQLite. This is that text, re-indented - not the bytes as stored.";

    /// <inheritdoc />
    /// <remarks>SQLite has no JSON containment operator and no index that serves one, so the search syntax help draws no line for it.</remarks>
    public override string? ContainmentFilterNote => null;

    /// <inheritdoc />
    public override string SoftDeleteDocumentTail(string table) =>
        $"{table}, Fisher's own queries stop returning it, and it can be undeleted.";

    /// <inheritdoc />
    public override string BulkSoftDeleteMessage(string alias) =>
        $"'{alias}' is soft-deleted, so these rows stay in the table and Fisher's own queries stop returning them. Each one can be undeleted from its own page. Fisher deletes one document at a time, so each id has its own outcome.";

    /// <inheritdoc />
    public override string SoftDeletedBadgeTitle => "Soft-deleted: still in the table, hidden from Fisher's own queries";

    /// <inheritdoc />
    public override string LiveDocumentsTitle => "Only the live documents - what Fisher itself returns";

    /// <inheritdoc />
    /// <remarks>Fisher adds <c>last_modified</c> without an index; <c>IndexLastModified()</c> on the type's mapping declares one (read at <c>v2.0.0-rc.4</c>).</remarks>
    public override string TooLargeNotice => "Too large to scan: reading the most recently changed documents ran past the studio's query timeout. Fisher declares no index on last_modified, so a collection of any size is sorted in full to answer this - opts.Schema.For<T>().IndexLastModified() on the large ones fixes it.";

    /// <inheritdoc />
    public override string DeserializesIntoMappedType => "Fisher will deserialize it into the mapped type, so any property the stored type had and the mapped one does not is dropped on the next write.";

    /// <inheritdoc />
    /// <remarks>Not reached: SQLite has no stored functions, so there is no per-document upsert function to describe.</remarks>
    public override string UpsertFunctionTitle => "SQLite has no stored functions, so Fisher writes this collection with statements of its own; the studio never calls them directly";

    /// <inheritdoc />
    public override string NoUpsertFunctionTitle => "Fisher writes through inline statements and creates no per-document upsert function";

    /// <inheritdoc />
    public override string StoredSizeTitle => "length(cast(data as blob)) - the byte length of the stored JSON text";

    /// <inheritdoc />
    /// <remarks>Not reached: a duplicated field is a generated column on a Fisher table, so it cannot disagree with the JSON it is computed from.</remarks>
    public override string ColumnJsonDisagree => "The column and the JSON disagree. A generated column is computed from the JSON, so something altered the table's definition.";

    /// <inheritdoc />
    public override string PreviewHeading => "What Fisher's own preview keeps";

    /// <inheritdoc />
    public override string PreviewAgrees => "Fisher's own preview of this save keeps exactly what the round trip above keeps.";

    /// <inheritdoc />
    public override string PreviewDisagrees => "Fisher's own preview of this save keeps something different from the round trip above.";

    /// <inheritdoc />
    public override string PreviewOnlyStoreKeeps => "Only Fisher keeps";

    /// <inheritdoc />
    public override string PreviewRefusedLead => "Fisher's own preview refused this edit, as its own save of it would:";

    /// <inheritdoc />
    public override string PreviewUnavailable => "This store does not offer Fisher's own preview of a save.";

    // ---- Streams, events and tags ----

    /// <inheritdoc />
    public override string TimeTravelTenantNote => "Folds the events appended under this tenant, as the timeline shows. On a conjoined Fisher store a stream belongs to one tenant, so this is Fisher's own aggregate of the stream.";

    /// <inheritdoc />
    public override string StepperTenantNote => "Folds the events appended under this tenant, as the stream's timeline shows. On a conjoined Fisher store a stream belongs to one tenant, so this is how Fisher folds it.";

    /// <inheritdoc />
    public override string ArchivedStreamNote => "Its events are still here and are still replayable, but Fisher's queries skip them unless a query asks for archived events, and the async daemon does not feed them to projections.";

    /// <inheritdoc />
    /// <remarks>Fisher has <c>UnArchiveStream</c>, which the application's own code can call; the studio offers no un-archive (O4).</remarks>
    public override string ArchiveNote => "Archiving marks the stream and all of its events archived. It is a write, it is audited, and this studio has no un-archive operation: Fisher's UnArchiveStream, called from the application's own code, undoes it.";

    /// <inheritdoc />
    public override string ArchiveMessage(string id) =>
        $"Archiving marks stream {id} and every one of its events as archived. This studio has no un-archive operation, so this cannot be undone from here; Fisher's UnArchiveStream, called from the application's own code, undoes it.";

    /// <inheritdoc />
    public override string AggregateStreamArchived => "This stream is archived, and Fisher's stream fetch never returns archived events - so replaying it produces nothing whatever the aggregate does. That is Fisher's own behaviour, not a limitation of this screen.";

    /// <inheritdoc />
    public override string AggregateVersionPastEnd(string streamVersion, string version) =>
        $"This stream ends at version {streamVersion}, and version {version} is past it, so there is no state of the stream at that version.";

    /// <inheritdoc />
    public override string StepperStopsHere => "The stepper stops here. Fisher's aggregate of this stream at this version, or any later one, is this failure, so nothing after it is folded. The aggregate before it is shown below.";

    /// <inheritdoc />
    public override string NoAggregateYet => "There is no aggregate yet: Fisher's aggregator has produced nothing from the events up to this one.";

    /// <inheritdoc />
    public override string AggregateDeletedHere => "Fisher's aggregator answers nothing after this event: the aggregate is deleted here.";

    /// <inheritdoc />
    public override string EventDeletedAggregate => "This event deleted the aggregate: Fisher's aggregator answers nothing after it.";

    /// <inheritdoc />
    public override string StepperArchived => "This stream is archived, and Fisher's stream read never returns archived events - so there is nothing to step through, whatever the aggregate does.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher keeps every tag in a table of its own.</remarks>
    public override string TagStorageHStore => "Kept in tag tables, one per tag type, named fi_event_tag_ followed by the type's suffix - not in a column of fi_events.";

    /// <inheritdoc />
    public override string HighWaterTitle => "the highest seq_id of fi_events (0 until it holds one)";

    /// <inheritdoc />
    /// <remarks>Fisher has no append mode: both arguments are ignored and the one sentence is true of every store.</remarks>
    public override string StreamOrderExplanation(bool tracksAppends, string appendMode) =>
        "Ordered by fi_streams.timestamp, which every append updates - so these are the streams that were written to most recently.";

    /// <inheritdoc />
    public override string TagTableNoIndex(string table) =>
        $"No index on {table} leads with value - Fisher declares its primary key (value, seq_id) that way, so this file differs from the store's configuration - and the filter reads the whole tag table.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher has no hstore column to index.</remarks>
    public override string HStoreIndexBacked(string indexName) =>
        $"Index-backed: {indexName} serves the filter.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher has no hstore column to index.</remarks>
    public override string HStoreNoIndex => "Fisher keeps its tags in tag tables, so there is no index on the events table to look for.";

    /// <inheritdoc />
    public override string CrossTenantEstimateNote => "No estimate in this scope: sqlite_stat1 counts every tenant's tags, and this event store is conjoined-tenanted.";

    /// <inheritdoc />
    public override string TagsDeferred(string table, long threshold) =>
        $"Tags are not shown yet: {table} holds more than {threshold.ToString("N0", CultureInfo.InvariantCulture)} rows (FisherOptions.ExactCountThreshold). Load them to read the tags of the events on the page now; events that arrive later are shown without tags until you load again.";

    /// <inheritdoc />
    public override string DeleteEventReason(string eventTypeName) =>
        $"The projection registers {eventTypeName} with DeleteEvent<T>(), which Fisher's aggregator can apply to the whole batch of events it folds rather than to that event alone - so from that event on, each step is folded from the stream's first event, as Fisher's own aggregate of the stream up to it would be.";

    /// <inheritdoc />
    public override string FoldedFromTheStartReason(string aggregateName, string runtimeName) =>
        $"Fisher folds {aggregateName} through {runtimeName}, which is not a projection whose fold the studio has read to be one event at a time - so each step is folded from the stream's first event, as Fisher's own aggregate of the stream up to it would be.";

    /// <inheritdoc />
    public override string BatchOverrideReason(string runtimeName, string overridden) =>
        $"{runtimeName} overrides {overridden}, which Fisher hands a whole batch of events at once - so each step is folded from the stream's first event, as Fisher's own aggregate of the stream up to it would be.";

    // ---- Dead letters and the event flow ----

    /// <inheritdoc />
    public override string DeadLetterNothingLeft => "Every event of this group that this scope can see is skipped already, or no longer in fi_events.";

    /// <inheritdoc />
    public override string DeadLetterNotInEvents => "(not in fi_events)";

    /// <inheritdoc />
    /// <remarks>Fisher parks a failing identity in <c>fi_parked_identities</c> (its default error policy for apply and serialization errors is Park) and writes no dead letter for it.</remarks>
    public override string DeadLetterParkingNotice => "This store's async projections park a failing identity where Fisher can park it, and pause the projection where it cannot (StoreOptions.Projections.Errors.ApplyErrors and SerializationErrors are both Park, Fisher's default). Neither parking nor pausing writes a dead letter, so those failures are not listed here. " + DeadLetterDiscardNote + " Parked identities are Fisher's own list, in fi_parked_identities.";

    /// <inheritdoc />
    public override string DeadLetterParkedLink => "Show the parked identities";

    /// <inheritdoc />
    public override string ParkedIdentitiesIntro => "Identities an async projection parked after an event failed for them: Fisher's default error policy parks an identity instead of stopping the projection, which keeps running without it. Read from fi_parked_identities; Data Studio only lists them. To replay or discard one, use the application's own code or, where the application offers the projections command line, projections parked, with --replay or --discard.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNotCreated => "This store's file has no fi_parked_identities table yet, so no identity is parked. Fisher creates it with the rest of the event store's tables.";

    /// <inheritdoc />
    /// <remarks>Reached for a tenant on a store whose events are not conjoined, in a file that is not exclusively that tenant's: Fisher writes its default tenant id in the row, whichever tenant the failing event was for.</remarks>
    public override string ParkedIdentitiesNotAttributable => "Fisher records this file's parked identities under its default tenant id, whichever tenant the failing event was for, so they are listed only under All tenants.";

    /// <inheritdoc />
    /// <remarks>Not reached: the module lists a Fisher store's parked identities, so no read answers <c>Unsupported</c>; the member is abstract, and the sentence is true.</remarks>
    public override string ParkedIdentitiesUnsupported => "This store does not park identities.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNone => "No identity is parked here for this projection and shard.";

    /// <inheritdoc />
    public override string ParkedBadgeTitle(string count) => "Parked in fi_parked_identities: " + count + ". The projection runs on without them. Open the list.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNoProjectionTitle => "Open a projection's parked identities";

    /// <inheritdoc />
    public override string ParkedIdentitiesNoProjection => "Name a projection in the address, or use the badge beside it on the projections page.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNoneTitle => "Nothing parked";

    /// <inheritdoc />
    public override string ParkedBackToProjections => "Back to the projections";

    /// <inheritdoc />
    public override string ParkedIdentitiesReadFailed(string detail) => "Could not read the parked identities: " + detail;

    /// <inheritdoc />
    public override string ParkedRowsRange(string first, string last) => "Rows " + first + " to " + last;

    /// <inheritdoc />
    /// <remarks>Not reached: the module has no option that hides a document type.</remarks>
    public override string DeadLettersHidden => "Dead letters are hidden by the host's configuration.";

    /// <inheritdoc />
    public override string DeadLetterGroupTypeMissing => "not in fi_events";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher skips no event, and fi_events has no column to record a skip in.</remarks>
    public override string SkippingOffMessage => "Fisher records no skipped events, so there is nothing to skip here.";

    /// <inheritdoc />
    public override string NoSkipColumnMessage => "Fisher records no skipped events: fi_events has no is_skipped column.";

    // ---- Stream compaction and rewind ----

    /// <inheritdoc />
    /// <remarks>Reached only if a later release opens the rewind on a Fisher store (O4).</remarks>
    public override string RewindTenantNotAddressable(string tenant) =>
        "Tenant " + tenant + "'s agents are named with its id, and with a ':' in it that name does not read back as this tenant's: the daemon would stop the tenant's agents and Fisher would then refuse the rewind, leaving them stopped. Data Studio does not rewind subscriptions for this tenant.";

    /// <inheritdoc />
    public override string SubscriptionNotRecognised(string projection, string? tenantId) =>
        "Fisher did not recognise the subscription '" + projection + "'" + (string.IsNullOrEmpty(tenantId) ? string.Empty : " for tenant " + tenantId) + ", so nothing was rewound. The daemon stops the agents before it asks Fisher, so check the Projections screen: they may need starting again.";

    /// <inheritdoc />
    public override string TaggedStreamRefused(string? table) =>
        "The database refused to delete the folded events, which carry DCB tags kept in " + (string.IsNullOrEmpty(table) ? "a tag table" : table) + ". Fisher deletes a folded event's tag rows with it, so this is not expected: check the stream before compacting it again.";

    /// <inheritdoc />
    public override string CompactionArchivedBeforeRead => "Nothing was compacted: fi_streams.compacted_version did not move.";

    /// <inheritdoc />
    public override string CompactionStillAt(string through, bool skipping, string planned) =>
        "Nothing was compacted: fi_streams.compacted_version is still " + through + ". " + (skipping ? "Fisher's stream fetch leaves out skipped events on this store, and up to version " + planned + " it found nothing to fold - every event after the last snapshot is a skipped one." : "Fisher's stream fetch found nothing to fold up to version " + planned + ".");

    /// <inheritdoc />
    public override string CompactionWatermarkPast(string through, string planned) =>
        "fi_streams.compacted_version is now " + through + ", past version " + planned + " that this compaction was bounded to, so another compaction of this stream ran at the same time";

    /// <inheritdoc />
    public override string CompactionLeftOut(bool skipping, string left, bool single) =>
        skipping ? left + (single ? " is a skipped event" : " are skipped events") + ", which Fisher's stream fetch leaves out, so " : "Fisher's stream fetch did not return " + left + ", so ";

    /// <inheritdoc />
    public override string FoldsToNothing(string aggregateName, string version) =>
        "The events through version " + version + " fold to no " + aggregateName + ": the stream was deleted by its own aggregate. Fisher leaves such a stream as it is, so there is nothing to compact.";

    /// <inheritdoc />
    public override string NothingToCompact(string aggregateName, string version) =>
        "Nothing to compact: the events through version " + version + " fold to no " + aggregateName + " (the stream was deleted by its own aggregate), and Fisher leaves such a stream as it is.";

    /// <inheritdoc />
    public override string FoldNotChecked(string aggregateName, string version, string reason) =>
        "The studio could not check in advance whether the events through version " + version + " fold to a " + aggregateName + (string.IsNullOrWhiteSpace(reason) ? string.Empty : " (" + reason.TrimEnd().TrimEnd('.') + ")") + ". If they fold to nothing - the stream was deleted by its own aggregate - Fisher leaves the stream as it is and nothing is compacted; the result will say so.";

    /// <inheritdoc />
    public override string LeftAloneOutcome(string aggregateName, string version) =>
        "left as it is: nothing was compacted. Its events through version " + version + " fold to no " + aggregateName + " - the stream was deleted by its own aggregate - and Fisher leaves such a stream alone";

    /// <inheritdoc />
    /// <remarks>Fisher compacts an archived stream, so this is reached only if the kit's rule is a branch the module cannot turn off (O10); the sentence is the kit's refusal in Fisher's words.</remarks>
    public override string CompactionArchivedReason => "This stream is archived, and the studio does not offer to compact an archived stream.";

    /// <inheritdoc />
    public override string CompactionNotRegisteredReason => "This stream's aggregate type is not one this store registers a single-stream projection for, so Fisher has nothing it can fold the stream into here.";

    /// <inheritdoc />
    /// <remarks>Not reached until confirmed for Fisher: the empty-id case is a quirk of another store's stream fetch.</remarks>
    public override string CompactionEmptyStreamIdReason => "This stream's id is the empty GUID (or an empty key), which is not a stream the studio offers to compact.";

    /// <inheritdoc />
    public override string CompactionReads(string version, string name, string compacted) =>
        $"Fisher reads every event of this stream up to version {version}, folds them into {name} with the store's own aggregation, and writes the result as one {compacted} event in place of the last one - same sequence number, same version {version}.";

    /// <inheritdoc />
    public override string CompactionDeletesEarlier(string earlier, string compacted, bool wasCompacted, string compactedVersion) =>
        wasCompacted
            ? $"The {earlier} events before it, by the stream's version, are deleted from fi_events - including the {compacted} an earlier compaction left at version {compactedVersion}."
            : $"The {earlier} events before it, by the stream's version, are deleted from fi_events.";

    /// <inheritdoc />
    public override string CompactionNoArchiver => "No archiver runs: Fisher copies the folded events anywhere only when the caller hands it one, and the studio has none to hand it. They are gone, not moved - take a backup or an export first if they may be needed.";

    /// <inheritdoc />
    public override string CompactionVersionStays(string version, string name) =>
        $"The stream's version stays {version}, and fi_streams.compacted_version becomes {version}. The stored {name} document, if a projection keeps one, is not rewritten.";

    /// <inheritdoc />
    public override string CompactionBoundedAt(string version) =>
        $"Only what this dialog describes is folded: Fisher is told to stop at version {version}, so an event appended after the dialog opened stays as it is, after the snapshot.";

    /// <inheritdoc />
    public override string CompactionOneTenant(string tenant) =>
        $"Only tenant {tenant}'s stream with this id is touched: every statement Fisher runs is narrowed to that tenant.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher's compaction deletes the tag rows of the folded events first (<c>DeleteEventsOperation</c>, read at <c>v2.0.0-rc.4</c>), so the kit's plan takes its tag-rows-fold-with-the-events branch.</remarks>
    public override string CompactionTagTablesRefuse => "This store keeps DCB tags in tag tables. Fisher deletes the tag rows of the folded events before the events themselves, so a tagged stream compacts like any other.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher skips no event.</remarks>
    public override string CompactionSkippedStay(string version) =>
        $"Fisher records no skipped events, so none of the events through version {version} is left out of the fold.";

    // ---- Projections and the async daemon ----

    /// <inheritdoc />
    /// <remarks>Not reached: the module explains no high-water gap on Fisher; the sentence is true if a stray page asks.</remarks>
    public override string ExplainHighWaterTitle => "Fisher numbers its events from the events table's own key, so no open transaction can hold a gap there.";

    /// <inheritdoc />
    public override string StoreOptionsName => "StoreOptions";

    /// <inheritdoc />
    public override string AddProjectionExample => "opts.Projections.Add(...)";

    /// <inheritdoc />
    public override string AddSnapshotExample => "opts.Projections.Snapshot<T>(...)";

    /// <inheritdoc />
    /// <remarks>Not reached: the module explains no high-water gap on Fisher.</remarks>
    public override string RuledOutLabel => "Ruled out, as Fisher rules them out";

    /// <inheritdoc />
    public override string StopDrainUnbounded => "Stopping waits for each agent to finish what it is processing, with no time limit: DaemonSettings.StopAndDrainTimeout is not positive, so a page that never finishes holds the stop with it. Delivery is at-least-once, so a side effect outside Fisher's session can happen twice.";

    /// <inheritdoc />
    public override string StopDrainBounded(string drain) =>
        "Stopping gives each agent up to " + drain + " (DaemonSettings.StopAndDrainTimeout) to finish what it is processing; whatever is still running then is cancelled, and its events are processed again when the shard next starts. Delivery is at-least-once, so a side effect outside Fisher's session can happen twice.";

    /// <inheritdoc />
    public override string CorrectionReachTenant(string tenantId) =>
        $" With tenant {tenantId} selected, Fisher does this in that tenant's file, and it is not limited to that tenant: the high water mark and the progression rows belong to the file, so every tenant stored in it is affected. It is refused unless you may change that database as a whole, or it holds this tenant and no other.";

    /// <inheritdoc />
    public override string CorrectionReachEveryDatabase(string names) =>
        " With no tenant selected, Fisher does this in every database of this store, not only the " + $"one selected{names}. It is refused unless you may change every one of them.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher numbers its events store-wide.</remarks>
    public override string TenantPartitionedMarkAll => " This store numbers its events across every tenant, so there is one mark per database and no tenant has a mark of its own.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher numbers its events store-wide.</remarks>
    public override string TenantPartitionedMark(string tenant) =>
        " This store numbers its events across every tenant, so tenant " + tenant + " has no mark of its own.";

    /// <inheritdoc />
    public override string TenantReachMark(string tenant) =>
        " With tenant " + tenant + " selected, Fisher does this in that tenant's file. It is still refused unless you may change that database as a whole, or it holds this tenant and no other.";

    /// <inheritdoc />
    public override string StorageEnsureNone => " Fisher first ensures the event store's storage, which under this database's AutoCreate (None) creates nothing.";

    /// <inheritdoc />
    public override string StorageEnsureTenant(string mode) =>
        " Fisher first ensures the event store's storage under this database's AutoCreate (" + mode + "): the first time this process asks, that may create the event store's tables, or migrate them to what the store declares, before the mark is written.";

    /// <inheritdoc />
    public override string StorageEnsureEveryDatabase(string mode) =>
        " Fisher first ensures the event store's storage in each database it reaches, under each database's own AutoCreate (this one's is " + mode + "): the first time this process asks, wherever that is not None, it may create the event store's tables, or migrate them to what the store declares, before the mark is written.";

    /// <inheritdoc />
    public override string OrphanHandOver => "These rows are in fi_event_progression, and nothing this store registers advances them: each was written by a projection that has since been renamed, removed or given a new version, or by a subscription that was removed. Whether to remove one is the host's decision: Data Studio removes one only where the host enabled Capabilities.CorrectProgression and the write policy allows this visitor to change this database as a whole, after a confirmation. Fisher's own IEventDatabase.DeleteProjectionProgressByShardNameAsync removes a row by its exact name, registered or not, and also deletes the parked identities and the slice-index rows of the projection version the name belongs to, for every tenant: Data Studio does not offer a row whose projection is registered here at that version. A projection registered again under the same name and version resumes from its row's position rather than replaying from the first event.";

    /// <inheritdoc />
    public override string OrphanCallLead => "From the host's own code, through Fisher - database is this database's FisherDatabase. This is the call the Remove button runs, where CorrectProgression is on:";

    /// <inheritdoc />
    public override string OrphanSqlNote => "It removes one progression row in this database, and with it the parked identities and slice-index rows of the projection version the name belongs to, for every tenant: the documents and tables the projection wrote stay. Fisher's call runs on the file's own connection and leaves a missing table as it is. Run it once the rename or removal has shipped, in the database this page is about. A row the daemon may still read has none here.";

    /// <inheritdoc />
    public override string? OrphanRemovalCall(string name) =>
        JsonLiteralText.IsPrintableText(name)
            ? "await ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync(\""
              + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
              + "\");"
            : null;

    /// <inheritdoc />
    public override string RemoveOrphanMessage(string name, string? databaseAutoCreate, string? lastWritten) =>
        "This removes the row " + name + " from fi_event_progression in this database, and with it the parked identities and slice-index rows of the projection version the name belongs to, for every tenant: the documents and tables the projection wrote stay. Fisher's call runs on the file's own connection and leaves a missing table as it is. " + (lastWritten is { Length: > 0 } written ? "The row was last written " + written + ". " : string.Empty) + "Remove it once the rename or removal has shipped: an instance still running the old deployment may write it again. A projection registered again under this name and version would resume from its position rather than replay from the first event.";

    /// <inheritdoc />
    public override string RemovalAlreadyGone(string name) =>
        "The row " + name + " was already gone when Fisher's call was about to be made, so nothing was removed.";

    /// <inheritdoc />
    /// <remarks>Not reached: Fisher numbers its events store-wide, so no projection has a row per tenant.</remarks>
    public override string TenantRowWithoutPartitioning(string projection) =>
        "One tenant's row of " + projection + ", and Fisher keeps no progression row per tenant: its daemon runs the store-wide agent only.";

    /// <inheritdoc />
    public override string UnclaimedShardName => "Not a shard name Fisher writes, so nothing this store registers claims it.";

    /// <inheritdoc />
    public override string FloorsTableMissing => "the first event, unless its code configures a start floor: this database has no fi_projection_floors, so none is stored";

    /// <inheritdoc />
    public override string FloorNoneNote => "Fisher replays from a start floor when one is stored for the projection - none is - or when its code subscribes from a sequence or a time, which Data Studio cannot see. Then fewer events are replayed, and a document that only events at or below the floor built is deleted and not rebuilt.";

    /// <inheritdoc />
    public override string RebuildingNotJudged => "not judged: being rebuilt, which starts the shard again from the beginning (or from its start floor)";

    /// <inheritdoc />
    /// <remarks>Not reached: the module explains no high-water gap on Fisher.</remarks>
    public override string HighWaterNoReserver => "No open transaction could be holding a gap: the daemon should skip it at its next poll. If it does not, nothing is running it.";

    /// <inheritdoc />
    /// <remarks>Reached on a host whose coordinator is Fisher's own (<c>FisherDaemonHostedService</c>), which the module reports as <c>DaemonCoordination.Explicit</c>: it has no leadership loop.</remarks>
    public override string ExplicitCoordination(string running) =>
        "Fisher's own coordinator, which has no leadership loop. An agent runs once something starts it, nothing restarts one that stops, and Start and Stop act at once. It runs " + running + " now.";

    /// <inheritdoc />
    public override string ForeignCoordination(string running) =>
        "A projection coordinator that is not Fisher's own runs this daemon, and Data Studio cannot tell how it distributes agents between nodes. This node's daemon runs " + running + " now.";

    // ---- Shape checks ----

    /// <inheritdoc />
    public override string ShapeUnknownSubclass(string head, string detail, string typeName) =>
        $"{head} name the subclass `{detail}`, which `{typeName}` no longer registers: Fisher cannot load them.";

    /// <inheritdoc />
    public override string ShapeUnregisteredEventLoaded(string count, string typeName, string? loaded, string clr) =>
        $"{count} `{typeName}` events have no registered type, but `{loaded}` is loaded: Fisher would read these as `{clr}` and register it on first read; register it with `opts.AddEventType<{clr}>()`. Their members are not compared.";

    /// <inheritdoc />
    /// <remarks><paramref name="schema" /> is the store's <c>DatabaseSchemaName</c>: SQLite has the one schema, and Fisher prefixes the table's name instead (<c>fi_events</c>, or <c>&lt;schema&gt;_fi_events</c>).</remarks>
    public override string ShapeEventColumnsMissing(string schema, IReadOnlyList<string> missing) =>
        $"{FisherSqlText.Prefix(schema)}events has no {(missing.Count == 1 ? "column" : "columns")} {string.Join(", ", missing)}, which this store's configuration reads. Apply the pending change from the Schema screen, then check again.";

    /// <inheritdoc />
    public override string ShapeTableMissing => "Fisher has not created this table in this database yet, so there is nothing to check.";

    /// <inheritdoc />
    public override string ShapeNotAnalysed => "SQLite has not analysed this table yet, so only the lowest and highest ids were read.";
}
