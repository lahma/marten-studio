using JasperFx.Events.Aggregation;

namespace DataStudio.Sample.Fisher.Domain.Events;

/// <summary>A booking's reference: the natural key a booking stream is addressed by, instead of its Guid.</summary>
public readonly record struct BookingReference(string Value);

/// <summary>A booking was made; the first event of every demo booking stream.</summary>
public sealed record BookingMade(BookingReference Number, decimal Amount);

/// <summary>A payment was received for a booking.</summary>
public sealed record BookingPaid(decimal Amount);

/// <summary>
/// A booking: a snapshot of its stream, owned by an inline projection, that carries a natural key - the table of keys Fisher keeps beside the events (<c>fi_natural_key_&lt;alias&gt;</c>), which the
/// Storage page shows next to the streams table.
/// </summary>
public sealed partial class Booking
{
    /// <summary>The stream id.</summary>
    public Guid Id { get; set; }

    /// <summary>The key a booking is fetched by.</summary>
    [NaturalKey]
    public BookingReference Number { get; set; }

    /// <summary>What is still owed.</summary>
    public decimal Balance { get; set; }

    /// <summary>Starts the aggregate and sets its natural key.</summary>
    [NaturalKeySource]
    public static Booking Create(BookingMade made) => new() { Number = made.Number, Balance = made.Amount };

    /// <summary>A payment lowers the balance.</summary>
    public void Apply(BookingPaid paid) => Balance -= paid.Amount;
}
