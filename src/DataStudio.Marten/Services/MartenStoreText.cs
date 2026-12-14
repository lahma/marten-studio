using System.Globalization;

using DataStudio.Marten.Services.Events;
using DataStudio.Marten.Services.Connection;

namespace DataStudio.Marten.Services;

/// <summary>
/// The Marten module's words for the store kit (<see cref="StoreText" />): the strings the Marten pages and services said before the kit existed, byte for byte.
/// </summary>
/// <remarks>Pinned by <c>WordsTests_DataStudioMartenStore</c>; the Postgres-flavoured <see cref="MartenText" /> is the shared studio's and is not touched.</remarks>
internal sealed class MartenStoreText : StoreText
{
    /// <summary>The Marten module's store words.</summary>
    public static StoreText Instance { get; } = new MartenStoreText();

    private MartenStoreText()
    {
    }

    // ---- The store engine and the names it gives its things ----

    /// <inheritdoc />
    public override string EngineName => "Marten";

    /// <inheritdoc />
    public override string? LinqPathLabel => "Copy Marten LINQ path";

    /// <inheritdoc />
    public override string OwnAggregator => "Marten's own aggregator";

    /// <inheritdoc />
    public override string OwnEventsLabel => "Marten's own events";

    /// <inheritdoc />
    public override string OwnEventsPrefix => "Marten's own ";

    /// <inheritdoc />
    public override string EventsTable => "mt_events";

    /// <inheritdoc />
    public override string StreamsTable => "mt_streams";

    /// <inheritdoc />
    public override string ProgressionTable => "mt_event_progression";

    /// <inheritdoc />
    public override string FloorsTable => "mt_event_projection_floors";

    /// <inheritdoc />
    public override string TagVersionTable => "mt_dcb_tag_version";

    /// <inheritdoc />
    public override string EventsSequence => "mt_events_sequence";

    /// <inheritdoc />
    public override string TagTablePrefix => "mt_event_tag_";

    /// <inheritdoc />
    public override string NaturalKeyTablePrefix => "mt_natural_key_";

    /// <inheritdoc />
    public override string HStoreTagIndexName => "idx_mt_events_tags";

    /// <inheritdoc />
    public override string LastModifiedColumn => "mt_last_modified";

    /// <inheritdoc />
    public override string DeletedColumn => "mt_deleted";

    /// <inheritdoc />
    public override string DotNetTypeColumn => "mt_dotnet_type";

    /// <inheritdoc />
    public override string DocTypeColumn => "mt_doc_type";

    /// <inheritdoc />
    public override string VersionColumn => "mt_version";

    /// <inheritdoc />
    public override string ServerLabel => "PostgreSQL";

    /// <inheritdoc />
    public override string DatabaseIdentityFields => "server, port, name and schema";

    /// <inheritdoc />
    public override string ColumnTypeHeader => "Postgres type";

    /// <inheritdoc />
    public override string RegistrationCall => "AddMarten(...)";

    /// <inheritdoc />
    public override string ScopePolicyOption => "MartenOptions.StoreAuthorizationPolicy";

    /// <inheritdoc />
    public override string ProjectionThresholdsOption => "MartenOptions.ProjectionThresholds";

    /// <inheritdoc />
    public override string RebuildShardTimeoutOption => "MartenOptions.RebuildShardTimeout";

    /// <inheritdoc />
    public override string DaemonModeTitle => "MartenOptions cannot change this: it is the host's AddAsyncDaemon setting";

    /// <inheritdoc />
    public override string NoStoreTitle => "No Marten store to show";

    /// <inheritdoc />
    public override string NoStoreSelected => "Nothing has been selected yet, or this application registered no Marten store you are authorized to see.";

    /// <inheritdoc />
    public override string NoStoreAuthorized => "This application registered no Marten store that you are authorized to see.";

    /// <inheritdoc />
    public override string ConjoinedCall => "MultiTenanted()";

    /// <inheritdoc />
    public override string KnownTenantIdsName => "KnownTenantIds";

