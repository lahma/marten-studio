using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's words: every sentence the shared studio says in the module's own (<see cref="DatabaseText" />). The pages the module brings are the SQLite module's, so the words
/// are SQLite's, spelled with this module's options type and the name of its store policy, which is what a host reads to set an option.
/// </summary>
/// <remarks>
/// The actor of a sentence is Data Studio, never a module, and no sentence names another module's product or driver (<c>ProductNamesTests</c>, <c>FisherWordsTests</c>).
/// </remarks>
internal static class FisherText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsName = "FisherOptions";

    /// <summary>The name of the option that holds the policy which decides which store a visitor may reach.</summary>
    public const string ScopePolicyOptionName = "StoreAuthorizationPolicy";

    /// <summary>The Fisher module's words: the one instance.</summary>
    public static DatabaseText Instance { get; } = SqliteText.Create(OptionsName, ScopePolicyOptionName);
}
