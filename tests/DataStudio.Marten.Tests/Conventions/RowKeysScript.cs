using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The keys the shell's <c>martenStudio.rowKeys</c> listener (studio.js) answers to, spelled as the shortcut sheet spells them (#205).
/// </summary>
/// <remarks>
/// The convention tests read a Razor handler's key literals but, by design, a script's keys only from its <c>enhance*</c> functions,
/// so the row grids' arrow, Home, End and Space keys - handled in one document-level listener - would be invisible to them. This reads
/// that listener: every <c>event.key === "…"</c> literal and the names in its <c>moves</c> array. A row group on the sheet lists the
/// Razor handler's keys plus these, both ways. It also refuses a listener that no longer keeps the four moving keys from the circuit - on the document, in the
/// capture phase, with <c>stopPropagation</c> in the branch that moves the row - which <c>RowKeysScriptTests</c> proves on mutated copies of the real script. Linked into the SQLite suite, which holds the same assertion for its own sheet
/// (the Marten suite cannot reference the SQLite module).
/// </remarks>
internal static class RowKeysScript
{
    /// <summary>How a handler or a script spells a key and how the sheet does; the one copy the convention tests share.</summary>
    internal static readonly Dictionary<string, string> Spelling = new(StringComparer.Ordinal)
    {
        ["ArrowUp"] = "↑",
        ["ArrowDown"] = "↓",
        ["ArrowLeft"] = "←",
        ["ArrowRight"] = "→",
        ["Escape"] = "Esc",
        [" "] = "Space",
        ["Spacebar"] = "Space",
    };

    /// <summary>
    /// The key names a Razor handler compares against (the literals of its body: one character, or one capitalised word), as the sheet spells them. For the suites that cannot link the Marten suite's convention test.
    /// </summary>
    public static HashSet<string> HandlerKeys(string relativeFile, string signature)
    {
        string text = File.ReadAllText(RepositoryRoot.Combine(relativeFile.Split('/'))).Replace("\r\n", "\n", StringComparison.Ordinal);
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        int end = start < 0 ? -1 : text.IndexOf("\n    }\n", start, StringComparison.Ordinal);

        if (start < 0 || end <= start)
        {
            throw new InvalidOperationException($"{relativeFile} should still contain '{signature}'.");
        }

        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach (Match literal in Regex.Matches(text[start..end], "\"((?:[^\"\\\\]|\\\\.)*)\""))
        {
            string value = literal.Groups[1].Value;

            if (value.Length == 1 || Regex.IsMatch(value, "^[A-Z][A-Za-z]+$"))
            {
                keys.Add(Spelling.GetValueOrDefault(value, value));
            }
        }

        return keys;
    }

    /// <summary>The text of the shell's script, as the tests read it (LF).</summary>
    public static string Script() =>
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "js", "studio.js")).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The keys the listener handles, as the sheet spells them.</summary>
    public static HashSet<string> Keys() => Keys(Script());

    /// <summary>The keys the listener of <paramref name="script" /> handles, as the sheet spells them; it throws, naming what is wrong, when the listener is no longer shaped as the circuit's traffic needs.</summary>
    /// <param name="script">The text of <c>studio.js</c>, or a copy of it that a test has mutated.</param>
    public static HashSet<string> Keys(string script)
    {
        int start = script.IndexOf("window.martenStudio.rowKeys = ", StringComparison.Ordinal);
        int end = script.IndexOf("window.martenStudio.icicleKeys = ", StringComparison.Ordinal);

        if (start < 0 || end <= start)
        {
            throw new InvalidOperationException("studio.js should still define martenStudio.rowKeys, before martenStudio.icicleKeys.");
        }

        string listener = script[start..end];
        CheckSendsNothingToTheCircuit(listener);

        HashSet<string> keys = new(StringComparer.Ordinal);
        HashSet<string> dispatched = new(StringComparer.Ordinal);

        foreach (Match literal in Regex.Matches(listener, "event\\.key\\s*[!=]==\\s*\"([^\"]*)\""))
        {
            string key = Spelling.GetValueOrDefault(literal.Groups[1].Value, literal.Groups[1].Value);
            keys.Add(key);

            if (key != "Space")
            {
                dispatched.Add(key);
            }
        }

        HashSet<string> listedMoves = new(StringComparer.Ordinal);
        Match moves = Regex.Match(listener, "const moves = \\[([^\\]]*)\\]");

        if (!moves.Success)
        {
            throw new InvalidOperationException("martenStudio.rowKeys should still list the keys that move between rows in `const moves = [...]`.");
        }

        foreach (Match literal in Regex.Matches(moves.Groups[1].Value, "\"([^\"]*)\""))
        {
            string key = Spelling.GetValueOrDefault(literal.Groups[1].Value, literal.Groups[1].Value);
            keys.Add(key);
            listedMoves.Add(key);
        }

        // The keys the listener lets through (`moves`) and the keys it acts on are one list: a key removed from either alone is a mistake.
        if (!listedMoves.SetEquals(dispatched))
        {
            throw new InvalidOperationException(
                $"martenStudio.rowKeys lets through [{string.Join(", ", listedMoves.Order())}] and acts on [{string.Join(", ", dispatched.Order())}]; they should be the same keys.");
        }

        return keys;
    }

    /// <summary>
    /// The four moving keys never reach the circuit: Blazor listens on the document in the bubble phase, so a listener on the document in the capture phase runs first
    /// whatever order the scripts registered in, and stopping the event there keeps it from Blazor. Each condition has a message of its own, and a test that mutates the
    /// real script to break it (<c>RowKeysScriptTests</c>).
    /// </summary>
    private static void CheckSendsNothingToTheCircuit(string listener)
    {
        if (!Regex.IsMatch(listener, "(?<![.\\w])document\\.addEventListener\\(\\s*\"keydown\""))
        {
            throw new InvalidOperationException(
                "martenStudio.rowKeys should listen for keydown on the document (`document.addEventListener(\"keydown\", …, true)`): a listener on the window also starves the other document capture listeners.");
        }

        if (!Regex.IsMatch(listener, "\\}\\s*,\\s*true\\s*\\)\\s*;\\s*return\\s*\\{\\s*\\}\\s*;"))
        {
            throw new InvalidOperationException(
                "martenStudio.rowKeys should register its keydown listener in the capture phase (`}, true);`): Blazor listens on the document in the bubble phase, so a bubble listener is registration order again.");
        }

        int stop = listener.IndexOf("event.stopPropagation()", StringComparison.Ordinal);

        if (stop < 0)
        {
            throw new InvalidOperationException(
                "martenStudio.rowKeys should call event.stopPropagation() for the keys it moves with, so that they do not reach the circuit.");
        }

        // The move branch is what follows the Space branch and the modifier check: a stop before them stops Space (which the Razor handler toggles on) or a modified key (the browser's own).
        int modifiers = listener.IndexOf("event.shiftKey", StringComparison.Ordinal);

        if (modifiers < 0 || stop < modifiers)
        {
            throw new InvalidOperationException(
                "martenStudio.rowKeys should call event.stopPropagation() in the branch that moves the row, after the Space branch and the modifier check: Space, and a key with a modifier down, must reach Blazor.");
        }
    }
}
