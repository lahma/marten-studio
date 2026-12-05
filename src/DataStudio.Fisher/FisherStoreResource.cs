namespace DataStudio.Fisher;

/// <summary>
/// What an authorization handler is shown when the Fisher module asks whether a visitor may reach a store (the resource of the <see cref="FisherOptions.StoreAuthorizationPolicy" />) or
/// exercise a capability (the resource of the <see cref="FisherOptions.WriteAuthorizationPolicy" />). A host writes one <c>AuthorizationHandler&lt;TRequirement, FisherStoreResource&gt;</c>
/// and it answers for the store selector, the page frame and every data call.
/// </summary>
/// <remarks>
/// It is deliberately unrelated to any other module's resource, so a handler written for one module is never handed another's.
/// </remarks>
/// <param name="Store"><c>default</c> for the host's <c>IDocumentStore</c>, or the name of an ancillary store.</param>
/// <param name="Database">The identity of the database file, never a connection string.</param>
/// <param name="TenantId">The selected tenant, or <see langword="null" /> for a view that is not filtered to one tenant.</param>
/// <param name="Capability">The name of the capability being exercised (for example <c>EditDocuments</c>), or <see langword="null" /> for a read.</param>
public sealed record FisherStoreResource(string Store, string Database, string? TenantId, string? Capability);
