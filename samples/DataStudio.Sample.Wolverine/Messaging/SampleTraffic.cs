using Wolverine;

namespace DataStudio.Sample.Wolverine.Messaging;

/// <summary>
/// The sample application's own traffic, sent through Wolverine's <see cref="IMessageBus" /> (nothing writes <c>wolverine_*</c> tables by hand): a burst when the host has started, so that every page of the Wolverine module has
/// data within seconds, and then a few messages every few seconds for as long as the host runs. Some of them fail, in several ways and for several tenants; one carries an <c>Authorization</c> header; some are scheduled for the
/// next minutes and hours; one has no handler.
/// </summary>
/// <remarks>The traffic is the host's, not the module's: the Wolverine module reads and replays and sends nothing.</remarks>
internal sealed class SampleTraffic(IServiceScopeFactory scopes, ILogger<SampleTraffic> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(4);

    /// <summary>The customers of a normal order, by tenant.</summary>
    private static readonly string[] Customers = ["Ada Lovelace", "Grace Hopper", "Alan Turing", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth"];

    /// <summary>The customers whose orders fail, in the order the traffic uses them: each name starts with what the handler decides on.</summary>
    private static readonly string[] Failing = ["Declined Dennis", "Backorder Brian", "Blocked Bob", "Declined Dana", "Backorder Bella"];

    /// <summary>The items of the first messages for the queue that pauses itself.</summary>
    private static readonly string[] InventorySkus = ["SKU-1001", "SKU-1002", "SKU-1003"];

    private int sent;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await SendBurstAsync(stoppingToken).ConfigureAwait(false);

            using PeriodicTimer timer = new(Every);

            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await SendTickAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
        catch (Exception exception)
        {
            // A demo's traffic is not worth the host: say so, and leave the pages up.
            logger.LogWarning(exception, "The sample's traffic stopped.");
        }
    }

    private async Task SendBurstAsync(CancellationToken cancellationToken)
    {
        // Failures first, one of each kind for each tenant, so that the dead letter queue is not empty a few seconds in.
        for (int i = 0; i < Failing.Length * 2; i++)
        {
            await SendOrderAsync(Failing[i % Failing.Length], SampleWolverine.TenantIds[i % SampleWolverine.TenantIds.Length], cancellationToken).ConfigureAwait(false);
        }

        for (int i = 0; i < 6; i++)
        {
            await SendOrderAsync(Customers[i % Customers.Length], SampleWolverine.TenantIds[i % SampleWolverine.TenantIds.Length], cancellationToken).ConfigureAwait(false);
        }

        await WithBusAsync(
            async bus =>
            {
                // A command with a bearer token, which fails with a timeout: the page that shows its headers masks the value.
                await bus.PublishAsync(
                    new NotifyPartner("https://partner.example.com/hooks/orders"),
                    new DeliveryOptions { TenantId = "acme" }.WithHeader("Authorization", "Bearer sample-token-not-a-real-secret")).ConfigureAwait(false);

                // Three messages for the queue that pauses itself (see SampleWolverine): the first one pauses it, and the others wait in the inbox.
                foreach (string sku in InventorySkus)
                {
                    await bus.PublishAsync(new SyncInventory(sku), new DeliveryOptions { TenantId = "initech" }).ConfigureAwait(false);
                }

                // The message nothing handles, and one for the queue whose address carries a secret.
                await bus.PublishAsync(new UnknownNotice("Nothing handles this."), new DeliveryOptions { TenantId = "globex" }).ConfigureAwait(false);
                await bus.PublishAsync(new WebhookEvent("order.placed"), new DeliveryOptions { TenantId = "acme" }).ConfigureAwait(false);

                // Scheduled for the next minutes and hours: they wait in the inbox until they are due, and the Scheduled messages page lists them.
                foreach ((TimeSpan delay, string customer, string tenant) in new[]
                {
                    (TimeSpan.FromMinutes(2), "Ada Lovelace", "acme"),
                    (TimeSpan.FromMinutes(7), "Grace Hopper", "globex"),
                    (TimeSpan.FromMinutes(25), "Alan Turing", "initech"),
                    (TimeSpan.FromHours(2), "Edsger Dijkstra", "acme"),
                    (TimeSpan.FromHours(9), "Barbara Liskov", "globex"),
                    (TimeSpan.FromDays(2), "Donald Knuth", "initech"),
                })
                {
                    await bus.ScheduleAsync(new RemindCustomer(Guid.NewGuid(), customer), delay, new DeliveryOptions { TenantId = tenant }).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task SendTickAsync(CancellationToken cancellationToken)
    {
        int number = Interlocked.Increment(ref sent);
        string tenant = SampleWolverine.TenantIds[number % SampleWolverine.TenantIds.Length];

        // Every third order fails, in a way the number decides.
        string customer = number % 3 == 0 ? Failing[number / 3 % Failing.Length] : Customers[number % Customers.Length];
        await SendOrderAsync(customer, tenant, cancellationToken).ConfigureAwait(false);

        // An invoice for the billing store, for every second tick.
        if (number % 2 == 0)
        {
            await WithBusAsync(
                bus => bus.PublishAsync(new ChargeInvoice(Guid.NewGuid(), customer, 20m + (number % 7 * 11m)), new DeliveryOptions { TenantId = tenant }).AsTask(),
                cancellationToken).ConfigureAwait(false);
        }

        // Another message for the paused queue, now and then: it waits in the inbox with the others.
        if (number % 5 == 0)
        {
            await WithBusAsync(bus => bus.PublishAsync(new SyncInventory($"SKU-{2000 + number}"), new DeliveryOptions { TenantId = tenant }).AsTask(), cancellationToken).ConfigureAwait(false);
        }

        // Something nothing handles, now and then.
        if (number % 15 == 0)
        {
            await WithBusAsync(bus => bus.PublishAsync(new UnknownNotice("Still nothing handles this."), new DeliveryOptions { TenantId = tenant }).AsTask(), cancellationToken).ConfigureAwait(false);
        }
    }

    private Task SendOrderAsync(string customer, string tenant, CancellationToken cancellationToken) =>
        WithBusAsync(
            bus => bus.PublishAsync(new PlaceOrder(Guid.NewGuid(), customer, 10m + (Math.Abs(customer.GetHashCode(StringComparison.Ordinal)) % 90)), new DeliveryOptions { TenantId = tenant }).AsTask(),
            cancellationToken);

    /// <summary>A scope, and so a bus, for each send: Wolverine gives every message a bus sends the bus's one correlation id, and these are unrelated flows.</summary>
    private async Task WithBusAsync(Func<IMessageBus, Task> send, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using IServiceScope scope = scopes.CreateScope();
        await send(scope.ServiceProvider.GetRequiredService<IMessageBus>()).ConfigureAwait(false);
    }
}
