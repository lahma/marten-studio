namespace DataStudio.Firebird;

/// <summary>
/// What an authorization handler is shown when the Firebird module asks whether a visitor may reach a database (the resource of the <c>SourceAuthorizationPolicy</c>) or
/// exercise a capability (the resource of the <c>WriteAuthorizationPolicy</c>): a record of what the visitor wants to read.
/// </summary>
/// <remarks>
/// It has no tenant: a Firebird source has none. It is deliberately unrelated to any other module's resource, so a handler written for one module is never handed
/// another's.
/// </remarks>
/// <param name="Source">The source's key: <c>default</c>, or the name a host gave <see cref="FirebirdOptions.AddDataSource" /> or <see cref="FirebirdOptions.AddDatabaseSource" />.</param>
/// <param name="Database">The database's identity: the source's key for a data source, the name the host listed for a database source.</param>
/// <param name="Capability">The capability being exercised (<c>RunSql</c>), or <see langword="null" /> for a read of the source's own structure.</param>
public sealed record FirebirdResource(string Source, string Database, string? Capability);
