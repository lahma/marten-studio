namespace DataStudio.StoreKit.Services.Projections;

/// <summary>One stored projection start floor, exactly as <c>mt_event_projection_floors</c> holds it.</summary>
/// <param name="TenantId">The tenant the floor is for: the empty string for a store-global floor, which is every floor
/// except under <c>UseTenantPartitionedEvents</c>.</param>
/// <param name="Floor">The sequence a start or a rebuild begins after.</param>
internal sealed record ProjectionFloorRow(string TenantId, long Floor);
