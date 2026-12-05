namespace DataStudio.StoreKit.Services.Query;

/// <summary>One index on a document table, as the store's catalog reports it.</summary>
/// <param name="Name">The index name.</param>
/// <param name="Definition">The full <c>CREATE INDEX</c> statement from the catalog.</param>
internal sealed record StoreIndex(string Name, string Definition);
