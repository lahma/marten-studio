using System.Text;
using System.Text.RegularExpressions;

using AngleSharp.Dom;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>A page's text much as a browser lays it out: what is inline runs on, and every block is a line of its own.</summary>
internal static partial class PageText
{
    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "br", "caption", "dd", "details", "dialog", "div", "dl", "dt", "figure", "footer", "h1", "h2", "h3", "h4", "h5",
        "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul",
    };

    /// <summary>Fails on two sentences with nothing between them: Razor drops the space around a code block and between the turns of a loop.</summary>
    public static void AssertSentencesApart(IEnumerable<INode> nodes)
    {
        StringBuilder text = new();

        foreach (INode node in nodes)
        {
            Append(text, node);
        }

        // A property of an options class is written with a full stop and no space, as C# writes it.
        string prose = OptionName().Replace(text.ToString(), "an option");

        Joined().Matches(prose).Select(x => prose[Math.Max(0, x.Index - 40)..Math.Min(prose.Length, x.Index + 40)]).Should().BeEmpty();
    }

    private static void Append(StringBuilder text, INode node)
    {
        if (node is IText words)
        {
            text.Append(words.Data);
            return;
        }

        bool block = node is IElement element && Blocks.Contains(element.LocalName);

        if (block)
        {
            text.Append('\n');
        }

        foreach (INode child in node.ChildNodes)
        {
            Append(text, child);
        }

        if (block)
        {
            text.Append('\n');
        }
    }

    [GeneratedRegex(@"[a-z)]\.[A-Z]")]
    private static partial Regex Joined();

    [GeneratedRegex(@"\b\w*(Options|Capabilities)(\.\w+)+")]
    private static partial Regex OptionName();
}
