using global::Marten;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Where a failing event goes on this store (#103). Marten 10's async projections <em>park</em> the failing identity on an apply or a serialization error
/// (<c>Projections.Errors.ApplyErrors</c> and <c>SerializationErrors</c> are JasperFx's <c>ProjectionErrorAction.Park</c> until <c>RestoreV9Defaults()</c> or the host puts
/// <c>Skip</c> back) and record no <c>DeadLetterEvent</c>, so the Dead letters page stays empty for them. Read off <c>StoreOptions</c> alone: nothing is read from the database.
/// </summary>
internal static class DeadLetterParking
{
    /// <summary>Whether either kind of failing event is parked rather than skipped on this store.</summary>
    /// <param name="options">The store's options.</param>
    public static bool Parks(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return ApplyHandling(options) == FailureHandling.Park || SerializationHandling(options) == FailureHandling.Park;
    }

    /// <summary>What a continuous async projection does with an event whose apply throws (<c>Projections.Errors.ApplyErrors</c>).</summary>
    /// <param name="options">The store's options.</param>
    public static FailureHandling ApplyHandling(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Events.Daemon is global::Marten.Events.Projections.ProjectionOptions projections ? Handling(projections.Errors.ApplyErrors) : FailureHandling.Skip;
    }

    /// <summary>What a continuous async projection does with an event that cannot be deserialized (<c>Projections.Errors.SerializationErrors</c>).</summary>
    /// <param name="options">The store's options.</param>
    public static FailureHandling SerializationHandling(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Events.Daemon is global::Marten.Events.Projections.ProjectionOptions projections ? Handling(projections.Errors.SerializationErrors) : FailureHandling.Skip;
    }

    private static FailureHandling Handling(JasperFx.Events.Daemon.ProjectionErrorAction action) => action switch
    {
        JasperFx.Events.Daemon.ProjectionErrorAction.Park => FailureHandling.Park,
        JasperFx.Events.Daemon.ProjectionErrorAction.Pause => FailureHandling.Pause,
        _ => FailureHandling.Skip,
    };
}
