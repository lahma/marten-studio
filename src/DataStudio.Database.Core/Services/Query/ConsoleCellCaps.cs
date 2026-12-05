namespace DataStudio.Database.Services.Query;

/// <summary>
/// How much of one value the SQL console keeps in a cell before it is cut (P205A): the numbers every engine's reader formats at, so that a
/// second module's console shows a value at the same size as the first's. They are constants, not settings: the browser's whole-cell read
/// has its own option (<c>MaxInlineValueBytes</c>), and the console's cells were never that.
/// </summary>
internal sealed record ConsoleCellCaps
{
    /// <summary>The longest a non-JSON cell may be before it is cut, in characters.</summary>
    public const int DefaultMaxCellLength = 1024;

    /// <summary>The longest a JSON cell may be before it is cut, in characters: 4 KiB.</summary>
    public const int DefaultMaxJsonLength = 4 * 1024;

    /// <summary>How many bytes of a binary value are rendered as hex.</summary>
    public const int DefaultMaxBinaryBytes = 32;

    /// <summary>How many elements of an array are rendered.</summary>
    public const int DefaultMaxArrayElements = 50;

    /// <summary>The caps a console reads at.</summary>
    public static ConsoleCellCaps Default { get; } = new();

    /// <summary>The longest a non-JSON cell may be before it is cut, in characters.</summary>
    public int MaxCellLength { get; init; } = DefaultMaxCellLength;

    /// <summary>The longest a JSON cell may be before it is cut, in characters.</summary>
    public int MaxJsonLength { get; init; } = DefaultMaxJsonLength;

    /// <summary>How many bytes of a binary value are rendered as hex.</summary>
    public int MaxBinaryBytes { get; init; } = DefaultMaxBinaryBytes;

    /// <summary>How many elements of an array are rendered.</summary>
    public int MaxArrayElements { get; init; } = DefaultMaxArrayElements;
}
