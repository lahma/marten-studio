using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Counts the standing paragraphs of every component in <c>src/</c>, so that prose can only leave the pages.
/// </summary>
/// <remarks>
/// <para>
/// D55 (<c>docs/maintainers/ui.md</c>) allows a page one line of standing text: its explanations go in an
/// <c>About</c>, closed until asked for, and a note about one control in an <c>InfoHint</c>. A <c>&lt;p&gt;</c> is
/// standing text unless it sits inside one of those, inside a dialog, inside an empty state (an element with the
/// class <c>ms-empty</c>), or is itself an empty state's title or description. This test counts the ones that are,
/// per <c>.razor</c> file, with Razor comments and the <c>@code</c> block removed first, and pins the counts in a
/// Verify baseline, one line per file and a last line with the total.
/// </para>
/// <para>
/// The counts only fall. A converting packet moves a page's prose into its <c>About</c> or an <c>InfoHint</c>,
/// runs this test, reads the received file, accepts the lower baseline and lowers <see cref="Ceiling" /> to the
/// new total. A reviewer refuses a rise unless the paragraph is one of D55's notices that stay visible.
/// </para>
/// <para>
/// The walk is over tags with a stack, as <see cref="TablesAreScrollableTests" />'s is: Razor will not compile
/// unbalanced markup, which is what makes that sound. A self-closing component tag opens nothing.
/// </para>
/// </remarks>
public class StandingProseTests
{
    /// <summary>
    /// The most standing paragraphs the studio may have. Each converting packet lowers it to the new total; a
    /// number in the baseline only falls. The one rise: 3 for the Kafka Search, live tail and Related records pages'
    /// pending-change line ("The result below is of the earlier search."), a D55 notice that stays visible because it
    /// changes how to read what is on screen.
    /// </summary>
    private const int Ceiling = 672;

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source",
        "track", "wbr",
    };

    /// <summary>Elements whose paragraphs are not standing text.</summary>
    private static readonly HashSet<string> ExemptElements = new(StringComparer.Ordinal)
    {
        "About", "InfoHint", "ModalDialog", "ConfirmDialog",
    };

    private static readonly Regex Tag = new(
        @"<(?<close>/?)(?<name>[A-Za-z][A-Za-z0-9._:-]*)(?<attributes>(?:""[^""]*""|'[^']*'|[^>""'])*)(?<selfClose>/?)>",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ClassAttribute = new(
        @"\bclass\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex RazorComment = new(@"@\*.*?\*@", RegexOptions.Compiled | RegexOptions.Singleline, TimeSpan.FromSeconds(5));
    private static readonly Regex HtmlComment = new(@"<!--.*?-->", RegexOptions.Compiled | RegexOptions.Singleline, TimeSpan.FromSeconds(5));
    private static readonly Regex CodeBlock = new(@"@code\s*\{", RegexOptions.Compiled, TimeSpan.FromSeconds(5));

    [Fact]
    public Task The_standing_paragraphs_of_each_component_are_pinned()
    {
        (string Report, int Total) result = Snapshot();

        return Verify(result.Report, extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("StandingProseTests");
    }

    [Fact]
    public void The_standing_paragraphs_do_not_exceed_the_ceiling()
    {
        Snapshot().Total.Should().BeLessThanOrEqualTo(Ceiling,
            "prose only leaves the pages: move the paragraph into an About or an InfoHint, or lower the ceiling with the packet that did");
    }

    /// <summary>The anti-vacuity check: the counter counts a paragraph, and exempts the places D55 allows one.</summary>
    [Theory]
    [InlineData("<p>text</p>", 1)]
    [InlineData("<p class=\"ms-note\">text</p><p>more</p>", 2)]
    [InlineData("<About><p>text</p></About>", 0)]
    [InlineData("<InfoHint Label=\"x\"><p>text</p></InfoHint>", 0)]
    [InlineData("<ConfirmDialog Title=\"x\"><p>text</p></ConfirmDialog>", 0)]
    [InlineData("<ModalDialog Title=\"x\"><p>text</p></ModalDialog>", 0)]
    [InlineData("<div class=\"ms-empty ms-query-empty\"><p>text</p></div>", 0)]
    [InlineData("<p class=\"ms-empty-title\">text</p>", 0)]
    [InlineData("<p class=\"ms-empty-description\">text</p>", 0)]
    [InlineData("@* <p>text</p> *@", 0)]
    [InlineData("<!-- <p>text</p> -->", 0)]
    [InlineData("<p>kept</p>\n@code {\n    private string x = \"<p>no</p>\";\n    void F() { if (true) { } }\n}\n", 1)]
    [InlineData("<pre>text</pre><svg><path d=\"M0\" /></svg><progress></progress><param name=\"x\"><picture></picture>", 0)]
    // A self-closing component opens nothing, so the paragraph after it is not inside it.
    [InlineData("<InfoHint Label=\"x\" /><p>text</p>", 1)]
    // The exemption ends with the element.
    [InlineData("<About><p>a</p></About><p>b</p>", 1)]
    // A paragraph deeper in an exempt element is still exempt.
    [InlineData("<div class=\"ms-empty\"><div><p>a</p></div></div><p>b</p>", 1)]
    public void The_counter_counts_a_standing_paragraph_and_exempts_the_allowed_places(string markup, int expected)
    {
        CountStandingParagraphs(markup).Should().Be(expected);
    }

    /// <summary>The real scan walks the tree, so the baseline is not an empty one.</summary>
    [Fact]
    public void The_scan_of_the_real_tree_sees_the_components()
    {
        string[] files = RazorFiles();

        files.Length.Should().BeGreaterThan(100, "the studio ships hundreds of components");
        Snapshot().Total.Should().BeGreaterThan(0, "the studio has standing paragraphs today; counting none means the walk stopped seeing them");
    }

    private static string[] RazorFiles() =>
        [.. SourceScanner.ShippedSourceFiles().Where(x => x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))];

    private static (string Report, int Total) Snapshot()
    {
        List<(string Path, int Count)> counts = [];

        foreach (string file in RazorFiles())
        {
            int count = CountStandingParagraphs(File.ReadAllText(file));
            if (count > 0)
            {
                counts.Add((SourceScanner.Relative(file), count));
            }
        }

        counts.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));

        int total = counts.Sum(static x => x.Count);
        string report = string.Concat(counts.Select(static x => x.Path + ": " + x.Count + "\n")) + "total: " + total + "\n";

        return (report, total);
    }

    /// <summary>How many <c>&lt;p&gt;</c> start tags of this markup are standing text.</summary>
    /// <param name="markup">A <c>.razor</c> file's text.</param>
    /// <returns>The count.</returns>
    private static int CountStandingParagraphs(string markup)
    {
        string source = RemoveCodeBlocks(HtmlComment.Replace(RazorComment.Replace(markup, string.Empty), string.Empty));

        int count = 0;
        List<(string Name, bool Exempt)> open = [];

        foreach (Match tag in Tag.Matches(source))
        {
            string name = tag.Groups["name"].Value;

            if (tag.Groups["close"].Value.Length > 0)
            {
                // Pop back to the matching name; a mismatch means the walk lost the thread, and leaving the
                // stack alone can only exempt a paragraph, never count one that is exempt.
                int index = open.FindLastIndex(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    open.RemoveRange(index, open.Count - index);
                }

                continue;
            }

            string attributes = tag.Groups["attributes"].Value;
            // The attribute part is greedy and takes the slash of "/>", so the slash is read from its end.
            bool selfClosing = attributes.EndsWith('/') || VoidElements.Contains(name);
            bool exemptByClass = HasClassToken(attributes, "ms-empty");

            if (string.Equals(name, "p", StringComparison.OrdinalIgnoreCase)
                && !open.Exists(static x => x.Exempt)
                && !exemptByClass
                && !HasClassToken(attributes, "ms-empty-title")
                && !HasClassToken(attributes, "ms-empty-description"))
            {
                count++;
            }

            if (!selfClosing)
            {
                open.Add((name, ExemptElements.Contains(name) || exemptByClass));
            }
        }

        return count;
    }

    /// <summary>
    /// Removes each <c>@code { ... }</c> block, found by matching braces over a copy with its comments and
    /// string literals blanked, so a brace in a string does not end the block early.
    /// </summary>
    private static string RemoveCodeBlocks(string source)
    {
        while (true)
        {
            Match start = CodeBlock.Match(source);
            if (!start.Success)
            {
                return source;
            }

            int open = start.Index + start.Length - 1;
            string blanked = SourceScanner.StripCommentsAndStrings(source[open..]);
            int depth = 0;
            int end = source.Length;

            for (int i = 0; i < blanked.Length; i++)
            {
                if (blanked[i] == '{')
                {
                    depth++;
                }
                else if (blanked[i] == '}' && --depth == 0)
                {
                    end = open + i + 1;
                    break;
                }
            }

            source = source[..start.Index] + source[end..];
        }
    }

    private static bool HasClassToken(string attributes, string token)
    {
        Match match = ClassAttribute.Match(attributes);

        return match.Success
            && match.Groups["value"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal);
    }
}
