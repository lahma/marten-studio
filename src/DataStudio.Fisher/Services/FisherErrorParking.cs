using Fisher;

using DataStudio.StoreKit.Services.Events;

using JasperFx.Events.Daemon;

namespace DataStudio.Fisher.Services;

/// <summary>
/// Where a failing event goes on this store, read off <c>StoreOptions</c> alone (memory only, nothing from the file). Fisher's default error policy <em>parks</em> the failing identity on an apply or a
/// serialization error, and records no dead letter, so the Dead letters page stays empty for them: the page says why where this answers true. The rule is written once, here, for the event
/// service's shape and the projection service's error policy.
/// </summary>
internal static class FisherErrorParking
{
    /// <summary>Whether a failing apply of an event is parked under this policy.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static bool ParksApply(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return errors.ApplyErrors == ProjectionErrorAction.Park;
    }

    /// <summary>Whether a failing serialization of an event is parked under this policy.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static bool ParksSerialization(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return errors.SerializationErrors == ProjectionErrorAction.Park;
    }

    /// <summary>What the continuous agents do with an event whose apply throws.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static FailureHandling ApplyHandling(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return Handling(errors.ApplyErrors);
    }

    /// <summary>What the continuous agents do with an event that cannot be deserialized.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static FailureHandling SerializationHandling(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return Handling(errors.SerializationErrors);
    }

    private static FailureHandling Handling(ProjectionErrorAction action) => action switch
    {
        ProjectionErrorAction.Park => FailureHandling.Park,
        ProjectionErrorAction.Pause => FailureHandling.Pause,
        _ => FailureHandling.Skip,
    };

    /// <summary>Whether either kind of failing event is parked rather than skipped on this store.</summary>
    /// <param name="options">The store's options.</param>
    public static bool Parks(StoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        ErrorHandlingOptions errors = options.Projections.Errors;

        return ParksApply(errors) || ParksSerialization(errors);
    }
}