    /// <inheritdoc />
    public override string TenantListUnavailableNotice(string knownTenantIdsName) =>
        $"Tenant discovery is off and the host listed no tenants ({knownTenantIdsName}): there is nothing to list.";

    /// <inheritdoc />
    public override string TenantListNothingYetNotice => "No tenant has a row yet in the tables this store keeps per tenant: there is nothing to list.";

    /// <inheritdoc />
    public override string TenantListFailedNotice =>
        "The tenants could not be read from this database, so none is listed and no tenant can be chosen until the read succeeds. The application's log says why (event 9219).";

    /// <inheritdoc />
    public override string ConnectionSectionTitle => MartenConnectionSection.Title;

    /// <inheritdoc />
    public override string DuplicatedFieldCall => "StoreOptions.Schema.For<T>().Duplicate(x => x.Property)";

    // ---- Documents ----

    /// <inheritdoc />
    public override string OptimisticConcurrencyFlagTitle => "Optimistic concurrency: writes check mt_version";

    /// <inheritdoc />
    public override string NeverAnalysedLabel => "Postgres has never analysed this table";

    /// <inheritdoc />
    public override string EstimatedCountLabel => "Estimated from pg_class.reltuples";

    /// <inheritdoc />
    public override string EstimatedCountTitle => "Estimated from pg_class.reltuples (D8)";

    /// <inheritdoc />
    public override string NeverAnalysedEstimateTitle => "Postgres has never analysed this table, so there is no estimate to report. Use the = button beside the collection for an exact count.";

    /// <inheritdoc />
    public override string PickCollectionLead => "Every document type this application registered with Marten is on the left, with the tables the database has that no mapping claims underneath them. Everything the studio shows here it learned from";

    /// <inheritdoc />
    public override string SoftDeletedBanner => "This document is soft-deleted: the row is still in the table, and Marten's own queries do not return it.";

    /// <inheritdoc />
    public override string ProjectionOwnedEditRefusal(string id) =>
        $"This document is written by its projection from the events of stream '{id}'; " +
        "an edit would move its revision past the stream and the daemon would skip the next event. " +
        "Change the events, or rebuild the projection.";

    /// <inheritdoc />
    public override string ProjectionOwnedNote(string id) =>
        $"Written by its projection from the events of stream '{id}': the studio does not edit it.";

    /// <inheritdoc />
    public override string? EditorStorageNote => "jsonb does not keep member order or whitespace.";

    /// <inheritdoc />
    public override string RawJsonNote =>
        "jsonb does not preserve member order or whitespace. This is Postgres's copy, re-indented - not the bytes the application wrote.";

    /// <inheritdoc />
    public override string? ContainmentFilterNote => "jsonb containment, the one filter a GIN index serves";

    /// <inheritdoc />
    public override string SoftDeleteDocumentTail(string table) =>
        $"{table}, Marten's own queries stop returning it, and it can be undeleted.";

    /// <inheritdoc />
    public override string BulkSoftDeleteMessage(string alias) =>
        $"'{alias}' is soft-deleted, so these rows stay in the table and Marten's own queries stop " + "returning them. Each one can be undeleted from its own page.";

    /// <inheritdoc />
    public override string SoftDeletedBadgeTitle => "Soft-deleted: still in the table, hidden from Marten's own queries";

    /// <inheritdoc />
    public override string LiveDocumentsTitle => "Only the live documents - what Marten itself returns";

    /// <inheritdoc />
    public override string TooLargeNotice => "Too large to scan: reading the most recently changed documents ran past the studio's query timeout. Marten declares no index on mt_last_modified, so a collection of any size is sorted in full to answer this - opts.Schema.For<T>().IndexLastModified() on the large ones fixes it.";

    /// <inheritdoc />
    public override string DeserializesIntoMappedType => "Marten will deserialize it into the mapped type, so any property the stored type had and the mapped one does not is dropped on the next write.";

    /// <inheritdoc />
    public override string UpsertFunctionTitle => "Marten writes this collection through this function; the studio never calls it directly";

    /// <inheritdoc />
    public override string NoUpsertFunctionTitle => "Marten 9 generates the write SQL inline and creates no per-document upsert function";

