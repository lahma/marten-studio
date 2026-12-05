namespace DataStudio.StoreKit.Services;

/// <summary>How the pages name a store: written once, so the Overview and the Stores page agree.</summary>
internal static class StoreNaming
{
    /// <summary>
    /// Whether a store's key is drawn beside its display name: only when it reads differently, ignoring case. A store called "Default" under the key "default" would read twice.
    /// </summary>
    /// <param name="displayName">What a person reads.</param>
    /// <param name="key">The store's registered key.</param>
    public static bool ShowsKeyBesideName(string displayName, string key) =>
        !string.Equals(displayName, key, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What ends a tenancy's words before a second sentence follows: a full stop and a space, or a space alone where the words already end in one. A module's words are phrases
    /// ("A database per tenant, configured") and none ends in a full stop, but a host's own tenancy name could.
    /// </summary>
    /// <param name="words">The first sentence.</param>
    public static string SentenceEnd(string words) =>
        words.EndsWith('.') ? " " : ". ";
}
