using Marten;

namespace DataStudio.Sample.Wolverine.Messaging;

/// <summary>A command: a customer places an order in one tenant. Its handler stores a <see cref="Order" /> and, for some customers, fails.</summary>
/// <param name="OrderId">The order's id.</param>
/// <param name="Customer">Who places it; the demo's traffic decides from the name what the handler does.</param>
/// <param name="Total">Its total.</param>
public sealed record PlaceOrder(Guid OrderId, string Customer, decimal Total);

/// <summary>A command: charge an invoice in the billing store, the host's ancillary Marten store.</summary>
/// <param name="InvoiceId">The invoice's id.</param>
/// <param name="Customer">Who is charged.</param>
/// <param name="Amount">The amount.</param>
public sealed record ChargeInvoice(Guid InvoiceId, string Customer, decimal Amount);

/// <summary>A command sent with a bearer token in its headers, so that the pages that show headers show one masked. Its handler fails with a timeout.</summary>
/// <param name="Url">Where the notification goes.</param>
public sealed record NotifyPartner(string Url);

/// <summary>A command whose handler cannot reach the inventory service: it fails with a transient exception, the error policy requeues it and pauses its queue for thirty minutes, and the messages sent to the paused queue wait in the inbox.</summary>
/// <param name="Sku">The item to synchronize.</param>
public sealed record SyncInventory(string Sku);

/// <summary>A command scheduled for a later time (in minutes or hours): it lives in the inbox as a scheduled message until it is due.</summary>
/// <param name="OrderId">The order the reminder is about.</param>
/// <param name="Customer">Who is reminded.</param>
public sealed record RemindCustomer(Guid OrderId, string Customer);

/// <summary>A message nothing handles, sent to a queue that listens: Wolverine dead-letters it as an unknown message (<c>UnknownMessageBehavior.DeadLetterQueue</c>).</summary>
/// <param name="Text">What it says.</param>
public sealed record UnknownNotice(string Text);

/// <summary>A message for the webhook queue, whose address carries a secret (the Wolverine module shows it masked).</summary>
/// <param name="Event">What happened.</param>
public sealed record WebhookEvent(string Event);

/// <summary>The Marten document <see cref="PlaceOrder" />'s handler stores, in the message's tenant.</summary>
public sealed class Order
{
    /// <summary>The order's id.</summary>
    public Guid Id { get; set; }

    /// <summary>Who placed it.</summary>
    public string Customer { get; set; } = string.Empty;

    /// <summary>Its total.</summary>
    public decimal Total { get; set; }

    /// <summary>When the handler stored it.</summary>
    public DateTimeOffset PlacedAt { get; set; }
}

/// <summary>The Marten document <see cref="ChargeInvoice" />'s handler stores in the billing store.</summary>
public sealed class Invoice
{
    /// <summary>The invoice's id.</summary>
    public Guid Id { get; set; }

    /// <summary>Who was charged.</summary>
    public string Customer { get; set; } = string.Empty;

    /// <summary>The amount.</summary>
    public decimal Amount { get; set; }
}

/// <summary>The marker of the host's second Marten store, which Wolverine integrates with by this type, so that the Wolverine module's store selector lists more than one store.</summary>
public interface IBillingStore : IDocumentStore;

/// <summary>An order's customer was refused by the card processor: the handler's failure with a business meaning.</summary>
/// <param name="message">What happened.</param>
public sealed class PaymentDeclinedException(string message) : Exception(message);

/// <summary>The inventory service did not answer: a transient failure, which a requeue and a pause of the queue answer.</summary>
/// <param name="message">What happened.</param>
public sealed class InventoryUnavailableException(string message) : Exception(message);

/// <summary>An order's item is not in stock.</summary>
/// <param name="message">What happened.</param>
public sealed class StockUnavailableException(string message) : Exception(message);
