namespace DataStudio.Database.Services.Settings;

/// <summary>
/// The bounds every module and engine puts on the statement timeout and the health interval, as predicates and the sentences that refuse them - declared once,
/// in the core, because the diagnostics engine (which has no kit) and the modules refuse the same values in the same words, in their own options type's name.
/// </summary>
internal static class DatabaseOptionsBounds
{
    /// <summary>Whether <paramref name="timeout" /> is a statement timeout the studio accepts.</summary>
    /// <param name="timeout">The option's value.</param>
    public static bool IsQueryTimeout(TimeSpan timeout) => timeout >= TimeSpan.FromSeconds(1) && timeout <= TimeSpan.FromMinutes(10);

    /// <summary>The refusal of a query timeout out of bounds.</summary>
    /// <param name="optionsType">The options type's name, as a host's registration spells it.</param>
    public static string QueryTimeoutMessage(string optionsType) => optionsType + ".QueryTimeout must be between one second and ten minutes";

    /// <summary>Whether <paramref name="interval" /> is a health interval the studio accepts.</summary>
    /// <param name="interval">The option's value.</param>
    public static bool IsHealthInterval(TimeSpan interval) => interval >= TimeSpan.FromSeconds(15) && interval <= TimeSpan.FromHours(1);

    /// <summary>The refusal of a health interval out of bounds.</summary>
    /// <param name="optionsType">The options type's name, as a host's registration spells it.</param>
    /// <param name="why">What a shorter interval would cost on this engine, in the module's own words.</param>
    public static string HealthIntervalMessage(string optionsType, string why) =>
        optionsType + ".HealthInterval must be between fifteen seconds and one hour: " + why;

    /// <summary>
    /// The interval a sweep runs at: the configured one, but never more often than the studio refreshes a page
    /// (<c>IHealthSettings.EffectiveHealthInterval</c>).
    /// </summary>
    /// <param name="configured">The module's <c>HealthInterval</c>.</param>
    /// <param name="refresh">The shell's <c>RefreshInterval</c>.</param>
    public static TimeSpan EffectiveHealthInterval(TimeSpan configured, TimeSpan refresh) => configured >= refresh ? configured : refresh;
}