    /// <inheritdoc />
    public override string StoredSizeTitle => "pg_column_size(data) - the on-disk width of the jsonb value, compression included";

    /// <inheritdoc />
    public override string ColumnJsonDisagree => "The column and the JSON disagree. Something wrote this row without going through Marten's upsert function.";

    /// <inheritdoc />
    public override string PreviewHeading => "What Marten's own preview keeps";

    /// <inheritdoc />
    public override string PreviewAgrees => "Marten's own preview of this save keeps exactly what the round trip above keeps.";

    /// <inheritdoc />
    public override string PreviewDisagrees => "Marten's own preview of this save keeps something different from the round trip above.";

    /// <inheritdoc />
    public override string PreviewOnlyStoreKeeps => "Only Marten keeps";

    /// <inheritdoc />
    public override string PreviewRefusedLead => "Marten's own preview refused this edit, as its own save of it would:";

    /// <inheritdoc />
    public override string PreviewUnavailable => "This store does not offer Marten's own preview of a save.";

    // ---- Streams, events and tags ----

    /// <inheritdoc />
    public override string TimeTravelTenantNote => "Folds only the events appended under this tenant, as the timeline shows; Marten's own aggregate folds every event of the stream. Choose All tenants to replay it as Marten does.";

    /// <inheritdoc />
    public override string StepperTenantNote => "Folds only the events appended under this tenant, as the stream's timeline shows; Marten's own aggregate folds every event of the stream. Choose All tenants to step it as Marten folds it.";

    /// <inheritdoc />
    public override string ArchivedStreamNote => "Its events are still here and are still replayable, but Marten's LINQ queries skip them unless a query asks for archived events, and the async daemon does not feed them to projections.";

    /// <inheritdoc />
    /// <remarks>Marten 10 has <c>UnArchiveStream</c>, which clears the archived mark on the stream and on its events and which the application's own code can call; the studio offers no un-archive.</remarks>
    public override string ArchiveNote => "Archiving marks the stream and all of its events archived. It is a write, it is audited, and this studio has no un-archive operation: Marten's UnArchiveStream, called from the application's own code, undoes it.";

    /// <inheritdoc />
    public override string ArchiveMessage(string id) =>
        $"Archiving marks stream {id} and every one of its events as archived. This studio has no un-archive operation, so this cannot be undone from here; Marten's UnArchiveStream, called from the application's own code, undoes it.";

    /// <inheritdoc />
    public override string AggregateStreamArchived => "This stream is archived, and Marten's stream fetch never returns archived events - so replaying it produces nothing whatever the aggregate does. That is Marten's own behaviour, not a limitation of this screen.";

    /// <inheritdoc />
    public override string AggregateVersionPastEnd(string streamVersion, string version) =>
        $"This stream ends at version {streamVersion}, " + $"and version {version} is past it. Marten " + "returns nothing rather than the last state it had.";

    /// <inheritdoc />
    public override string StepperStopsHere => "The stepper stops here. Marten's aggregate of this stream at this version, or any later one, is this failure, so nothing after it is folded. The aggregate before it is shown below.";

    /// <inheritdoc />
    public override string NoAggregateYet => "There is no aggregate yet: Marten's aggregator has produced nothing from the events up to this one.";

    /// <inheritdoc />
    public override string AggregateDeletedHere => "Marten's aggregator answers nothing after this event: the aggregate is deleted here.";

    /// <inheritdoc />
    public override string EventDeletedAggregate => "This event deleted the aggregate: Marten's aggregator answers nothing after it.";

    /// <inheritdoc />
    public override string StepperArchived => "This stream is archived, and Marten's stream read never returns archived events - so there is nothing to step through, whatever the aggregate does.";

    /// <inheritdoc />
    public override string TagStorageHStore => "Kept inline in mt_events.tags, an hstore keyed by each type's table suffix, with one GIN index over the column - so an event's tags come with the event, and tag: is a containment test the index serves.";

    /// <inheritdoc />
    public override string HighWaterTitle => "select last_value from the event store's mt_events_sequence (0 until it has handed one out) - or, on a store with tenant-partitioned events, coalesce(max(seq_id), 0) from mt_events";

