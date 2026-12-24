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
/// per <c>.razor</c> file, with Razor comments removed first, and pins the counts in a baseline, one line per
/// file and a last line with the total.
/// </para>
/// <para>
/// A <c>@code</c> block is read for the markup it holds, as the markup around it is: a paragraph in a render fragment
/// (<c>RenderFragment F() =&gt; @&lt;div&gt;…&lt;/div&gt;;</c>, <c>__builder =&gt; { &lt;p&gt;…&lt;/p&gt; }</c>) is standing text as much as
/// one in the page's own markup, with the same exemptions. Code is not markup, so a tag opens markup in a block only
/// where Razor's transition puts one: after a <c>{</c>, <c>}</c>, <c>;</c>, <c>&gt;</c> or an <c>@</c>, never straight after an
/// identifier (a generic's <c>&lt;</c>), a quote (a string that holds markup) or a comment's text.
/// </para>
/// <para>
/// Detail on request is not standing text, written where it is or elsewhere: a paragraph inside a <c>FindingRow</c> or a
/// <c>Collapsible</c> is exempt, and so is markup in a member of the <c>@code</c> block that the file passes to its page header's
/// <c>About</c> or draws inside one of those two (<c>About="@AboutFragment()"</c>, <c>@Detail(x)</c> in a <c>FindingRow</c>'s body).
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
    /// number in the baseline only falls.
    /// </summary>
    /// <remarks>
    /// Raised from 683 by one, a named change: the Wolverine module's Message stores page draws the notice that its last refresh failed as one <c>&lt;p&gt;</c>, as the Kafka pages draw theirs
    /// (<c>KafkaTopicsBody</c>), because D55 rule 4 keeps a notice that changes how to read the screen (here: what is shown is not the latest) visible, as one sentence. The counter is unchanged.
    /// </remarks>
    /// <remarks>
    /// Raised to 690, a named change: the Firebird module's overview, Connection, Monitoring and Storage pages are new, and hold three standing paragraphs, three, five and six. Each is a
    /// notice that changes how to read the screen (D55 rule 4: a refusal, a value the login may not read, a list that was cut, how old the selectivities are, that database triggers run),
    /// the transaction numbers in words with what to do about them, or the line that says when the page read. Their explanations are in an <c>About</c> or an <c>InfoHint</c>.
    /// </remarks>
    private const int Ceiling = 690;

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source",
        "track", "wbr",
    };

    /// <summary>Elements whose paragraphs are not standing text.</summary>
    private static readonly HashSet<string> ExemptElements = new(StringComparer.Ordinal)
    {
        "About", "InfoHint", "ModalDialog", "ConfirmDialog", "dialog", "FindingRow", "Collapsible",
        // The second fragment of HealthReportView's About: what depends on the report, drawn in the same disclosure.
        "ReportAbout",
    };

    /// <summary>Elements whose body is detail on request, closed until the visitor opens it: a member written in <c>@code</c> and drawn inside one is exempt as the element is.</summary>
    private static readonly HashSet<string> FoldedElements = new(StringComparer.Ordinal) { "FindingRow", "Collapsible" };

    private static readonly Regex AboutAttribute = new(
        @"\bAbout\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Identifier = new(@"[A-Za-z_]\w*", RegexOptions.Compiled, TimeSpan.FromSeconds(5));

    private static readonly Regex RazorReference = new(
        @"@(?:\((?<expression>[^)]*)\)|(?<name>[A-Za-z_]\w*))",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    /// <summary>A line that starts a member of an <c>@code</c> block: at the block's own indent, and not a comment, an attribute or a brace.</summary>
    private static readonly Regex Declaration = new(
        @"^    (?![\s/\[}{])[^\n]*",
        RegexOptions.Compiled | RegexOptions.Multiline,
        TimeSpan.FromSeconds(5));

    /// <summary>A member of an <c>@code</c> block, read from its <see cref="Declaration" /> line: its name is what the rest of the file calls it.</summary>
    private static readonly Regex Member = new(
        @"^    (?![\s/\[}{])(?:[^\n;={}()]*?\s)?(?<name>[A-Za-z_]\w*)\s*(?:\(|=>|=|\{|;|$)",
        RegexOptions.Compiled | RegexOptions.Multiline,
        TimeSpan.FromSeconds(5));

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
    public void The_standing_paragraphs_of_each_component_are_pinned()
    {
        (string Report, int Total) result = Snapshot();

        Baseline.Verify("Verify/StandingProseTests.txt", result.Report);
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
    [InlineData("<dialog id=\"x\"><div><p>text</p></div></dialog>", 0)]
    [InlineData("<div class=\"ms-empty ms-query-empty\"><p>text</p></div>", 0)]
    [InlineData("<p class=\"ms-empty-title\">text</p>", 0)]
    [InlineData("<p class=\"ms-empty-description\">text</p>", 0)]
    [InlineData("@* <p>text</p> *@", 0)]
    [InlineData("<!-- <p>text</p> -->", 0)]
    [InlineData("<p>kept</p>\n@code {\n    private string x = \"<p>no</p>\";\n    void F() { if (true) { } }\n}\n", 1)]
    // A render fragment written in @code is markup too (its generics, its strings and its comments are not).
    [InlineData("@code {\n    RenderFragment F() => @<div><p>text</p></div>;\n}\n", 1)]
    [InlineData("@code {\n    RenderFragment F() => __builder =>\n    {\n        <p>a</p>\n        <p>b</p>\n    };\n}\n", 2)]
    [InlineData("@code {\n    RenderFragment F() => @<About><p>text</p></About>;\n}\n", 0)]
    [InlineData("@code {\n    RenderFragment F() => @<div class=\"ms-empty\"><p>text</p></div>;\n}\n", 0)]
    [InlineData("@code {\n    RenderFragment F() => @<ConfirmDialog Title=\"x\"><p>text</p></ConfirmDialog>;\n}\n", 0)]
    [InlineData("@code {\n    RenderFragment F() => @<About><p>a</p></About>;\n    RenderFragment G() => @<p>b</p>;\n}\n", 1)]
    [InlineData("@code {\n    private List<string> x = new(); // <p>no</p>\n    private string y = \"<p>no</p>\";\n    private Func<Task> z;\n}\n", 0)]
    [InlineData("<p>a</p>\n@code {\n    RenderFragment F() => @<p>b</p>;\n}\n", 2)]
    // Detail on request: a folded element's body, and a member the page header's About or such an element draws.
    [InlineData("<FindingRow Severity=\"info\"><p>text</p></FindingRow><p>b</p>", 1)]
    [InlineData("<Collapsible Title=\"x\" RememberKey=\"k\"><p>text</p></Collapsible><p>b</p>", 1)]
    [InlineData("@code {\n    RenderFragment F() => @<FindingRow Severity=\"info\"><p>text</p></FindingRow>;\n}\n", 0)]
    [InlineData("@code {\n    RenderFragment F() => @<Collapsible Title=\"x\" RememberKey=\"k\"><p>text</p></Collapsible>;\n}\n", 0)]
    [InlineData("<PageHeader Title=\"x\" About=\"@AboutFragment()\" />\n@code {\n    RenderFragment AboutFragment() => @<p>text</p>;\n}\n", 0)]
    [InlineData("<PageHeader Title=\"x\" About=\"@(tab == 1 ? DriftAbout : null)\" />\n@code {\n    private RenderFragment DriftAbout => @<div><p>a</p><p>b</p></div>;\n    private RenderFragment Other => @<p>c</p>;\n}\n", 1)]
    [InlineData("<Collapsible Title=\"x\" RememberKey=\"k\">@Detail(1)</Collapsible>\n@code {\n    RenderFragment Detail(int n) => @<p>text</p>;\n    RenderFragment Plain() => @<p>b</p>;\n}\n", 1)]
    // A fold's attributes are drawn in its summary line, which shows while it is closed: only its body is detail.
    [InlineData("<FindingRow Severity=\"info\" Trailing=\"@Chips\">@Body</FindingRow>\n@code {\n    RenderFragment Chips => @<p>a</p>;\n    RenderFragment Body => @<p>b</p>;\n    RenderFragment Else => @<p>c</p>;\n}\n", 2)]
    // A member drawn inside a fold and outside it is standing text where it stands.
    [InlineData("<Collapsible Title=\"x\" RememberKey=\"k\">@Note()</Collapsible>\n@Note()\n@code {\n    RenderFragment Note() => @<p>text</p>;\n}\n", 1)]
    [InlineData("<PageHeader Title=\"x\" About=\"@Note()\" />\n@Note()\n@code {\n    RenderFragment Note() => @<p>text</p>;\n}\n", 1)]
    // A declaration the scanner cannot read (a tuple in its type) is not the member above it.
    [InlineData("<PageHeader Title=\"x\" About=\"@AboutFragment()\" />\n@code {\n    RenderFragment AboutFragment() => @<p>a</p>;\n    RenderFragment<(int A, string B)> Table => data => @<p>b</p>;\n}\n", 1)]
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
        string source = HtmlComment.Replace(RazorComment.Replace(markup, string.Empty), string.Empty);
        (string outside, List<string> blocks) = SplitCodeBlocks(source);

        HashSet<string> exemptMembers = MembersDrawnInDetail(outside);

        return CountIn(outside, inCode: false, exemptMembers) + blocks.Sum(block => CountIn(block, inCode: true, exemptMembers));
    }

    /// <summary>
    /// The names a file passes to its page header's <c>About</c> (<c>About="@Fragment()"</c>) and draws inside the body of a <c>FindingRow</c> or a
    /// <c>Collapsible</c> (<c>@Detail(x)</c>), and draws nowhere else: a member of the <c>@code</c> block that has one of them is that element's own
    /// content, written elsewhere, and its paragraphs are exempt as the element's are. Only a fold's body is detail: what its attributes
    /// reference (<c>Trailing</c>, <c>Summary</c>, <c>Heading</c>) is drawn in its summary line, which shows while it is closed, and a name the
    /// file also draws outside every fold body and every <c>About</c> is standing text where it stands.
    /// </summary>
    private static HashSet<string> MembersDrawnInDetail(string markup)
    {
        HashSet<string> detail = new(StringComparer.Ordinal);

        foreach (Match about in AboutAttribute.Matches(markup))
        {
            foreach (Match identifier in Identifier.Matches(about.Groups["value"].Value))
            {
                detail.Add(identifier.Value);
            }
        }

        bool[] inBody = new bool[markup.Length];
        List<(string Name, int Start)> open = [];

        foreach (Match tag in Tag.Matches(markup))
        {
            string name = tag.Groups["name"].Value;

            if (!FoldedElements.Contains(name))
            {
                continue;
            }

            if (tag.Groups["close"].Value.Length > 0)
            {
                int index = open.FindLastIndex(x => x.Name == name);
                if (index >= 0)
                {
                    int start = open[index].Start;
                    AddReferences(detail, markup[start..tag.Index]);
                    Array.Fill(inBody, true, start, tag.Index - start);
                    open.RemoveRange(index, open.Count - index);
                }

                continue;
            }

            if (!tag.Groups["attributes"].Value.EndsWith('/'))
            {
                open.Add((name, tag.Index + tag.Length));
            }
        }

        System.Text.StringBuilder standing = new(markup.Length);
        for (int i = 0; i < markup.Length; i++)
        {
            if (!inBody[i])
            {
                standing.Append(markup[i]);
            }
        }

        HashSet<string> drawnStanding = new(StringComparer.Ordinal);
        AddReferences(drawnStanding, AboutAttribute.Replace(standing.ToString(), string.Empty));
        detail.ExceptWith(drawnStanding);

        return detail;
    }

    private static void AddReferences(HashSet<string> names, string text)
    {
        foreach (Match reference in RazorReference.Matches(text))
        {
            if (reference.Groups["name"].Success)
            {
                names.Add(reference.Groups["name"].Value);
                continue;
            }

            foreach (Match identifier in Identifier.Matches(reference.Groups["expression"].Value))
            {
                names.Add(identifier.Value);
            }
        }
    }

    /// <summary>
    /// The member of a code block that holds the text at <paramref name="index" />: the last declaration at the block's own indent at or before it, or
    /// <see langword="null" /> when that line is one <see cref="Member" /> cannot read (a tuple in its type): never the member above it.
    /// </summary>
    private static string? MemberAt(string block, int index)
    {
        string? found = null;

        foreach (Match declaration in Declaration.Matches(block))
        {
            if (declaration.Index > index)
            {
                break;
            }

            Match member = Member.Match(declaration.Value);
            found = member.Success ? member.Groups["name"].Value : null;
        }

        return found;
    }

    /// <summary>
    /// Walks the tags of a text, with a stack. In markup every tag is one. In a <c>@code</c> block a tag counts only where markup starts
    /// (no element is open and the character before it is one Razor's transition follows), and goes on until its root closes; the generics,
    /// comparisons and strings of the code around it are not tags.
    /// </summary>
    private static int CountIn(string source, bool inCode, HashSet<string> exemptMembers)
    {
        int count = 0;
        List<(string Name, bool Exempt)> open = [];

        foreach (Match tag in Tag.Matches(source))
        {
            string name = tag.Groups["name"].Value;
            bool closing = tag.Groups["close"].Value.Length > 0;

            if (inCode && open.Count == 0 && (closing || !StartsMarkup(source, tag.Index)))
            {
                continue;
            }

            if (closing)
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

            // The root of markup written in a member that the page's About or a folded element draws is that element's content.
            bool exemptMember = inCode && open.Count == 0 && MemberAt(source, tag.Index) is { } member && exemptMembers.Contains(member);

            if (string.Equals(name, "p", StringComparison.OrdinalIgnoreCase)
                && !open.Exists(static x => x.Exempt)
                && !exemptMember
                && !exemptByClass
                && !HasClassToken(attributes, "ms-empty-title")
                && !HasClassToken(attributes, "ms-empty-description"))
            {
                count++;
            }

            if (!selfClosing)
            {
                open.Add((name, ExemptElements.Contains(name) || exemptByClass || exemptMember));
            }
        }

        return count;
    }

    /// <summary>Whether the tag at <paramref name="index" /> of a code block starts markup: the character before it, past white space, is one a transition follows.</summary>
    private static bool StartsMarkup(string source, int index)
    {
        for (int i = index - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(source[i]))
            {
                return source[i] is '{' or '}' or ';' or '>' or '@';
            }
        }

        return true;
    }

    /// <summary>
    /// Splits the text into what is outside every <c>@code { ... }</c> block and the text of each block, found by matching braces over a copy with its
    /// comments and string literals blanked, so a brace in a string does not end the block early.
    /// </summary>
    private static (string Outside, List<string> Blocks) SplitCodeBlocks(string source)
    {
        List<string> blocks = [];

        while (true)
        {
            Match start = CodeBlock.Match(source);
            if (!start.Success)
            {
                return (source, blocks);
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

            blocks.Add(source[open..end]);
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
