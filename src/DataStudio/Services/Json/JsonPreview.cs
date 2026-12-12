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
                text.Append(Cut(child.Key ?? string.Empty, KeyLimit)).Append(": ");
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
                text.Append('"').Append(Cut(child.Display, StringLimit)).Append('"');
                break;
            default:
                text.Append(child.Display);
                break;
        }
    }

    private static string Cut(string value, int limit) =>
        value.Length <= limit ? value : JsonModelBuilder.Cut(value, limit) + "…";
}
