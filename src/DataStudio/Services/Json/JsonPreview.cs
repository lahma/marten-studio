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

    /// <summary>A string is cut at this many characters, with a <c>…</c>.</summary>
    public const int StringLimit = 32;

    /// <summary>A key is cut at this many characters, with a <c>…</c>, so that one huge member name cannot spend the budget in a single read.</summary>
    public const int KeyLimit = 48;

    /// <summary>The preview of the container <paramref name="nodeId" />, or <see langword="null" /> when it is not a container.</summary>
    public static string? Build(JsonModel model, int nodeId) => Build(model, nodeId, out _);

    /// <summary>The preview of the container <paramref name="nodeId" />, and how many of its children it read to build it.</summary>
    public static string? Build(JsonModel model, int nodeId, out int childrenRead)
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

        for (var i = 0; i < node.ChildCount; i++)
        {
            var child = model.Nodes[node.ChildStart + i];
            childrenRead++;

            if (i > 0)
            {
                text.Append(", ");
            }

            if (!isArray)
            {
                text.Append(Isolated(Cut(child.Key ?? string.Empty, KeyLimit))).Append(": ");
            }

            AppendValue(text, child);

            if (text.Length >= Budget && i < node.ChildCount - 1)
            {
                text.Append(isArray ? ", … ]" : ", … }");
                return text.ToString();
            }
        }

        text.Append(isArray ? " ]" : " }");
        return text.ToString();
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
    /// where the expanded tree draws each key and value as an element of its own. The isolating controls (U+2066 to U+2069) are dropped from
    /// the text first, or a stored <c>U+2069</c> would close the isolate early and let the rest of the member out.
    /// </summary>
    private static string Isolated(string text) =>
        FirstStrongIsolate + StripIsolates(text) + PopIsolate;

    private static string StripIsolates(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('\u2066', '\u2069') < 0)
        {
            return text;
        }

        var kept = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is < '\u2066' or > '\u2069')
            {
                kept.Append(c);
            }
        }

        return kept.ToString();
    }

    private static string Cut(string value, int limit) =>
        value.Length <= limit ? value : JsonModelBuilder.Cut(value, limit) + "…";
}
