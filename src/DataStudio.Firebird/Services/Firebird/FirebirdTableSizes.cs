using System.Globalization;
using System.Text.RegularExpressions;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>One index, as the server's statistics service measured it.</summary>
/// <param name="Index">The index's name.</param>
/// <param name="Depth">The levels from its root to a leaf.</param>
/// <param name="LeafPages">Its leaf pages.</param>
/// <param name="Nodes">Its entries.</param>
internal sealed record FirebirdIndexSize(string Index, int Depth, long LeafPages, long Nodes);

/// <summary>One table, as the server's statistics service measured it.</summary>
/// <param name="Table">The table's name.</param>
/// <param name="DataPages">Its data pages.</param>
/// <param name="Fill">Their average fill, in percent.</param>
/// <param name="Records">Its records.</param>
/// <param name="AverageRecordLength">The average length of a record, in bytes.</param>
/// <param name="Indexes">Its indexes.</param>
internal sealed record FirebirdTableSize(string Table, long DataPages, int Fill, long Records, double AverageRecordLength, IReadOnlyList<FirebirdIndexSize> Indexes)
{
    /// <summary>The pages of its blobs too large for a data page, which <see cref="DataPages" /> does not count.</summary>
    public long BlobPages { get; init; }
}

/// <summary>
/// Reads the plain text the statistics service gives for <c>-d -i -r</c>, one line an event (3.0, 4.0 and 5.0 write it alike; 5.0 adds a line the studio does not read).
/// A line it does not know is skipped.
/// </summary>
internal static partial class FirebirdStatisticsOutput
{
    private const string Start = "Analyzing database pages";

    /// <summary>The tables <paramref name="lines" /> describe, in the order the service wrote them.</summary>
    /// <param name="lines">The service's lines.</param>
    public static IReadOnlyList<FirebirdTableSize> Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        List<FirebirdTableSize> tables = [];
        List<FirebirdIndexSize> indexes = [];
        FirebirdTableSize? table = null;
        string? index = null;
        bool analyzing = false;

        foreach (string line in lines)
        {
            // Before this come the header page's own lines, which are not a table's.
            if (!analyzing)
            {
                analyzing = line.StartsWith(Start, StringComparison.Ordinal);
                continue;
            }

            if (TableHeader().Match(line) is { Success: true } header)
            {
                Keep();
                table = new FirebirdTableSize(header.Groups["name"].Value, 0, 0, 0, 0, []);
                continue;
            }

            if (table is null)
            {
                continue;
            }

            if (IndexHeader().Match(line) is { Success: true } named)
            {
                index = named.Groups["name"].Value;
            }
            else if (RecordLine().Match(line) is { Success: true } record)
            {
                table = table with
                {
                    AverageRecordLength = double.Parse(record.Groups["length"].Value, CultureInfo.InvariantCulture),
                    Records = Number(record, "records"),
                };
            }
            else if (DataLine().Match(line) is { Success: true } data)
            {
                table = table with { DataPages = Number(data, "pages"), Fill = (int) Number(data, "fill") };
            }
            else if (BlobLine().Match(line) is { Success: true } blobs)
            {
                // Written for a table that has blobs, and for no other.
                table = table with { BlobPages = Number(blobs, "pages") };
            }
            else if (index is not null && RootLine().Match(line) is { Success: true } root)
            {
                indexes.Add(new FirebirdIndexSize(index, (int) Number(root, "depth"), Number(root, "leaves"), Number(root, "nodes")));
                index = null;
            }
        }

        Keep();
        return tables;

        void Keep()
        {
            if (table is not null)
            {
                tables.Add(table with { Indexes = [.. indexes] });
            }

            table = null;
            index = null;
            indexes.Clear();
        }
    }

    private static long Number(Match match, string group) => long.Parse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);

    // A table's line starts at the margin and ends with its relation id; a name can hold spaces and brackets of its own.
    [GeneratedRegex(@"^(?<name>\S.*?) \(\d+\)\s*$")]
    private static partial Regex TableHeader();

    [GeneratedRegex(@"^\s+Index (?<name>.+?) \(\d+\)\s*$")]
    private static partial Regex IndexHeader();

    [GeneratedRegex(@"^\s+Average record length: (?<length>\d+(\.\d+)?), total records: (?<records>\d+)")]
    private static partial Regex RecordLine();

    [GeneratedRegex(@"^\s+Data pages: (?<pages>\d+), average fill: (?<fill>\d+)%")]
    private static partial Regex DataLine();

    [GeneratedRegex(@"^\s+Blobs: \d+, total length: \d+, blob pages: (?<pages>\d+)")]
    private static partial Regex BlobLine();

    [GeneratedRegex(@"^\s+Root page: \d+, depth: (?<depth>\d+), leaf buckets: (?<leaves>\d+), nodes: (?<nodes>\d+)")]
    private static partial Regex RootLine();
}

/// <summary>
/// The most a table's data pages can take, from its pointer pages alone (ODS 12 and 13): a pointer page names each data page in 4 bytes and keeps 8 bits of flags for it,
/// after a header of 32 bytes. <c>FirebirdStorageTests</c> holds this against the server's own count on every table it measures.
/// </summary>
internal static class FirebirdPointerPages
{
    /// <summary>The most data pages one pointer page of <paramref name="pageSize" /> bytes names.</summary>
    /// <param name="pageSize">The page size, in bytes.</param>
    public static long Slots(long pageSize) => (pageSize - 32) * 8 / 40;

    /// <summary>The most bytes the data pages of a table with <paramref name="pointerPages" /> pointer pages take.</summary>
    /// <param name="pointerPages">The table's pointer pages.</param>
    /// <param name="pageSize">The page size, in bytes.</param>
    public static long Bytes(long pointerPages, long pageSize) => pointerPages * Slots(pageSize) * pageSize;
}
