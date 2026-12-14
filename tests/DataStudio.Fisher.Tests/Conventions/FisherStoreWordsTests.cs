using DataStudio.Fisher.Services;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Settings;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// The Fisher module's words for the store kit (<see cref="FisherStoreText" />), pinned in a baseline of their own (D49), and the rule that no sentence names another module's product, a Postgres
/// object or a Marten option. The kit's own member list is pinned by the Marten suite (<c>WordsTests_DataStudioJasperFx</c>); a member the kit gains fails <see cref="FisherStoreText" />'s compile.
/// </summary>
public class FisherStoreWordsTests
{
    private static readonly string[] OtherProducts = ["Postgres", "PostgreSQL", "Npgsql", "Marten", "Kafka", "Wolverine", "JasperFx", "Weasel"];

    /// <summary>What only another engine has: its tables' prefix, its catalog, its column types, its index kinds and its settings.</summary>
    private static readonly string[] OtherEnginesThings = ["mt_", "pg_", "hstore", "jsonb", "UseTenantPartitionedEvents", "IEventsArchiver", "IMartenDatabase"];

    /// <summary>
    /// The members no Fisher page reaches (Fisher keeps tags in tables only, numbers its events store-wide, skips no event and has no stored functions, and the module offers no rewind, hides no
    /// document type and sets no lag thresholds, and every store it serves parks, so none answers that it does not): each is still said, with a neutral and true sentence, because the member is abstract.
    /// </summary>
    private static readonly string[] NotReached =
    [
        nameof(StoreText.HStoreTagIndexName), nameof(StoreText.KnownTenantIdsName), nameof(StoreText.ProjectionThresholdsOption), nameof(StoreText.UpsertFunctionTitle),
        nameof(StoreText.ColumnJsonDisagree), nameof(StoreText.TagStorageHStore), nameof(StoreText.HStoreIndexBacked), nameof(StoreText.HStoreNoIndex), nameof(StoreText.DeadLettersHidden),
        nameof(StoreText.SkippingOffMessage), nameof(StoreText.CompactionSkippedStay), nameof(StoreText.TenantPartitionedMarkAll), nameof(StoreText.TenantPartitionedMark),
        nameof(StoreText.TenantRowWithoutPartitioning), nameof(StoreText.ExplainHighWaterTitle), nameof(StoreText.RuledOutLabel), nameof(StoreText.HighWaterNoReserver),
        nameof(StoreText.CompactionEmptyStreamIdReason),
        nameof(StoreText.ParkedIdentitiesUnsupported),
    ];

