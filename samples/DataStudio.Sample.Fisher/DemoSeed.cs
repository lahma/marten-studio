using System.Globalization;

using Fisher;

using JasperFx.Events;

using DataStudio.Sample.Fisher.Domain;
using DataStudio.Sample.Fisher.Domain.Documents;
using DataStudio.Sample.Fisher.Domain.Events;

namespace DataStudio.Sample.Fisher;

/// <summary>
/// Writes the demo data into the two stores of the throwaway folder, through Fisher: sessions, <c>StartStream</c>, <c>Append</c> and the schema Fisher applies itself - never raw SQL.
/// Deterministic: no clock and no random, so every start writes the same rows. The poison event of <see cref="ItemAdded.PoisonSku" /> is appended too, and the async daemon the host
/// runs turns it into the dead letter the studio's projection pages have to show.
/// </summary>
internal static class DemoSeed
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Writes both stores. Call it before the host starts, so that the daemon finds the events when it does.</summary>
    public static async Task WriteAsync(IDocumentStore primary, IAuditStore audit, CancellationToken cancellationToken = default)
    {
        // The primary store is one file: Fisher builds all of its tables in one apply. The secondary store has a file for each tenant that is written to, built on the first write
        // (its AutoCreate allows it), so the tenant its directory names and nothing writes to never gets a file.
        await primary.ApplyAllConfiguredChangesToDatabaseAsync(cancellationToken);

        foreach (string tenant in SampleStore.TenantIds)
        {
            await WriteTenantAsync(primary, tenant, cancellationToken);
        }

        await WriteSharedAsync(primary, cancellationToken);
        await WriteAuditAsync(audit, cancellationToken);
    }

    /// <summary>The single-tenanted documents: they belong to no tenant and are written once.</summary>
    private static async Task WriteSharedAsync(IDocumentStore store, CancellationToken cancellationToken)
    {
        await using IDocumentSession session = store.LightweightSession();
        session.LastModifiedBy = "seed";

        string[] categories = ["tools", "toys", "books", "garden"];

        for (int i = 1; i <= 24; i++)
        {
            session.Store(new Product
            {
                Id = "SKU-" + i.ToString("000", CultureInfo.InvariantCulture),
                Name = categories[i % categories.Length] + " item number " + i.ToString(CultureInfo.InvariantCulture) + " with a searchable name",
                Category = categories[i % categories.Length],
                Price = 4.5m + i,
                Discontinued = i % 11 == 0,
            });
        }

        string[] makes = ["Volvo", "Saab", "Scania", "Renault"];

        for (int i = 0; i < 8; i++)
        {
            if (i % 2 == 0)
            {
                session.Store(new Car { Id = DeterministicId(1, i), Make = makes[i % 4], Model = "C" + i, Year = 2015 + i, Doors = 3 + i % 3, IsConvertible = i % 4 == 0 });
            }
            else
            {
                session.Store(new Truck { Id = DeterministicId(2, i), Make = makes[i % 4], Model = "T" + i, Year = 2010 + i, PayloadTonnes = 3.5m + i, Axles = 2 + i % 3 });
            }
        }

        // A document too big to be listed with its JSON: more than the studio inlines by default.
        session.Store(new MediaAsset
        {
            Id = DeterministicId(3, 1),
            FileName = "banner.png",
            ByteCount = 600_000,
            Base64 = new string('A', 800_000),
        });

        await session.SaveChangesAsync(cancellationToken);
    }

    private static async Task WriteTenantAsync(IDocumentStore store, string tenant, CancellationToken cancellationToken)
    {
        int tenantNumber = Array.IndexOf([.. SampleStore.TenantIds], tenant) + 1;

        // The customers are single-tenanted documents, written in the first tenant's pass and referenced by every tenant's orders and invoices.
        Guid[] customers = Enumerable.Range(0, 12).Select(i => DeterministicId(10, i)).ToArray();

        if (tenantNumber == 1)
        {
            await using IDocumentSession customerSession = store.LightweightSession(tenant);

            for (int i = 0; i < customers.Length; i++)
            {
                customerSession.Store(new Customer
                {
                    Id = customers[i],
                    Name = "Customer " + (i + 1).ToString(CultureInfo.InvariantCulture),
                    Email = "customer" + (i + 1).ToString(CultureInfo.InvariantCulture) + "@example.test",
                    Address = new Address("Main street " + (i + 1).ToString(CultureInfo.InvariantCulture), "Helsinki", "00100", "FI"),
                    Tags = i % 3 == 0 ? ["vip"] : [],
                    RegisteredAt = Epoch.AddDays(i),
                });
            }

            await customerSession.SaveChangesAsync(cancellationToken);
        }

        await using IDocumentSession session = store.LightweightSession(tenant);
        session.CorrelationId = "seed-" + tenant;
        session.CausationId = "seed";
        session.LastModifiedBy = "seed";
        session.SetHeader("source", "sample");

        for (int i = 0; i < 12; i++)
        {
            session.Store(new Invoice
            {
                CustomerId = customers[i],
                Number = tenant.ToUpperInvariant() + "-" + (1000 + i).ToString(CultureInfo.InvariantCulture),
                Amount = 100m * (i + tenantNumber),
                Paid = i % 3 == 0,
                IssuedAt = Epoch.AddDays(i * 2),
            });
        }

        for (int i = 0; i < 6; i++)
        {
            session.Store(new Order
            {
                Id = new OrderId(DeterministicId(20 + tenantNumber, i)),
                CustomerId = customers[i],
                Reference = "ORD-" + tenant + "-" + i.ToString(CultureInfo.InvariantCulture),
                Total = 25m * (i + 1),
                Status = i % 2 == 0 ? "Placed" : "Shipped",
                Lines = [new OrderLine("SKU-001", i + 1, 25m)],
                PlacedAt = Epoch.AddDays(i),
            });

            session.Store(new AuditNote { Id = DeterministicId(30 + tenantNumber, i), Subject = "Note " + i, Body = "A note about " + tenant, Severity = i % 3 == 0 ? "warn" : "info" });
            session.Store(new MinimalNote { Id = DeterministicId(40 + tenantNumber, i), Text = "Minimal " + i });
        }

        await session.SaveChangesAsync(cancellationToken);

        // Event streams: orders that are shipped, cancelled and voided, one with the poison SKU, and bookings.
        await using IDocumentSession events = store.LightweightSession(tenant);
        events.CorrelationId = "seed-" + tenant;
        events.CausationId = "seed";
        events.LastModifiedBy = "seed";

        for (int i = 0; i < 14; i++)
        {
            Guid streamId = DeterministicId(50 + tenantNumber, i);
            Guid customerId = customers[i % customers.Length];
            DateTimeOffset at = Epoch.AddDays(i).AddHours(tenantNumber);

            var placed = events.Events.BuildEvent(new OrderPlaced(streamId, "Customer " + (i % customers.Length + 1).ToString(CultureInfo.InvariantCulture), at));
            placed.WithTag(new CustomerTag(customerId));

            List<object> stream = [placed, new ItemAdded("SKU-001", 1 + i % 3, 12.5m, at.AddMinutes(5)), new ItemAdded("SKU-002", 2, 8m, at.AddMinutes(6))];

            if (i == 3)
            {
                stream.Add(new ItemAdded(ItemAdded.PoisonSku, 1, 1m, at.AddMinutes(7)));
            }

            if (i % 4 == 1)
            {
                stream.Add(new OrderShipped("DHL", at.AddHours(2)));
            }
            else if (i % 4 == 2)
            {
                stream.Add(new OrderCancelled("changed their mind", at.AddHours(1)));
            }
            else if (i % 4 == 3)
            {
                stream.Add(new OrderVoided("entered by mistake", at.AddHours(1)));
            }

            events.Events.StartStream(streamId, [.. stream]);
        }

        for (int i = 0; i < 4; i++)
        {
            Guid bookingId = DeterministicId(60 + tenantNumber, i);
            var made = new BookingMade(new BookingReference(tenant.ToUpperInvariant() + "-B" + i.ToString(CultureInfo.InvariantCulture)), 200m + 50m * i);

            events.Events.StartStream<Booking>(bookingId, made, new BookingPaid(50m));
        }

        await events.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The secondary store: notes in the file of each tenant that has one. <see cref="SampleStore.MissingTenant" /> is never written to.</summary>
    private static async Task WriteAuditAsync(IAuditStore audit, CancellationToken cancellationToken)
    {
        foreach ((string tenant, int count) in new[] { ("north", 5), ("south", 9) })
        {
            await using IDocumentSession session = audit.LightweightSession(tenant);
            session.CorrelationId = "seed-" + tenant;
            session.LastModifiedBy = "seed";

            for (int i = 0; i < count; i++)
            {
                session.Store(new AuditNote { Id = DeterministicId(70, i + (tenant == "south" ? 100 : 0)), Subject = tenant + " " + i, Body = "Audit entry", Severity = "info" });
                session.Store(new MinimalNote { Id = DeterministicId(71, i + (tenant == "south" ? 100 : 0)), Text = "Minimal " + i });
            }

            await session.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>A Guid that is the same on every start, from a series and an index.</summary>
    private static Guid DeterministicId(int series, int index) => new(series, (short) index, 1, 0, 0, 0, 0, 0, 0, 0, 1);
}
