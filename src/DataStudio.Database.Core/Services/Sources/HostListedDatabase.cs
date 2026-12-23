using System.Data.Common;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// A database a host's database source listed, before anybody opened it: a name and nothing more, because listing five
/// hundred tenants must not build five hundred pools or open five hundred files (API design S1).
/// </summary>
/// <remarks>
/// It is what the pickers list and what the resolver matches a scope against. Opening it is
/// <see cref="IStudioSource.CompleteAsync" />'s job, which asks the host for what it hands over and answers the module's own
/// database in its place; nothing ever opens a connection from this one.
/// </remarks>
/// <param name="SourceKey">The source that listed it.</param>
/// <param name="Identity">The name the host listed it under.</param>
internal sealed record HostListedDatabase(string SourceKey, string Identity) : IStudioDatabase
{
    /// <inheritdoc />
    public string Name => Identity;

    /// <inheritdoc />
    /// <remarks>Unknown until the host hands the database over.</remarks>
    public string Server => string.Empty;

    /// <inheritdoc />
    public DbDataSource? DataSource => null;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: a listed database is opened through the source, never here.</exception>
    public DbConnection CreateConnection(StudioConnectionUsage usage) =>
        throw new InvalidOperationException(StudioSourceWords.ListedNotOpened(Identity, SourceKey));
}