    /// <inheritdoc />
    public override string StreamOrderExplanation(bool tracksAppends, string appendMode) =>
        tracksAppends
            ? $"Ordered by mt_streams.timestamp, which this store's {appendMode} append mode updates on every " + "append - so these are the streams that were written to most recently."
            : $"Ordered by mt_streams.timestamp. This store appends in {appendMode} mode, which never updates " + "that column after the stream is created, so these are the newest streams rather than the " + "busiest ones.";

    /// <inheritdoc />
    public override string TagTableNoIndex(string table) =>
        $"No index on {table} leads with value - Marten declares its primary key that way, so this database " + "differs from the store's configuration - and the filter reads the whole tag table.";

    /// <inheritdoc />
    public override string HStoreIndexBacked(string indexName) =>
        $"Index-backed: the GIN index {indexName} on mt_events.tags serves the @> containment the filter uses.";

    /// <inheritdoc />
    public override string HStoreNoIndex => "No GIN index on mt_events.tags: Marten declares idx_mt_events_tags, but this database does not have it (a store that ignores it with IgnoreIndex is expected to build it itself), so the filter reads every event.";

    /// <inheritdoc />
    public override string CrossTenantEstimateNote => "No estimate in this scope: pg_class.reltuples counts every tenant's tags, and this event store is conjoined-tenanted.";

    /// <inheritdoc />
    public override string TagsDeferred(string table, long threshold) =>
        $"Tags are not shown yet: {table} holds more than {threshold.ToString("N0", CultureInfo.InvariantCulture)} rows " + "(MartenOptions.ExactCountThreshold), and a tag table is keyed by value rather than by event, so finding " + "one page's tags reads the whole table. Load them to pay that once, for the events on the page now; events that " + "arrive later are shown without tags until you load again.";

    /// <inheritdoc />
    public override string DeleteEventReason(string eventTypeName) =>
        $"The projection registers {eventTypeName} with DeleteEvent<T>(), which Marten's aggregator can apply to the whole batch " + "of events it folds rather than to that event alone - so from that event on, each step is folded from the stream's " + "first event, as Marten's own aggregate of the stream up to it would be.";

    /// <inheritdoc />
    public override string FoldedFromTheStartReason(string aggregateName, string runtimeName) =>
        $"Marten folds {aggregateName} through {runtimeName}, which is not a projection whose fold the studio has " + "read to be one event at a time - so each step is folded from the stream's first event, as Marten's own " + "aggregate of the stream up to it would be.";

    /// <inheritdoc />
    public override string BatchOverrideReason(string runtimeName, string overridden) =>
        $"{runtimeName} overrides {overridden}, which Marten hands a whole batch of events at once - so each step is folded " + "from the stream's first event, as Marten's own aggregate of the stream up to it would be.";

    // ---- Dead letters and the event flow ----

    /// <inheritdoc />
    public override string DeadLetterNothingLeft => "Every event of this group that this scope can see is skipped already, or no longer in mt_events.";

    /// <inheritdoc />
    public override string DeadLetterNotInEvents => "(not in mt_events)";

    /// <inheritdoc />
    public override string DeadLetterParkingNotice => "This store's async projections park a failing identity where Marten can park it, and pause the projection where it cannot (StoreOptions.Projections.Errors.ApplyErrors and SerializationErrors are both Park, Marten 10's default). Neither parking nor pausing writes a dead letter, so those failures are not listed here. " + DeadLetterDiscardNote + " Parked identities are Marten's own list.";

    /// <inheritdoc />
    public override string DeadLetterParkedLink => "Show the parked identities";

    // ---- Parked identities ----

    /// <inheritdoc />
    public override string ParkedIdentitiesIntro => "Identities an async projection parked after an event failed for them: the projection keeps running without them, and Marten retries a parked identity as the store is configured to. Read from mt_parked_identities in the event store's schema; Data Studio only lists them. To replay or discard one, use the application's own code or, where the application offers the projections command line, projections parked, with --replay or --discard.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNotCreated => "This database's event schema has no mt_parked_identities table yet, so no identity is parked. Marten 10 creates it when it migrates the event store.";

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
    public override string ParkedIdentitiesNotAttributable => "Marten records this database's parked identities without their tenant, so they are listed only under All tenants.";