    /// <summary>One call of every method of <see cref="StoreText" />, and every arm of each one's branches, so that every sentence is a line of the baseline.</summary>
    private static Dictionary<string, object?[][]> Samples() => new(StringComparer.Ordinal)
    {
        ["ProjectionOwnedEditRefusal"] = [["<id>"]],
        ["ProjectionOwnedNote"] = [["<id>"]],
        ["SoftDeleteDocumentTail"] = [["<table>"]],
        ["TenantListUnavailableNotice"] = [["<knownTenantIdsName>"]],
        ["BulkSoftDeleteMessage"] = [["<alias>"]],
        ["ArchiveMessage"] = [["<id>"]],
        ["AggregateVersionPastEnd"] = [["<streamVersion>", "<version>"]],
        ["StreamOrderExplanation"] = [[true, "<appendMode>"], [false, "<appendMode>"]],
        ["TagTableNoIndex"] = [["<table>"]],
        ["HStoreIndexBacked"] = [["<indexName>"]],
        ["TagsDeferred"] = [["<table>", 1234567L]],
        ["DeleteEventReason"] = [["<eventTypeName>"]],
        ["FoldedFromTheStartReason"] = [["<aggregateName>", "<runtimeName>"]],
        ["BatchOverrideReason"] = [["<runtimeName>", "<overridden>"]],
        ["RewindTenantNotAddressable"] = [["<tenant>"]],
        ["SubscriptionNotRecognised"] = [["<projection>", null], ["<projection>", "<tenantId>"]],
        ["TaggedStreamRefused"] = [[null], ["<table>"]],
        ["CompactionStillAt"] = [["<through>", false, "<planned>"], ["<through>", true, "<planned>"]],
        ["CompactionWatermarkPast"] = [["<through>", "<planned>"]],
        ["CompactionLeftOut"] = [[false, "<left>", false], [false, "<left>", true], [true, "<left>", false], [true, "<left>", true]],
        ["FoldsToNothing"] = [["<aggregateName>", "<version>"]],
        ["NothingToCompact"] = [["<aggregateName>", "<version>"]],
        ["FoldNotChecked"] = [["<aggregateName>", "<version>", ""], ["<aggregateName>", "<version>", "<reason>."]],
        ["LeftAloneOutcome"] = [["<aggregateName>", "<version>"]],
        ["CompactionReads"] = [["<version>", "<name>", "<compacted>"]],
        ["CompactionDeletesEarlier"] = [["<earlier>", "<compacted>", false, "<compactedVersion>"], ["<earlier>", "<compacted>", true, "<compactedVersion>"]],
        ["CompactionVersionStays"] = [["<version>", "<name>"]],
        ["CompactionBoundedAt"] = [["<version>"]],
        ["CompactionOneTenant"] = [["<tenant>"]],
        ["CompactionSkippedStay"] = [["<version>"]],
        ["StopDrainBounded"] = [["<drain>"]],
        ["ParkedBadgeTitle"] = [["<count>"]],
        ["ParkedIdentitiesReadFailed"] = [["<detail>"]],
        ["ParkedRowsRange"] = [["<first>", "<last>"]],
        ["ParkedIdentitiesPastEnd"] = [[501L, 1L], [501L, 120L], [2_147_483_648L, 1_234_567L]],
        ["ParkedIdentitiesUnknownProjection"] = [["<projection>"]],
        ["DeadLetterParkingNoticeFor"] =
        [
            [FailureHandling.Park, FailureHandling.Park],
            [FailureHandling.Skip, FailureHandling.Park],
            [FailureHandling.Park, FailureHandling.Skip],
            [FailureHandling.Pause, FailureHandling.Park],
            [FailureHandling.Park, FailureHandling.Pause],
        ],
        ["CorrectionReachTenant"] = [["<tenantId>"]],
        ["CorrectionReachEveryDatabase"] = [[""], [": <a>, <b>"]],
        ["TenantPartitionedMark"] = [["<tenant>"]],
        ["TenantReachMark"] = [["<tenant>"]],
        ["StorageEnsureTenant"] = [["<mode>"]],
        ["StorageEnsureEveryDatabase"] = [["<mode>"]],
        ["OrphanRemovalCall"] = [["<name>"], ["a\"b\\c"]],
        ["RemoveOrphanMessage"] = [["<name>", null, null], ["<name>", "<databaseAutoCreate>", "<lastWritten>"]],
        ["RemovalAlreadyGone"] = [["<name>"]],
        ["TenantRowWithoutPartitioning"] = [["<projection>"]],
        ["ExplicitCoordination"] = [["<running>"]],
        ["ForeignCoordination"] = [["<running>"]],
        ["ShapeUnknownSubclass"] = [["<head>", "<detail>", "<typeName>"]],
        ["ShapeUnregisteredEventLoaded"] = [["<count>", "<typeName>", "<loaded>", "<clr>"]],
        ["ShapeEventColumnsMissing"] = [["<schema>", new[] { "<column>" }], ["<schema>", new[] { "<column 1>", "<column 2>" }]],
    };

