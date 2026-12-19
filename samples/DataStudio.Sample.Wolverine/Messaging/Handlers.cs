using Marten;

using Wolverine;

namespace DataStudio.Sample.Wolverine.Messaging;

/// <summary>
/// The sample's Wolverine handlers (application code: the Wolverine module and the Marten module only ever read what they write). A customer's name decides what <see cref="PlaceOrderHandler" /> does, so that
/// the dead letters carry several exception types and tenants without a random number: <c>Declined*</c> is refused by the card processor, <c>Backorder*</c> has no stock, <c>Blocked*</c> is a customer the handler refuses
/// with an <see cref="InvalidOperationException" />.
/// </summary>
public static class PlaceOrderHandler
{
    /// <summary>Stores the order in the message's tenant, or fails.</summary>
    /// <param name="command">The command.</param>
    /// <param name="envelope">Its envelope: the tenant travels in it.</param>
    /// <param name="store">The host's main Marten store.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public static async Task Handle(PlaceOrder command, Envelope envelope, IDocumentStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(store);

        if (command.Customer.StartsWith("Declined", StringComparison.Ordinal))
        {
            throw new PaymentDeclinedException($"The card of {command.Customer} was declined for order {command.OrderId:D} ({command.Total:0.00}).");
        }

        if (command.Customer.StartsWith("Backorder", StringComparison.Ordinal))
        {
            throw new StockUnavailableException($"Order {command.OrderId:D} for {command.Customer} contains an item that is out of stock.");
        }

        if (command.Customer.StartsWith("Blocked", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{command.Customer} is on the block list and cannot place orders.");
        }

        string tenantId = envelope.TenantId ?? throw new InvalidOperationException($"The order {command.OrderId:D} carries no tenant id.");

        await using IDocumentSession session = store.LightweightSession(tenantId);
        session.Store(new Order { Id = command.OrderId, Customer = command.Customer, Total = command.Total, PlacedAt = DateTimeOffset.UtcNow });
        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Charges an invoice in the billing store, the host's ancillary Marten store.</summary>
public static class ChargeInvoiceHandler
{
    /// <summary>Stores the invoice in the message's tenant.</summary>
    /// <param name="command">The command.</param>
    /// <param name="envelope">Its envelope.</param>
    /// <param name="billing">The billing store.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public static async Task Handle(ChargeInvoice command, Envelope envelope, IBillingStore billing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(billing);

        string tenantId = envelope.TenantId ?? throw new InvalidOperationException($"The invoice {command.InvoiceId:D} carries no tenant id.");

        await using IDocumentSession session = billing.LightweightSession(tenantId);
        session.Store(new Invoice { Id = command.InvoiceId, Customer = command.Customer, Amount = command.Amount });
        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Fails every time with a timeout: the partner's endpoint never answers in this demo.</summary>
public static class NotifyPartnerHandler
{
    /// <summary>Always throws.</summary>
    /// <param name="command">The command.</param>
    public static void Handle(NotifyPartner command)
    {
        ArgumentNullException.ThrowIfNull(command);

        throw new TimeoutException($"The partner at {command.Url} did not answer within 30 seconds.");
    }
}

/// <summary>Always fails with a transient exception: the inventory service is down in this demo.</summary>
public static class SyncInventoryHandler
{
    /// <summary>Always throws.</summary>
    /// <param name="command">The command.</param>
    public static void Handle(SyncInventory command)
    {
        ArgumentNullException.ThrowIfNull(command);

        throw new InventoryUnavailableException($"The inventory service did not answer for {command.Sku}.");
    }
}

/// <summary>Handles the scheduled reminder: it only logs.</summary>
public static class RemindCustomerHandler
{
    /// <summary>Logs the reminder.</summary>
    /// <param name="command">The command.</param>
    /// <param name="logger">The logger.</param>
    public static void Handle(RemindCustomer command, ILogger<RemindCustomer> logger)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(logger);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Reminded {Customer} about order {OrderId}.", command.Customer, command.OrderId);
        }
    }
}

/// <summary>Handles the webhook event: a no-op that succeeds, so that the webhook queue's address is on the handlers page and nothing else.</summary>
public static class WebhookHandler
{
    /// <summary>Does nothing.</summary>
    /// <param name="command">The event.</param>
    public static void Handle(WebhookEvent command) => ArgumentNullException.ThrowIfNull(command);
}