    /// <inheritdoc />
    public override string ParkedIdentitiesUnsupported => "This store does not park identities.";

    /// <inheritdoc />
    public override string ParkedIdentitiesNone => "No identity is parked here for this projection and shard.";

    /// <inheritdoc />
    public override string ParkedBadgeTitle(string count) => "Parked in mt_parked_identities: " + count + ". The projection runs on without them. Open the list.";

    /// <inheritdoc />
    public override string DeadLettersHidden => "Dead letters are hidden by MartenOptions.IsDocumentTypeVisible.";

    /// <inheritdoc />
    public override string DeadLetterGroupTypeMissing => "not in mt_events";

    /// <inheritdoc />
    public override string SkippingOffMessage => EventSkipping.DisabledMessage;

    /// <inheritdoc />
    public override string NoSkipColumnMessage => EventSkipping.NoColumnMessage;

    // ---- Stream compaction and rewind ----

    /// <inheritdoc />
    public override string RewindTenantNotAddressable(string tenant) =>
        "Tenant " + tenant + "'s agents are named with its id, and with a ':' in it that name does not read back as this " + "tenant's: the daemon would stop the tenant's agents and Marten would then refuse the rewind, leaving them " + "stopped. Data Studio does not rewind subscriptions for this tenant.";

    /// <inheritdoc />
    public override string SubscriptionNotRecognised(string projection, string? tenantId) =>
        "Marten did not recognise the subscription '" + projection + "'" + (string.IsNullOrEmpty(tenantId) ? string.Empty : " for tenant " + tenantId) + ", so nothing was rewound. The daemon stops the agents before it asks Marten, so check the Projections screen: " + "they may need starting again.";

    /// <inheritdoc />
    public override string TaggedStreamRefused(string? table) =>
        "Postgres refused to delete the folded events: they carry DCB tags, and " + (string.IsNullOrEmpty(table) ? "a tag table" : table) + " references each tagged event by a foreign key with no cascade. Nothing was changed - Marten's " + "compaction is one transaction.";

    /// <inheritdoc />
    public override string CompactionArchivedBeforeRead => "Nothing was compacted: the stream was archived before Marten read it, and Marten's stream fetch never returns archived events.";

    /// <inheritdoc />
    public override string CompactionStillAt(string through, bool skipping, string planned) =>
        "Nothing was compacted: mt_streams.compacted_version is still " + through + ". " + (skipping ? "Marten's stream fetch leaves out skipped events on this store, and up to version " + planned + " it found nothing to fold - every event after the last snapshot is a skipped one." : "Marten's stream fetch found nothing to fold up to version " + planned + ".");

    /// <inheritdoc />
    public override string CompactionWatermarkPast(string through, string planned) =>
        "mt_streams.compacted_version is now " + through + ", past version " + planned + " that this compaction was bounded to, so another compaction of this stream ran at the same time";

    /// <inheritdoc />
    public override string CompactionLeftOut(bool skipping, string left, bool single) =>
        skipping ? left + (single ? " is a skipped event" : " are skipped events") + ", which Marten's stream fetch leaves out, so " : "Marten's stream fetch did not return " + left + ", so ";

    /// <inheritdoc />
    public override string FoldsToNothing(string aggregateName, string version) =>
        "The events through version " + version + " fold to no " + aggregateName + ": the stream was deleted by its own " + "aggregate. Marten leaves such a stream as it is, so there is nothing to compact.";

    /// <inheritdoc />
    public override string NothingToCompact(string aggregateName, string version) =>
        "Nothing to compact: the events through version " + version + " fold to no " + aggregateName + " (the stream was deleted by its own aggregate), and Marten leaves such a stream as it is.";

    /// <inheritdoc />
    public override string FoldNotChecked(string aggregateName, string version, string reason) =>
        "The studio could not check in advance whether the events through version " + version + " fold to a " + aggregateName + (string.IsNullOrWhiteSpace(reason) ? string.Empty : " (" + reason.TrimEnd().TrimEnd('.') + ")") + ". If they fold to nothing - the stream was deleted by its own aggregate - Marten leaves the stream as it is and " + "nothing is compacted; the result will say so.";

