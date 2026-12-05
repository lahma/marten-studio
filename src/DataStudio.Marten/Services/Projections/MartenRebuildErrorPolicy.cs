using Marten;

namespace DataStudio.Marten.Services.Projections;

/// <summary>What only a Marten store can say about how its projections handle errors: the kit's <see cref="RebuildErrorPolicy" /> is read off Marten's <c>ProjectionOptions</c> here.</summary>
internal static class MartenRebuildErrorPolicyExtensions
{
    extension(RebuildErrorPolicy)
    {
        /// <summary>
        /// Reads both policies off the store's options - <c>Events.Daemon</c> is the store's <c>ProjectionOptions</c>, as the daemon
        /// checks read it - or <see langword="null" /> where it is not one, which the dialog draws as no line.
        /// </summary>
        /// <param name="store">The store.</param>
        public static RebuildErrorPolicy? Read(IDocumentStore store)
        {
            ArgumentNullException.ThrowIfNull(store);

            if (store.Options.Events.Daemon is not global::Marten.Events.Projections.ProjectionOptions projections)
            {
                return null;
            }

            JasperFx.Events.Daemon.ErrorHandlingOptions rebuild = projections.RebuildErrors;
            JasperFx.Events.Daemon.ErrorHandlingOptions continuous = projections.Errors;

            return new RebuildErrorPolicy(
                new SkippedErrors(rebuild.SkipApplyErrors, rebuild.SkipUnknownEvents, rebuild.SkipSerializationErrors),
                new SkippedErrors(continuous.SkipApplyErrors, continuous.SkipUnknownEvents, continuous.SkipSerializationErrors))
            {
                ContinuousParks = new SkippedErrors(
                    continuous.ApplyErrors == JasperFx.Events.Daemon.ProjectionErrorAction.Park,
                    false,
                    continuous.SerializationErrors == JasperFx.Events.Daemon.ProjectionErrorAction.Park),
            };
        }
    }
}
