namespace DataStudio.StoreKit.Services;

/// <summary>
/// What the kit's shared caches key on: the store's registered key, the database's own identity and the tenant - the scope as it resolved, and nothing about the visitor. A store module's resolved
/// scope (which holds its store library's objects, and so is not the kit's to name) answers it.
/// </summary>
internal interface IStoreScopeKey
{
    /// <summary>The store's registered key.</summary>
    string StoreKey { get; }

    /// <summary>The database's own identity.</summary>
    string DatabaseId { get; }

    /// <summary>The tenant, or <see langword="null" /> for none.</summary>
    string? TenantId { get; }
}