    /// <inheritdoc />
    public override string LeftAloneOutcome(string aggregateName, string version) =>
        "left as it is: nothing was compacted. Its events through version " + version + " fold to no " + aggregateName + " - the stream was deleted by its own aggregate - and Marten leaves such a stream alone";

    /// <inheritdoc />
    public override string CompactionArchivedReason => "This stream is archived, and Marten's stream fetch never returns archived events, so compacting it would do nothing.";

    /// <inheritdoc />
    public override string CompactionNotRegisteredReason => "This stream's aggregate type is not one this store registers a single-stream projection for, so Marten has nothing it can fold the stream into here.";

    /// <inheritdoc />
    public override string CompactionEmptyStreamIdReason => "This stream's id is the empty GUID (or an empty key). Below Marten 9.51 the stream fetch reads that as no stream filter at all, so compacting it would fold and delete every event in the log; from 9.51 Marten refuses to compact it. Either way it is not offered.";

    /// <inheritdoc />
    public override string CompactionReads(string version, string name, string compacted) =>
        $"Marten reads every event of this stream up to version {version}, folds them into {name} with the store's own aggregation, " + $"and writes the result as one {compacted} event in place of the last one - same sequence number, same version {version}.";

    /// <inheritdoc />
    public override string CompactionDeletesEarlier(string earlier, string compacted, bool wasCompacted, string compactedVersion) =>
        wasCompacted
            ? $"The {earlier} events before it, by the stream's version, are deleted from mt_events - including the {compacted} " + $"an earlier compaction left at version {compactedVersion}."
            : $"The {earlier} events before it, by the stream's version, are deleted from mt_events.";

    /// <inheritdoc />
    public override string CompactionNoArchiver => "No archiver runs: Marten copies the folded events anywhere only when the caller hands it an IEventsArchiver, and the studio has none to hand it. They are gone, not moved - take a backup or an export first if they may be needed.";

    /// <inheritdoc />
    public override string CompactionVersionStays(string version, string name) =>
        $"The stream's version stays {version}, and mt_streams.compacted_version becomes {version}. The stored {name} document, " + "if a projection keeps one, is not rewritten.";

    /// <inheritdoc />
    public override string CompactionBoundedAt(string version) =>
        $"Only what this dialog describes is folded: Marten is told to stop at version {version}, so an event appended after the " + "dialog opened stays as it is, after the snapshot.";

    /// <inheritdoc />
    public override string CompactionOneTenant(string tenant) =>
        $"Only tenant {tenant}'s stream with this id is touched: every statement Marten runs is narrowed to that tenant.";

    /// <inheritdoc />
    public override string CompactionTagTablesRefuse => "This store keeps DCB tags in tag tables, and each tag row references its event by a foreign key with no cascade: if any event before the last carries a tag, Postgres refuses the delete and nothing changes. (From Marten 9.51 the folded events' tag rows are deleted with them.)";

    /// <inheritdoc />
    public override string CompactionSkippedStay(string version) =>
        "Events the daemon was told to skip are not read by Marten's stream fetch, so they are neither folded nor deleted - " + $"they stay in the stream. If the event at version {version} is one of them, the snapshot is written in place of the last " + "event before it that is not, and the stream is compacted through that version instead; the result says which.";

    // ---- Projections and the async daemon ----

    /// <inheritdoc />
    public override string ExplainHighWaterTitle => "Asks the database, once, which open transactions could be holding the mark: Marten's own gap-liveness questions, plus prepared transactions.";

    /// <inheritdoc />
    public override string StoreOptionsName => "StoreOptions";

    /// <inheritdoc />
    public override string AddProjectionExample => "opts.Projections.Add(...)";

    /// <inheritdoc />
    public override string AddSnapshotExample => "opts.Projections.Snapshot<T>(...)";

    /// <inheritdoc />
    public override string RuledOutLabel => "Ruled out, as Marten rules them out";

