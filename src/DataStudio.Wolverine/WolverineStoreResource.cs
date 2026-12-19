namespace DataStudio.Wolverine;

/// <summary>
/// What the Wolverine module's authorization policies are asked about (AGENTS.md D57). A host writes one
/// <c>AuthorizationHandler&lt;TRequirement, WolverineStoreResource&gt;</c> and it answers for every data call of the module. Deliberately unrelated to
/// <c>MartenStoreResource</c>, <c>PostgresResource</c> and <c>KafkaTopicResource</c>: a handler written for one must never be handed another (D30).
/// </summary>
/// <param name="Store">The message store's <see cref="Uri" /> as Wolverine writes it (<c>wolverinedb://{engine}/{server}/{database}/{schema}</c>), never a connection string.</param>
/// <param name="TenantId">The tenant a list is filtered to, or <see langword="null" /> for a read of the whole store.</param>
/// <param name="Capability">The capability's name for a use of one (<c>ReplayDeadLetters</c>), or <see langword="null" /> for a read.</param>
public sealed record WolverineStoreResource(string Store, string? TenantId, string? Capability);
