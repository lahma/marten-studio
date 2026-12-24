using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The sentences that say why a schema's objects are not shown, said the same way whether or not the schema exists, so that a sentence tells nobody what is
/// there. What counts as a system schema is the module's: it passes its own test in.
/// </summary>
internal static class DatabaseDenials
{
    /// <summary>What a schema outside <c>BrowsableSchemas</c> says.</summary>
    /// <param name="schema">The schema the visitor asked about.</param>
    /// <param name="configuredEntries">The host's <c>BrowsableSchemas</c>.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="isSystemSchema">Whether a schema is one of the database's own, which is never browsable.</param>
    public static string SchemaDenial(string schema, IReadOnlyList<string> configuredEntries, DatabaseText text, Func<string, bool> isSystemSchema)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(isSystemSchema);

        // Without schemas the one in an address is the module's own: what is asked for under another is simply not there, and there is no list of schemas to name.
        if (!text.HasSchemas)
        {
            return "There is nothing at this address in this database.";
        }

        if (isSystemSchema(schema))
        {
            return "'" + schema + "' is a system schema, which the database browser never reads.";
        }

        return configuredEntries.Count == 0
            ? text.BrowseEmptyListDenial
            : "Schema '" + schema + "' is not one " + text.OptionName("BrowsableSchemas") + " admits (it must be " +
              "listed by exact name, or \"*\" must be listed and the studio's role must have USAGE on it).";
    }

    /// <summary>
    /// What a schema <c>ViewDefinitions</c> alone does not admit says about a definition in it: one only <c>"*"</c> admits
    /// needs <c>BrowseDatabase</c>; any other is the entry list's refusal (<see cref="SchemaDenial" />).
    /// </summary>
    /// <param name="schema">The schema the visitor asked about.</param>
    /// <param name="configuredEntries">The host's <c>BrowsableSchemas</c>.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="isSystemSchema">Whether a schema is one of the database's own, which is never browsable.</param>
    public static string DefinitionSchemaDenial(string schema, IReadOnlyList<string> configuredEntries, DatabaseText text, Func<string, bool> isSystemSchema)
    {
        ArgumentNullException.ThrowIfNull(configuredEntries);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(isSystemSchema);

        return !isSystemSchema(schema)
            && BrowsableSchemaEntries.IncludesEverything(configuredEntries)
            && !BrowsableSchemaEntries.IsNamed(configuredEntries, schema)
                ? "Schema '" + schema + "' is admitted only through \"*\" in " + text.OptionName("BrowsableSchemas") + ", so its " +
                  "definitions need " + text.OptionName("Capabilities.BrowseDatabase") + ": " +
                  text.OptionName("Capabilities.ViewDefinitions") + " covers only the schemas that list names exactly."
                : SchemaDenial(schema, configuredEntries, text, isSystemSchema);
    }
}