    /// <inheritdoc />
    public override string StopDrainUnbounded => "Stopping waits for each agent to finish what it is processing, with no time limit: Projections.StopAndDrainTimeout is not positive, and JasperFx then applies no bound, so a page that never finishes holds the stop with it. Delivery is at-least-once, so a side effect outside Marten's session can happen twice.";

    /// <inheritdoc />
    public override string StopDrainBounded(string drain) =>
        "Stopping gives each agent up to " + drain + " (Projections.StopAndDrainTimeout) to finish what it is processing; whatever is still running then is cancelled, " + "and its events are processed again when the shard next starts. Delivery is at-least-once, so a side effect " + "outside Marten's session can happen twice.";

    /// <inheritdoc />
    public override string CorrectionReachTenant(string tenantId) =>
        $" With tenant {tenantId} selected, Marten does this in that tenant's database, and it is " + "not limited to that tenant: the high water mark and the progression rows belong to the " + "database, so every tenant stored in it is affected. It is refused unless you may change " + "that database as a whole, or it holds this tenant and no other.";

    /// <inheritdoc />
    public override string CorrectionReachEveryDatabase(string names) =>
        " With no tenant selected, Marten does this in every database of this store, not only the " + $"one selected{names}. It is refused unless you may change every one of them.";

    /// <inheritdoc />
    public override string TenantPartitionedMarkAll => " This store numbers its events per tenant (UseTenantPartitionedEvents): Marten moves every tenant's own mark, in every database it reaches.";

    /// <inheritdoc />
    public override string TenantPartitionedMark(string tenant) =>
        " This store numbers its events per tenant (UseTenantPartitionedEvents): Marten moves tenant " + tenant + "'s own mark, and no other tenant's.";

    /// <inheritdoc />
    public override string TenantReachMark(string tenant) =>
        " With tenant " + tenant + " selected, Marten does this in that tenant's database and moves only that " + "tenant's own mark. It is still refused unless you may change that database as a whole, or it holds this " + "tenant and no other.";

    /// <inheritdoc />
    public override string StorageEnsureNone => " Marten first ensures the event store's storage, which under this database's AutoCreate (None) creates nothing.";

    /// <inheritdoc />
    public override string StorageEnsureTenant(string mode) =>
        " Marten first ensures the event store's storage under this database's AutoCreate (" + mode + "): the first " + "time this process asks, that may create the event store's tables, or migrate them to what the store " + "declares, before the mark is written.";

    /// <inheritdoc />
    public override string StorageEnsureEveryDatabase(string mode) =>
        " Marten first ensures the event store's storage in each database it reaches, under each database's own " + "AutoCreate (this one's is " + mode + "): the first time this process asks, wherever that is not None, it may " + "create the event store's tables, or migrate them to what the store declares, before the mark is written.";

    /// <inheritdoc />
    public override string OrphanHandOver => "These rows are in mt_event_progression, and nothing this store registers advances them: each was written by a projection that has since been renamed, removed or given a new version, or by a subscription that was removed. Whether to remove one is the host's decision: Data Studio removes one only where the host enabled Capabilities.CorrectProgression and the write policy allows this visitor to change this database as a whole, after a confirmation. Marten's own IEventDatabase.DeleteProjectionProgressByShardNameAsync removes a row by its exact name, registered or not - DeleteProjectionProgressAsync, which looks a projection's name up among the registered ones, refuses one that is not. A projection registered again under the same name and version resumes from its row's position rather than replaying from the first event.";

    /// <inheritdoc />
    public override string OrphanCallLead => "From the host's own code, through Marten - database is this database's IMartenDatabase. This is the call the Remove button runs, where CorrectProgression is on:";

    /// <inheritdoc />
    public override string OrphanSqlNote => "Each removes one progression row in this database and nothing else: the documents and tables the projection wrote stay. Marten's call first ensures the event store's storage, as every write to it does. Run either once the rename or removal has shipped, in the database this page is about. A row the daemon may still read has neither here.";

    /// <inheritdoc />
    public override string? OrphanRemovalCall(string name) =>
        DataStudio.Postgres.Internal.Sql.SqlLiteralText.IsPrintableText(name)
            ? "await ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync(\""
              + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
              + "\");"
            : null;

