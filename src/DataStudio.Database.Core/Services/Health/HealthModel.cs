namespace DataStudio.Database.Services.Health;

/// <summary>How much a finding matters.</summary>
/// <remarks>Declared worst first: a list sorted by this value puts the Critical findings at the top.</remarks>
internal enum HealthSeverity
{
    /// <summary>Something is broken now, or will be soon, and somebody should act today.</summary>
    Critical,

    /// <summary>Something is wrong or risky, and is worth fixing on purpose.</summary>
    Warning,

    /// <summary>A suggestion: a setting that would let the database, or the advisor, tell you more.</summary>
    Info,
}

/// <summary>
/// One area a module groups its checks and findings by: the letter every code of the area starts with, its heading on the Health page, its
/// file under <c>docs/health/</c>, and where the page draws it.
/// </summary>
/// <remarks>
/// The areas are the module's, not the core's: what one database has to say about itself is not another's. A module lists its areas in one
/// <see cref="HealthAreaTable" />, which is where the registry reads its code letters, its areas and its docs addresses from.
/// </remarks>
/// <param name="Letter">The letter every code of the area starts with.</param>
/// <param name="Title">The area's heading on the Health page.</param>
/// <param name="DocsFile">The area's docs file name under <c>docs/health/</c>, <c>daemon.md</c>.</param>
/// <param name="Order">Where the page draws the area, ascending; checks and findings sort by it.</param>
internal sealed record HealthAreaInfo(char Letter, string Title, string DocsFile, int Order)
{
    /// <summary>The area's name, as a sentence about a check's code says it; the title unless the module names it otherwise.</summary>
    public string Name { get; init; } = Title;

    /// <summary>
    /// Where the published <c>docs/health/</c> folder of this build lives, ending in a slash: the file and the check's anchor are appended.
    /// The module's, because the repository it names is the module's to say.
    /// </summary>
    public string DocsRoot { get; init; } = string.Empty;
}

/// <summary>A module's areas, looked up by a code's letter.</summary>
internal sealed class HealthAreaTable
{
    private readonly Dictionary<char, HealthAreaInfo> byLetter;

    /// <summary>A table of these areas.</summary>
    /// <param name="areas">The module's areas, each with a letter of its own.</param>
    /// <exception cref="ArgumentException">Two areas share a letter.</exception>
    public HealthAreaTable(params IReadOnlyList<HealthAreaInfo> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);

        All = [.. areas.OrderBy(static x => x.Order)];
        byLetter = All.ToDictionary(static x => x.Letter);
    }

    /// <summary>The areas, in the order the page draws them.</summary>
    public IReadOnlyList<HealthAreaInfo> All { get; }

    /// <summary>The area a code's letter names, or <see langword="null" /> for a letter that names none of this module's.</summary>
    /// <param name="letter">The letter.</param>
    public HealthAreaInfo? Of(char letter) => byLetter.GetValueOrDefault(letter);

    /// <summary>Whether <paramref name="code" /> is one of this module's letters and two digits.</summary>
    /// <param name="code">The code.</param>
    public bool IsCode(string code) =>
        code is { Length: 3 } && Of(code[0]) is not null && char.IsAsciiDigit(code[1]) && char.IsAsciiDigit(code[2]);
}

/// <summary>What a check costs the database it looks at, and so when it may run.</summary>
internal enum HealthCostTier
{
    /// <summary>Configuration and in-process state. No I/O at all.</summary>
    InProcess = 0,

    /// <summary>The database's catalog and statistics views.</summary>
    Catalog = 1,

    /// <summary>
    /// Bounded reads of the data itself. Only behind "Run deeper checks", and cached for five minutes.
    /// </summary>
    BoundedData = 2,

    /// <summary>
    /// The statements other programs ran, and their plans. Only for a visitor through the <see cref="HealthGate.Activity" /> gate, because
    /// what it reads is other people's statements.
    /// </summary>
    Statements = 3,
}
