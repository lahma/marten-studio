namespace DataStudio.Database.Services.Database;

/// <summary>
/// How a page shows another program's statement text once it is what this visitor may see of it: no longer than <see cref="DisplayCharacters" />, and saying when it
/// is not all of it. What is masked or withheld before that is each engine's own rule.
/// </summary>
internal static class StatementCap
{
    /// <summary>The most characters of one statement a page shows.</summary>
    public const int DisplayCharacters = 2000;

    /// <summary>What a cut text ends with.</summary>
    public const string Cut = " …";

    /// <summary>What says that a text is cut.</summary>
    public const string CutNote = "Cut: only the start of the statement is shown.";

    /// <summary>The text shown, and the note under it when it is not all of it.</summary>
    /// <param name="text">The text, masked already.</param>
    /// <param name="truncated">Whether the server or the read cut it before this.</param>
    /// <param name="characters">The most characters shown.</param>
    public static (string Text, string? Note) Show(string text, bool truncated, int characters)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characters);

        bool capped = text.Length > characters;

        if (capped)
        {
            text = text[..SafeCut(text, characters)];
        }

        return truncated || capped ? (text.TrimEnd() + Cut, CutNote) : (text, null);
    }

    /// <summary>A cut point at or before <paramref name="limit" /> that does not split the mask token.</summary>
    /// <param name="text">The text.</param>
    /// <param name="limit">The most characters kept.</param>
    public static int SafeCut(string text, int limit)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (limit >= text.Length)
        {
            return text.Length;
        }

        // Only a token that starts before the limit and ends after it can be split by it.
        int from = Math.Max(0, limit - WithheldNames.Token.Length + 1);
        int token = text.IndexOf(WithheldNames.Token, from, StringComparison.Ordinal);

        return token >= 0 && token < limit && token + WithheldNames.Token.Length > limit ? token : limit;
    }
}