    /// <inheritdoc />
    public override string RemoveOrphanMessage(string name, string? databaseAutoCreate, string? lastWritten) =>
        "This removes the row " + name + " from mt_event_progression in this database, and nothing else: the documents and tables " + "the projection wrote stay. Marten's call first ensures the event store's storage under the store's AutoCreate" + (databaseAutoCreate is { Length: > 0 } auto ? " (" + auto + " for this database)" : string.Empty) + ", as every write to it does. " + (lastWritten is { Length: > 0 } written ? "The row was last written " + written + " (by the database server's clock). " : string.Empty) + "Remove it once the rename or removal has shipped: an instance still running the old deployment may write it again. " + "A projection registered again under this name and version would resume from its position rather than replay from " + "the first event.";

    /// <inheritdoc />
    public override string RemovalAlreadyGone(string name) =>
        "The row " + name + " was already gone when Marten's call was about to be made, so nothing was removed.";

    /// <inheritdoc />
    public override string TenantRowWithoutPartitioning(string projection) =>
        "One tenant's row of " + projection + ", and this store does not number its events per tenant " + "(Events.UseTenantPartitionedEvents is off): its daemon runs the store-global agent only.";

    /// <inheritdoc />
    public override string UnclaimedShardName => "Not a shard name Marten writes, so nothing this store registers claims it.";

    /// <inheritdoc />
    public override string FloorsTableMissing => "the first event, unless its code configures a start floor: this database has no mt_event_projection_floors, so none is stored";

    /// <inheritdoc />
    public override string FloorNoneNote => "Marten replays from a start floor when one is stored for the projection - none is - or when its code subscribes from a sequence or a time (SubscribeFromSequence, SubscribeFromTime), which Data Studio cannot see. Then fewer events are replayed, and a document that only events at or below the floor built is deleted and not rebuilt.";

    /// <inheritdoc />
    public override string RebuildingNotJudged => "not judged: being rebuilt, which starts the shard again from the beginning (from Marten 9.52, from its start floor)";

    /// <inheritdoc />
    public override string HighWaterNoReserver => "No transaction that Marten would count as a reserver is open: the daemon should skip this gap at its next poll. If it does not, nothing is running it (D02).";

    /// <inheritdoc />
    public override string ExplicitCoordination(string running) =>
        "MartenDaemonModeIsSolo(): a coordinator with no leadership loop. An agent runs once something starts it, " + "nothing restarts one that stops, and Start and Stop act at once. It runs " + running + " now.";

    /// <inheritdoc />
    public override string ForeignCoordination(string running) =>
        "A projection coordinator that is not Marten's own runs this daemon, and Data Studio cannot tell how it " + "distributes agents between nodes. This node's daemon runs " + running + " now.";

    // ---- Shape checks ----

    /// <inheritdoc />
    public override string ShapeUnknownSubclass(string head, string detail, string typeName) =>
        $"{head} name the subclass `{detail}`, which `{typeName}` no longer registers: Marten cannot load them.";

    /// <inheritdoc />
    public override string ShapeUnregisteredEventLoaded(string count, string typeName, string? loaded, string clr) =>
        $"{count} `{typeName}` events have no registered type, but `{loaded}` is loaded: Marten would read these as `{clr}` " + $"and register it on first read; register it with `opts.Events.AddEventType<{clr}>()`. Their members are not compared.";

    /// <inheritdoc />
    public override string ShapeEventColumnsMissing(string schema, IReadOnlyList<string> missing) =>
        $"{schema}.mt_events has no {(missing.Count == 1 ? "column" : "columns")} {string.Join(", ", missing)}, which this store's configuration reads. " + "Apply the pending change from the Schema screen, then check again.";

    /// <inheritdoc />
    public override string ShapeTableMissing => "Marten has not created this table in this database yet, so there is nothing to check.";

    /// <inheritdoc />
    public override string ShapeNotAnalysed => "PostgreSQL has not analysed this table yet, so only the lowest and highest ids were read.";
}
