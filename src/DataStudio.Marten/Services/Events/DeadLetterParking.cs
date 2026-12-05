using global::Marten;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Where a failing event goes on this store (#103). Marten 10's async projections <em>park</em> the failing identity on an apply or a serialization error
/// (<c>Projections.Errors.ApplyErrors</c> and <c>SerializationErrors</c> are JasperFx's <c>ProjectionErrorAction.Park</c> until <c>RestoreV9Defaults()</c> or the host puts
/// <c>Skip</c> back) and record no <c>DeadLetterEvent</c>, so the Dead letters page stays empty for them. Read off <c>StoreOptions</c> alone: nothing is read from the database.
/// </summary>
internal static class DeadLetterParking
{
    /// <summary>The one sentence the Dead letters page says when failures park, with the setting named: the module's own words (<c>StoreText.DeadLetterParkingNotice</c>), which the pages that have not yet read the settings' words take from here.</summary>
    internal static string Notice => MartenStoreText.Instance.DeadLetterParkingNotice;

    /// <summary>Whether either kind of failing event is parked rather than skipped on this store.</summary>
    /// <param name="options">The store's options.</param>
    public static bool Parks(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Events.Daemon is global::Marten.Events.Projections.ProjectionOptions projections
            && (projections.Errors.ApplyErrors == JasperFx.Events.Daemon.ProjectionErrorAction.Park
                || projections.Errors.SerializationErrors == JasperFx.Events.Daemon.ProjectionErrorAction.Park);
    }
}
