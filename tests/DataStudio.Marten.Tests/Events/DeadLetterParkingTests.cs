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

    [Fact]
    public void The_sentence_names_the_setting_and_where_the_failures_are()
    {
        MartenStoreText.Instance.DeadLetterParkingNotice.Should().Contain("Projections.Errors.ApplyErrors").And.Contain("SerializationErrors").And.Contain("parked identities");
    }
}
