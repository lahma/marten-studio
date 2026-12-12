using System.Text;
using System.Text.Json;

namespace DataStudio.Services.Json;

/// <summary>
/// The one-line preview a collapsed container shows in place of <c>{…}</c> and <c>[…]</c>: its first members, as a
/// browser's developer tools draw them - <c>{ id: "3f2a…", status: "shipped", lines: […], … }</c>.
/// </summary>
/// <remarks>
/// <para>
/// It is built only from the model the viewer already holds (the node's key, kind and <see cref="JsonViewNode.Display" />),
/// so it says nothing the expanded tree would not say and reads no JSON again. It looks at the direct children only, a nested
/// container is <c>{…}</c> or <c>[…]</c> and never opened, and it stops reading children once <see cref="Budget" /> characters
/// are built, so a ten-thousand-item array costs a handful of members and not ten thousand.
/// </para>
/// </remarks>
internal static class JsonPreview
{
    /// <summary>Once this many characters are built, no further member is read and the preview ends with <c>, … }</c>.</summary>
    public const int Budget = 160;

    /// <summary>A string or a number is cut at this many characters, with a <c>…</c>: the length of a GUID, so an id is whole.</summary>
    public const int StringLimit = 36;

    /// <summary>A key is cut at this many characters, with a <c>…</c>, so that one huge member name cannot spend the budget in a single read.</summary>
    public const int KeyLimit = 48;

    /// <summary>The preview of the container <paramref name="nodeId" />, or <see langword="null" /> when it is not a container.</summary>
    public static string? Build(JsonModel model, int nodeId) => Build(model, nodeId, out _);

    /// <summary>The preview of the container <paramref name="nodeId" />, and how many of its children it read to build it.</summary>
    /// <param name="model">The model the viewer holds.</param>
    /// <param name="nodeId">The container.</param>
    /// <param name="childrenRead">How many children were looked at, printed or left out.</param>
    /// <param name="omit">
    /// A member that this names is not printed and does not count against the budget (the viewer passes it for the root only). The count a
    /// row shows beside the preview is the container's own and still counts every member.
    /// </param>
    public static string? Build(JsonModel model, int nodeId, out int childrenRead, Func<JsonViewNode, bool>? omit = null)
    {
        childrenRead = 0;
        if (!model.HasNodes || nodeId < 0 || nodeId >= model.Nodes.Length)
        {
            return null;
        }

        var node = model.Nodes[nodeId];
        if (!node.IsContainer)
        {
            return null;
        }

        var isArray = node.Kind == JsonValueKind.Array;
        if (node.ChildCount == 0 || node.ChildStart < 0)
        {
            return isArray ? "[]" : "{}";
        }

        var text = new StringBuilder(Budget + 64);
        text.Append(isArray ? "[ " : "{ ");
        var printed = 0;

        for (var i = 0; i < node.ChildCount; i++)
        {
            var child = model.Nodes[node.ChildStart + i];
            childrenRead++;

            if (omit is not null && omit(child))
            {
                continue;
            }

            if (printed++ > 0)
            {
                text.Append(", ");
            }

            if (!isArray)
            {
                text.Append(Isolated(Cut(child.Key ?? string.Empty, KeyLimit))).Append(": ");
            }

            AppendValue(text, child);

            if (text.Length >= Budget && AnyLeft(model, node, i + 1, omit))
            {
                text.Append(isArray ? ", … ]" : ", … }");
                return text.ToString();
            }
        }

        if (printed == 0)
        {
            // Every member was left out: say that there is something, as a collapsed container always did.
            return isArray ? "[…]" : "{…}";
        }

        text.Append(isArray ? " ]" : " }");
        return text.ToString();
    }

    /// <summary>Whether a member from <paramref name="from" /> on would be printed: the first one that is not left out ends the look.</summary>
    private static bool AnyLeft(JsonModel model, JsonViewNode node, int from, Func<JsonViewNode, bool>? omit)
    {
        for (var j = from; j < node.ChildCount; j++)
        {
            if (omit is null || !omit(model.Nodes[node.ChildStart + j]))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendValue(StringBuilder text, JsonViewNode child)
    {
        switch (child.Kind)
        {
            case JsonValueKind.Object:
                text.Append(child.ChildCount == 0 ? "{}" : "{…}");
                break;
            case JsonValueKind.Array:
                text.Append(child.ChildCount == 0 ? "[]" : "[…]");
                break;
            case JsonValueKind.String:
                text.Append(Isolated("\"" + Cut(child.Display, StringLimit) + "\""));
                break;
            default:
                // A number is cut as a string is: a five-thousand-digit literal is valid JSON and would break the bound.
                text.Append(Cut(child.Display, StringLimit));
                break;
        }
    }

    /// <summary>First strong isolate, which opens a bidirectional run of its own.</summary>
    private const char FirstStrongIsolate = '\u2068';

    /// <summary>Pop directional isolate, which closes it.</summary>
    private const char PopIsolate = '\u2069';

    /// <summary>
    /// A key or a string wrapped in an isolate, so a right-to-left override inside it reverses nothing after it: the preview is one text run,
    /// where the expanded tree draws each key and value as an element of its own. Two kinds of character are taken out of the text first, because
    /// each would let the rest of the member out: the isolating controls (U+2066 to U+2069), or a stored <c>U+2069</c> would close the isolate early,
    /// and the characters of bidirectional class B, which end every isolate and embedding (UAX #9, rule X8: a paragraph separator), replaced by a space.
    /// </summary>
    private static string Isolated(string text) =>
        FirstStrongIsolate + Sanitized(text) + PopIsolate;

    /// <summary>
    /// The text without the isolating controls, and with each paragraph separator - U+000A, U+000D, U+001C, U+001D, U+001E, U+0085 and U+2029, all
    /// bidirectional class B - and U+2028 (the line separator, class WS) as a space. A line break shows as a space in the one-line preview already.
    /// </summary>
    private static string Sanitized(string text)
    {
        var clean = true;
        foreach (var c in text)
        {
            if (IsIsolateControl(c) || IsSeparator(c))
            {
                clean = false;
                break;
            }
        }

        if (clean)
        {
            return text;
        }

        var kept = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (IsIsolateControl(c))
            {
                continue;
            }

            kept.Append(IsSeparator(c) ? ' ' : c);
        }

        return kept.ToString();
    }

    private static bool IsIsolateControl(char c) => c is >= '\u2066' and <= '\u2069';

    private static bool IsSeparator(char c) =>
        c is '\n' or '\r' or '\u001C' or '\u001D' or '\u001E' or '\u0085' or '\u2028' or '\u2029';

    private static string Cut(string value, int limit) =>
        value.Length <= limit ? value : JsonModelBuilder.Cut(value, limit) + "…";
}
