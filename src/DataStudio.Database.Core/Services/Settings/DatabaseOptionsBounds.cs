namespace DataStudio.Database.Services.Settings;

/// <summary>
/// The bound every module and engine puts on the statement timeout, as a predicate and the sentence that refuses it - declared once, in the core, because the
/// diagnostics engine (which has no kit) and the database kit's validation both refuse the same value in the same words, in their own options type's name.
/// </summary>
internal static class DatabaseOptionsBounds
{
    /// <summary>Whether <paramref name="timeout" /> is a statement timeout the studio accepts.</summary>
    /// <param name="timeout">The option's value.</param>
    public static bool IsQueryTimeout(TimeSpan timeout) => timeout >= TimeSpan.FromSeconds(1) && timeout <= TimeSpan.FromMinutes(10);

    /// <summary>The refusal of a query timeout out of bounds.</summary>
    /// <param name="optionsType">The options type's name, as a host's registration spells it.</param>
    public static string QueryTimeoutMessage(string optionsType) => optionsType + ".QueryTimeout must be between one second and ten minutes";
}
