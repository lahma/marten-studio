namespace DataStudio.StoreKit.Services;

/// <summary>How a store lays its tenants out (1.2: the Stores page).</summary>
internal enum StoreTenancyKind
{
    /// <summary>One database, and no document type or event store is conjoined.</summary>
    Single,

    /// <summary>One database; conjoined tables shared by every tenant.</summary>
    Conjoined,

    /// <summary>One database; conjoined tables partitioned by <c>tenant_id</c>.</summary>
    ConjoinedPartitioned,

    /// <summary>A database per tenant, found in a master table.</summary>
    MasterTable,

    /// <summary>Tenants pooled across databases (<c>ShardedTenancy</c>).</summary>
    Sharded,

    /// <summary>A database per tenant, on one server.</summary>
    OneServer,

    /// <summary>A database per tenant, configured.</summary>
    Static,

    /// <summary>A tenancy of the application's own, or one that could not be read.</summary>
    Custom,
}

/// <summary>
/// A store's tenancy in words. A pure classification of the store's configured options (the store module's own: <c>StoreTenancy.Classify</c>): it opens no connection and
/// enumerates no database (hard rule 14, D27), and it touches the tenancy object only through its type and its in-memory
/// <c>Cardinality</c>.
/// </summary>
/// <param name="Kind">Which shape.</param>
/// <param name="Words">The sentence the Stores page prints.</param>
internal sealed record StoreTenancy(StoreTenancyKind Kind, string Words)
{
    /// <summary>What a store that did not build says: nothing was classified.</summary>
    public static StoreTenancy Unknown { get; } = new(StoreTenancyKind.Custom, "Not known: the store did not build");
}
