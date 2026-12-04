namespace DataStudio.Database.Services.Settings;

/// <summary>
/// What <c>BrowsableSchemas</c>' entries say, read the same way by the engine's matcher and the kit's sentences: the entry that means every schema the reading
/// role can use, and whether the entries name one exactly. Pure list reading: what is a system schema, and which schemas are live, are a module's own.
/// </summary>
internal static class BrowsableSchemaEntries
{
    /// <summary>The entry that means every schema the role can use.</summary>
    public const string Everything = "*";

    /// <summary>Whether the entries include <c>"*"</c>.</summary>
    public static bool IncludesEverything(IEnumerable<string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Any(static x => x == Everything);
    }

    /// <summary>Whether <paramref name="schema" /> is named exactly by an entry.</summary>
    public static bool IsNamed(IEnumerable<string> entries, string schema)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Any(x => x != Everything && string.Equals(x, schema, StringComparison.Ordinal));
    }
}
