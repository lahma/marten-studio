using global::Marten;

using DataStudio.Marten.Internal.Sql;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Where "skipping works here" is decided, once (#103): a skipped event is stepped over only on a store whose
/// <c>StoreOptions.Events.EnableEventSkippingInProjectionsOrSubscriptions</c> is on. Marten 9 created <c>mt_events.is_skipped</c>
/// only when it was, so the column stood for the setting; Marten 10 always creates it, and with the setting off the daemon goes on applying an
/// event whose column says skipped. The reads that leave skipped events out, the action's offer and the service's refusal all ask here.
/// </summary>
internal static class EventSkipping
{
    /// <summary>What a skip is refused with on a store whose event skipping is off, naming the setting.</summary>
    internal const string DisabledMessage =
        "This store does not skip events: StoreOptions.Events.EnableEventSkippingInProjectionsOrSubscriptions is off, " +
        "so the daemon would still apply an event marked as skipped. Marking it would change nothing.";

    /// <summary>What a skip on a store with no <c>is_skipped</c> column is refused with.</summary>
    internal const string NoColumnMessage =
        "This store does not record skipped events: mt_events has no is_skipped column. " +
        "Marking an event as skipped would have nothing to write to.";

    /// <summary>Whether the store's own setting makes the daemon step over events marked as skipped.</summary>
    /// <param name="options">The store's options.</param>
    public static bool Enabled(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Events.EnableEventSkippingInProjectionsOrSubscriptions;
    }

    /// <summary>Why a skip is refused, or <see langword="null" /> when it is not: the setting first, which the services also refuse in memory before they read anything, then the column.</summary>
    /// <param name="options">The store's options.</param>
    /// <param name="table">The event tables as they are in the database.</param>
    public static string? Refusal(IReadOnlyStoreOptions options, EventTableInfo table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!Enabled(options))
        {
            return DisabledMessage;
        }

        return table.HasIsSkipped ? null : NoColumnMessage;
    }
}