    [Fact]
    public Task The_Fisher_modules_store_words_are_pinned() =>
        Verify(WordsSnapshot.OfInstance(FisherStoreText.Instance, Samples()), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioFisherStore");

    /// <summary>
    /// Discarding a parked identity dead-letters each event that still fails: JasperFx's identity rebuild, which Fisher 2.0.0 runs through <c>DiscardParkedIdentityAsync</c>, so Fisher's sentences say
    /// it, in the both-Park sentence and in the mixed ones, and a Park that cannot park says it pauses.
    /// </summary>
    [Fact]
    public void The_parking_notice_says_that_discarding_writes_a_dead_letter_and_that_a_park_that_cannot_pauses()
    {
        StoreText text = FisherStoreText.Instance;

        text.DeadLetterParkingNoticeFor(FailureHandling.Park, FailureHandling.Park).Should().Contain(text.DeadLetterDiscardNote).And.Contain("fi_parked_identities");
        text.DeadLetterParkingNoticeFor(FailureHandling.Skip, FailureHandling.Park).Should().Contain(text.DeadLetterDiscardNote)
            .And.Contain("parks the identity (or pauses the projection where it cannot) and writes no dead letter");
        text.DeadLetterDiscardNote.Should().Be("Discarding a parked identity writes a dead letter for each of its events that still fails.");
    }

    [Fact]
    public void Every_member_is_said_and_none_is_empty()
    {
        string snapshot = WordsSnapshot.OfInstance(FisherStoreText.Instance, Samples());

        snapshot.Should().Contain("[EngineName]\nFisher\n").And.Contain("[EventsTable]\nfi_events\n").And.Contain("[VersionColumn]\nguid_version\n");
        snapshot.Should().NotContain("[Not snapshotted");
        snapshot.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Should().OnlyContain(static x => x.Contains('\n') && x.Substring(x.IndexOf('\n') + 1).Length > 0);
    }

    [Fact]
    public void No_sentence_names_another_modules_product_or_another_engines_object()
    {
        string snapshot = WordsSnapshot.OfInstance(FisherStoreText.Instance, Samples());

        foreach (string product in OtherProducts)
        {
            snapshot.Should().NotContainEquivalentOf(product, "the Fisher module's words are its own (D49)");
        }

        foreach (string thing in OtherEnginesThings)
        {
            snapshot.Should().NotContain(thing, "a Fisher host has no such object");
        }
    }

    [Fact]
    public void The_unreached_members_name_members_the_kit_has_and_say_something_true_of_a_Fisher_store()
    {
        typeof(StoreText).GetMembers().Select(static x => x.Name).Should().Contain(NotReached.Select(static x => x));

        StoreText text = FisherStoreText.Instance;
        text.HStoreTagIndexName.Should().StartWith("fi_event_tag_");
        text.TagStorageHStore.Should().Contain("tag tables").And.NotContain("hstore");
        text.NoSkipColumnMessage.Should().Contain("fi_events");
        text.TenantPartitionedMarkAll.Should().Contain("across every tenant");
    }

    /// <summary>
    /// The sentences a page of the served kit says in Fisher's words: the explicit coordinator is the one a Fisher host's own coordinator reports, and the refusal of a projection's document is the one
    /// the service says (P402-7), so the page and the service never differ.
    /// </summary>
    [Fact]
    public void The_explicit_coordination_is_Fishers_own_and_the_projection_owned_refusal_is_the_one_the_service_says()
    {
        StoreText text = FisherStoreText.Instance;

        text.ExplicitCoordination("3 shards").Should().StartWith("Fisher's own coordinator, which has no leadership loop.").And.EndWith("It runs 3 shards now.");
        text.ProjectionOwnedEditRefusal("abc").Should().Be(FisherWords.WriteProjectionOwned("abc"))
            .And.Contain("The document 'abc' is written by a projection from the events it reads").And.Contain("moved off it").And.NotContain("stream 'abc'", "a multi-stream projection's document is no stream's").And.NotContain("skip the next event");
        ProjectionOwnedDocuments.EditRefusal(text, "a\r\nb").Should().NotContain("\r").And.NotContain("\n");
    }

    /// <summary>The names every page prints are the default-schema names, and the options the sentences name are Fisher's own, all confirmed at <c>v2.0.0-rc.4</c> (MAP-P402 section 8, item 9).</summary>
    [Fact]
    public void The_tables_and_the_options_are_the_ones_Fisher_declares()
    {
        StoreText text = FisherStoreText.Instance;

        (string[] tables, string[] prefixes) = (
            [text.EventsTable, text.StreamsTable, text.ProgressionTable, text.FloorsTable, text.TagVersionTable],
            [text.TagTablePrefix, text.NaturalKeyTablePrefix]);

        tables.Should().OnlyContain(static x => x.StartsWith("fi_", StringComparison.Ordinal));
        prefixes.Should().Equal("fi_event_tag_", "fi_natural_key_");
        text.EventsSequence.Should().Be("fi_events.seq_id", "SQLite has no sequence object: event numbers are the events table's own key");
        text.ConjoinedCall.Should().Be("MultiTenanted()");
        text.TooLargeNotice.Should().Contain("IndexLastModified()");
        text.ShapeUnregisteredEventLoaded("1", "t", "l", "C").Should().Contain("opts.AddEventType<C>()");
        text.RegistrationCall.Should().Be("AddFisher(...)");
        text.RebuildShardTimeoutOption.Should().Be("FisherOptions.RebuildShardTimeout");
        text.ScopePolicyOption.Should().Be("FisherOptions.StoreAuthorizationPolicy");
        text.ServerLabel.Should().Be("SQLite");
    }
}
