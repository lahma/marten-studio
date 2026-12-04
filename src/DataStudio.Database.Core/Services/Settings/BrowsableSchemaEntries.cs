using DataStudio.Database.Services.Database;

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

    /// <summary>
    /// Whether an entry could admit <paramref name="schema" /> at all - by name, or through <c>"*"</c> - without asking the database. A
    /// <see langword="false" /> is final; a <see langword="true" /> still needs <see cref="Match" /> to settle <c>USAGE</c> and extension ownership.
    /// </summary>
    /// <param name="entries">The configured entries.</param>
    /// <param name="schema">The schema.</param>
    /// <param name="isSystemSchema">The engine's own test: a system schema is never browsable.</param>
    public static bool MightMatch(IEnumerable<string> entries, string schema, Func<string, bool> isSystemSchema)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(isSystemSchema);

        return !isSystemSchema(schema) && (IncludesEverything(entries) || IsNamed(entries, schema));
    }

    /// <summary>The live schemas the entries admit: never a system schema, never one the role has no <c>USAGE</c> on, and <c>"*"</c> skips an extension's.</summary>
    /// <param name="entries">The configured entries.</param>
    /// <param name="live">The database's schemas, as the reading role sees them.</param>
    /// <param name="isSystemSchema">The engine's own test.</param>
    public static IReadOnlySet<string> Match(IEnumerable<string> entries, IReadOnlyList<CatalogSchema> live, Func<string, bool> isSystemSchema)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(isSystemSchema);

        string[] configured = [.. entries];
        bool everything = IncludesEverything(configured);
        HashSet<string> named = new(configured.Where(static x => x != Everything), StringComparer.Ordinal);

        HashSet<string> matched = new(StringComparer.Ordinal);

        foreach (CatalogSchema schema in live)
        {
            if (isSystemSchema(schema.Name) || !schema.HasUsage)
            {
                continue;
            }

            if (named.Contains(schema.Name) || (everything && !schema.OwnedByExtension))
            {
                matched.Add(schema.Name);
            }
        }

        return matched;
    }
}
