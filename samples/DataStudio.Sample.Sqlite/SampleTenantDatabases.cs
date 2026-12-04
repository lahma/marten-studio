using System.Runtime.CompilerServices;

using DataStudio.Sqlite;

namespace DataStudio.Sample.Sqlite;

/// <summary>
/// The application's own list of tenant databases, as a host with a file per tenant writes it: the names are the files of one folder, and a name that is not one of those files is not a
/// database of this source. Listing opens nothing.
/// </summary>
/// <param name="folder">The folder the tenant files are in.</param>
internal sealed class SampleTenantDatabases(string folder) : ISqliteDatabaseSource
{
    /// <inheritdoc />
    public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;

        foreach (string name in DemoDatabase.TenantNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(DemoDatabase.TenantPath(folder, name)))
            {
                yield return name;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken)
    {
        // Only a name this source lists is a file of this source: no name a visitor typed reaches the file system.
        string? known = DemoDatabase.TenantNames.FirstOrDefault(x => string.Equals(x, name, StringComparison.Ordinal));
        string? path = known is null ? null : DemoDatabase.TenantPath(folder, known);

        return ValueTask.FromResult(path is not null && File.Exists(path) ? DemoDatabase.ConnectionString(path) : null);
    }
}
