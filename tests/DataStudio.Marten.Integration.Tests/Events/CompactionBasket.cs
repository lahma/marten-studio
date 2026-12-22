using Marten;
using Marten.Events.Aggregation;

namespace DataStudio.Marten.Integration.Tests.Events;

// 1.1-CMP: an aggregate that can delete its own stream, so a stream can fold to nothing - the case Marten 9.57 leaves alone
// and every older Marten compacted into an empty snapshot.

/// <summary>The event that starts a basket.</summary>
/// <param name="Owner">Whose it is.</param>
public sealed record BasketOpened(string Owner);

/// <summary>A line put in a basket.</summary>
/// <param name="Sku">What.</param>
public sealed record BasketItemAdded(string Sku);

/// <summary>The event the basket's own aggregate answers <c>ShouldDelete</c> for: after it the stream folds to no aggregate.</summary>
/// <param name="Reason">Why.</param>
public sealed record BasketClosed(string Reason);

/// <summary>The aggregate a basket stream folds into, or to nothing once it is closed.</summary>
public sealed class CompactionBasket
{
    /// <summary>The stream's id.</summary>
    public Guid Id { get; set; }

    /// <summary>Whose it is.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>How many lines it holds.</summary>
    public int Items { get; set; }
}

/// <summary>Folds a basket, and deletes it when it is closed (<c>ShouldDelete</c>).</summary>
public sealed partial class CompactionBasketProjection : SingleStreamProjection<CompactionBasket, Guid>
{
    /// <summary>Starts the basket.</summary>
    public static CompactionBasket Create(BasketOpened opened) => new() { Owner = opened.Owner };

    /// <summary>Adds a line.</summary>
    public static void Apply(BasketItemAdded added, CompactionBasket basket) => basket.Items++;

    /// <summary>Closing the basket deletes the aggregate.</summary>
    public static bool ShouldDelete(BasketClosed closed) => closed is not null;
}

/// <summary>Writes basket streams for the tests that compact one with Marten's own call.</summary>
internal static class CompactionBaskets
{
    /// <summary>
    /// Starts a <see cref="CompactionBasket" /> stream: opened, two lines and - when <paramref name="closed" /> - closed, which
    /// its aggregate deletes on (<c>ShouldDelete</c>), so the stream folds to no aggregate.
    /// </summary>
    public static async Task<Guid> StartBasketAsync(IDocumentStore store, string? tenantId, bool closed, Guid? id = null)
    {
        Guid streamId = id ?? Guid.CreateVersion7();

        await using IDocumentSession session = tenantId is null ? store.LightweightSession() : store.LightweightSession(tenantId);

        object[] events = closed
            ? [new BasketOpened("customer"), new BasketItemAdded("sku-1"), new BasketClosed("done")]
            : [new BasketOpened("customer"), new BasketItemAdded("sku-1"), new BasketItemAdded("sku-2")];

        session.Events.StartStream<CompactionBasket>(streamId, events);

        await session.SaveChangesAsync();

        return streamId;
    }

    /// <summary>
    /// Lets the daemon catch every async shard up to the high-water mark. Marten 10 refuses to compact a stream while an async shard that is not a view of its aggregate has not processed its events (#6050; migration guide,
    /// "Stream compaction waits for async projections and subscriptions"). The stores of these tests register async projections that never run, so a test
    /// that compacts one of their streams runs the daemon here first - here and only here (hard rule 11 is about studio code: the test owns its store).
    /// </summary>
    /// <param name="store">The store.</param>
    public static async Task CatchUpAsync(IDocumentStore store)
    {
        using JasperFx.Events.Daemon.IProjectionDaemon daemon = await store.BuildProjectionDaemonAsync();
        await daemon.StartAllAsync();

        try
        {
            await daemon.WaitForNonStaleData(TimeSpan.FromSeconds(60));
        }
        finally
        {
            await daemon.StopAllAsync();
        }
    }
}
