using AngleSharp.Dom;

namespace DataStudio.Marten.Tests.Support;

/// <summary>
/// The tone a component gave a chip (#207): the <c>ms-chip-</c> classes that are a tone, spelt as the stylesheet spells them. A tone chosen by data is a class the markup
/// builds, so a component test names the tone of each state it renders; the hook class (<c>ms-drift-badge-ok</c>) has no rule and says nothing about the colour. Linked into
/// every suite that renders a chip whose tone is chosen by data.
/// </summary>
internal static class ChipTones
{
    private static readonly string[] Tones = ["success", "warning", "danger", "info", "executing", "accent"];

    /// <summary>The tones of <paramref name="element" />, sorted and joined with a comma: empty when it has none, so "no tone" is a value a test can assert.</summary>
    public static string Of(IElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        return string.Join(',', element.ClassList
            .Where(static x => x.StartsWith("ms-chip-", StringComparison.Ordinal) && Tones.Contains(x["ms-chip-".Length..], StringComparer.Ordinal))
            .Select(static x => x["ms-chip-".Length..])
            .Order(StringComparer.Ordinal));
    }
}
