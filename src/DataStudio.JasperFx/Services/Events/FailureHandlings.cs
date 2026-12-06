using JasperFx.Events.Daemon;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>
/// What a store's error option says about one kind of failing event, in the kit's terms. The store libraries share JasperFx's <see cref="ProjectionErrorAction" /> and its
/// <c>ErrorHandlingOptions</c>, so the mapping is written once here and each module only reads its own options.
/// </summary>
internal static class FailureHandlings
{
    /// <summary>The handling an error option stands for: <c>Park</c> and <c>Pause</c> are themselves, and everything else (<c>Skip</c>) writes a dead letter and goes on.</summary>
    /// <param name="action">The option's value.</param>
    public static FailureHandling Of(ProjectionErrorAction action) => action switch
    {
        ProjectionErrorAction.Park => FailureHandling.Park,
        ProjectionErrorAction.Pause => FailureHandling.Pause,
        _ => FailureHandling.Skip,
    };

    /// <summary>What the continuous agents do with an event whose apply throws, from the store's error options.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static FailureHandling ApplyOf(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return Of(errors.ApplyErrors);
    }

    /// <summary>What the continuous agents do with an event that cannot be deserialized, from the store's error options.</summary>
    /// <param name="errors">The policy of the continuous agents.</param>
    public static FailureHandling SerializationOf(ErrorHandlingOptions errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return Of(errors.SerializationErrors);
    }
}
