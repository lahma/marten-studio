using DataStudio.Marten.Services;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The store kit's words, pinned twice (3.0, P301-F1): the kit's own member list and method shapes with a fixed instance that says only each member's name, and the Marten module's
/// <see cref="MartenStoreText" /> - the exact strings its pages and services said before the kit existed, which the move from the Marten module changed nothing of.
/// </summary>
/// <remarks>
/// Two new baselines, <c>WordsTests_DataStudioJasperFx</c> and <c>WordsTests_DataStudioMartenStore</c>; <c>WordsTests_DataStudioMarten</c>, which pins the shared studio's <c>MartenText</c>, is not touched.
/// A member the kit gains fails the fixed instance's compile until it is said there, and the sample table below until it is called.
/// </remarks>
public class StoreWordsTests
{
    /// <summary>One call of every method of <see cref="StoreText" />, and every arm of each one's branches, so that every sentence is a line of the baselines.</summary>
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
    public Task The_store_kits_words_are_pinned() =>
        Verify(WordsSnapshot.OfInstance(new FixedStoreText(), Samples()), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioJasperFx");

    [Fact]
    public Task The_Marten_modules_store_words_are_pinned() =>
        Verify(WordsSnapshot.OfInstance(MartenStoreText.Instance, Samples()), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioMartenStore");

    /// <summary>Every member of the kit's words has a value in the module's, and none is empty: a sentence a module forgot would be a blank on a page.</summary>
    [Fact]
    public void Every_member_the_Marten_module_says_is_said()
    {
        string snapshot = WordsSnapshot.OfInstance(MartenStoreText.Instance, Samples());

        snapshot.Should().Contain("[EngineName]\nMarten\n").And.Contain("[EventsTable]\nmt_events\n");
        snapshot.Should().NotContain("[Not snapshotted");
        snapshot.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Should().OnlyContain(static x => x.Contains('\n') && x.Substring(x.IndexOf('\n') + 1).Length > 0);
    }

    /// <summary>The kit's words never fall back to the shared studio's: <c>StoreText</c> is a class of its own, not a <c>StudioText</c> (which the kit cannot reference).</summary>
    [Fact]
    public void The_kit_words_are_not_a_StudioText()
    {
        typeof(StoreText).BaseType.Should().Be<object>();
        typeof(MartenStoreText).BaseType.Should().Be<StoreText>();
    }
}
