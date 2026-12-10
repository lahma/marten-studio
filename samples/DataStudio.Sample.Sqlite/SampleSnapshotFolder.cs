using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using DataStudio.Sqlite;

namespace DataStudio.Sample.Sqlite;

/// <summary>
/// A folder of database copies, as a support engineer collects them (docs/device-databases.md): every <c>*.db</c> and <c>*.sqlite</c> file directly in the folder is one database, keyed and
/// named by its file name. The folder is read on every listing, so a copy added while the host runs appears on the next one, and nothing is cached. Listing opens nothing, and the studio
/// reads each file through its own read-only connection, never one of this source's.
/// </summary>
/// <param name="folder">The folder the copies are in. The sample never writes to it.</param>
internal sealed partial class SampleSnapshotFolder(string folder) : ISqliteDatabaseSource
{
    /// <summary>The configuration key that names the folder.</summary>
    public const string ConfigurationKey = "DataStudioSqliteSample:SnapshotFolder";

    /// <summary>The extensions that make a file one of this source's databases, compared ignoring case.</summary>
    private static readonly string[] Extensions = [".db", ".sqlite"];

    /// <summary>
    /// What the studio accepts as a database's name (the module's own rule): a name that is not this is left out by the module and logged, so a file whose name is not one is left out here, quietly.
    /// </summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <inheritdoc />
    public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;

        // Names are unique ignoring case across the source, and a case-sensitive file system can hold "A.db" and "a.db": the first, in ordinal order, is the database.
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in Names())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (seen.Add(name))
            {
                yield return name;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken)
    {
        // Only a name this source lists is a file of this source: a name a visitor typed never becomes a path, and a file that is gone is no longer one of this source's databases.
        string? known = Names().FirstOrDefault(x => string.Equals(x, name, StringComparison.Ordinal));

        return ValueTask.FromResult(known is null ? null : DemoDatabase.ConnectionString(Path.Combine(folder, known)));
    }

    /// <summary>The file names in the folder that are databases of this source, in ordinal order. A folder that is gone lists nothing.</summary>
    private List<string> Names()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory
            .EnumerateFiles(folder)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) && NamePattern().IsMatch(name))
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}
