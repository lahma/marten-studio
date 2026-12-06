using JasperFx.Events.Daemon;

using Marten;

using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Events;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// Where a failing event goes, read off <c>StoreOptions</c> alone (#103): Marten 10's default parks the failing identity (no dead letter), and a host
/// that put <c>Skip</c> back (or <c>RestoreV9Defaults()</c>) gets its dead letters.
/// </summary>
public class DeadLetterParkingTests
{
    private const string Unreachable = "Host=dead-letter-parking.invalid;Database=none;Username=none;Password=none";

    [Fact]
    public void Marten_10s_defaults_park()
    {
        using DocumentStore store = DocumentStore.For(static options => options.Connection(Unreachable));

        DeadLetterParking.Parks(store.Options).Should().BeTrue();
    }

    [Fact]
    public void Restoring_Marten_9s_defaults_skips_and_so_records_dead_letters()
    {
        using DocumentStore store = DocumentStore.For(static options =>
        {
            options.Connection(Unreachable);
            options.RestoreV9Defaults();
        });

        DeadLetterParking.Parks(store.Options).Should().BeFalse();
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void Either_kind_parked_is_enough_to_say_so(bool applyParks, bool serializationParks, bool expected)
    {
        using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(Unreachable);
            options.Projections.Errors.ApplyErrors = applyParks ? ProjectionErrorAction.Park : ProjectionErrorAction.Skip;
            options.Projections.Errors.SerializationErrors = serializationParks ? ProjectionErrorAction.Park : ProjectionErrorAction.Skip;
        });

        DeadLetterParking.Parks(store.Options).Should().Be(expected);
    }

    [Theory]
    [InlineData(ProjectionErrorAction.Park, "Park")]
    [InlineData(ProjectionErrorAction.Pause, "Pause")]
    [InlineData(ProjectionErrorAction.Skip, "Skip")]
    public void Each_kind_of_failure_is_read_from_its_own_option(ProjectionErrorAction action, string expectedName)
    {
        FailureHandling expected = Enum.Parse<FailureHandling>(expectedName);
        using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(Unreachable);
            options.Projections.Errors.ApplyErrors = action;
            options.Projections.Errors.SerializationErrors = ProjectionErrorAction.Skip;
        });

        DeadLetterParking.ApplyHandling(store.Options).Should().Be(expected);
        DeadLetterParking.SerializationHandling(store.Options).Should().Be(FailureHandling.Skip);
    }

    /// <summary>
    /// UI-610 defect 4: both samples skip apply errors and park serialization errors, so the store writes a dead letter for an apply failure while the notice shows for the serialization option that still
    /// parks. The notice is written from what each kind does, and never says "neither case writes a dead letter" for a store that writes one.
    /// </summary>
    [Theory]
    [InlineData("Skip", "Park", "a failing apply is skipped and recorded as a dead letter, which is listed here", "an event that cannot be deserialized parks the identity (or pauses the projection where it cannot) and writes no dead letter")]
    [InlineData("Park", "Skip", "a failing apply parks the identity (or pauses the projection where it cannot) and writes no dead letter", "an event that cannot be deserialized is skipped and recorded as a dead letter, which is listed here")]
    [InlineData("Pause", "Park", "a failing apply pauses the projection and writes no dead letter", "an event that cannot be deserialized parks the identity (or pauses the projection where it cannot) and writes no dead letter")]
    public void The_notice_says_what_each_kind_of_failure_does_on_this_store(string apply, string serialization, string applyClause, string serializationClause)
    {
        string notice = MartenStoreText.Instance.DeadLetterParkingNoticeFor(Enum.Parse<FailureHandling>(apply), Enum.Parse<FailureHandling>(serialization));

        notice.Should().Contain(applyClause).And.Contain(serializationClause).And.Contain("Marten's own list")
            .And.Contain("Discarding a parked identity writes a dead letter for each of its events that still fails.", "the one place a dead letter does come out of parking");
        notice.Should().NotContain("Neither", "a store that skips one kind writes a dead letter for it");
    }

    [Fact]
    public void Where_both_park_it_is_the_one_sentence_the_module_words()
    {
        MartenStoreText.Instance.DeadLetterParkingNoticeFor(FailureHandling.Park, FailureHandling.Park).Should().Be(MartenStoreText.Instance.DeadLetterParkingNotice);
        MartenStoreText.Instance.DeadLetterParkingNotice.Should().Contain("both Park").And.Contain(MartenStoreText.Instance.DeadLetterDiscardNote);
    }

    [Fact]
    public void The_sentence_names_the_setting_and_where_the_failures_are()
    {
        MartenStoreText.Instance.DeadLetterParkingNotice.Should().Contain("Projections.Errors.ApplyErrors").And.Contain("SerializationErrors").And.Contain("Parked identities are Marten's own list");
    }
}
