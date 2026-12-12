using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// D26 and D55 for the Kafka pages that are workbenches: the <c>UX3-KAFKA</c> section is appended once, after <c>UX3-KIT</c>, holds only <c>ms-k-</c> classes
/// and token colours, carries a rule for each class the Search page's workbench draws, and scopes the strip that restyles the caveats to the workbench, so
/// the pages not yet converted keep the rules they were written for.
/// </summary>
public partial class KafkaWorkbenchStylesheetTests
{
    private const string Title = "UX3-KAFKA: the Kafka pages as workbenches (D55)";

    private const string Header = "/* ===== " + Title + " ===== */";

    private static string Css => File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

    /// <summary>The section's rules, comments removed, read out of the file by its header.</summary>
    private static string Section()
    {
        string css = Css;
        int start = css.IndexOf(Header, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is read by its header");
        start += Header.Length;

        int next = css.IndexOf("\n/* ===== ", start, StringComparison.Ordinal);
        string section = next < 0 ? css[start..] : css[start..next];

        return Comment().Replace(section, string.Empty);
    }

    private static string[] Selectors() =>
        [.. Block().Matches(Section()).SelectMany(static m => m.Groups[1].Value.Split(',')).Select(static x => x.Trim()).Where(static x => x.Length > 0)];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline, matchTimeoutMilliseconds: 5000)]
    private static partial Regex Comment();

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex Block();

    [GeneratedRegex(@"\.([a-zA-Z][a-zA-Z0-9_-]*)", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex ClassName();

    [Fact]
    public void The_section_is_appended_once_after_the_kit()
    {
        string css = Css;

        Regex.Matches(css, Regex.Escape(Header), RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1);
        css.IndexOf(Header, StringComparison.Ordinal).Should().BeGreaterThan(css.IndexOf("/* ===== UX3-KIT: the shared page parts (D55) ===== */", StringComparison.Ordinal), "sections are appended in cascade order (D26)");
        css.Substring(css.IndexOf(Header, StringComparison.Ordinal) + Header.Length).Should().NotContain("\n/* ===== KS-", "no Kafka section of an earlier family comes after it");
    }

    [Fact]
    public void The_section_holds_only_ms_k_classes_and_no_literal_colour()
    {
        string[] classes = [.. ClassName().Matches(string.Join(" ", Selectors())).Select(static m => m.Groups[1].Value).Distinct()];

        classes.Should().NotBeEmpty();
        classes.Where(static x => !x.StartsWith("ms-k-", StringComparison.Ordinal)).Should().BeEmpty("the module re-declares no host or kit class (D26, D34)");
        Regex.IsMatch(Section(), "#[0-9a-fA-F]{3,8}\\b", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeFalse("colours come from the tokens (hard rule 3)");
    }

    [Theory]
    [InlineData(".ms-k-scope")]
    [InlineData(".ms-k-scope > summary")]
    [InlineData(".ms-k-scope-body")]
    [InlineData(".ms-k-disclosures")]
    [InlineData(".ms-k-live")]
    [InlineData(".ms-k-status")]
    [InlineData(".ms-k-result-actions")]
    [InlineData(".ms-k-workbench .ms-k-caveats")]
    [InlineData(".ms-k-workbench .ms-k-plan-notes")]
    public void The_section_has_a_rule_for_each_class_the_workbench_draws(string selector)
    {
        Selectors().Should().Contain(selector);
    }

    [Fact]
    public void The_strip_restyles_the_caveats_only_inside_the_workbench()
    {
        string[] bare = [.. Selectors().Where(static x => x.Contains(".ms-k-caveats", StringComparison.Ordinal) || x.Contains(".ms-k-plan-notes", StringComparison.Ordinal))];

        bare.Should().NotBeEmpty();
        bare.Should().OnlyContain(static x => x.StartsWith(".ms-k-workbench ", StringComparison.Ordinal), "the Tail and Related pages still stand on the earlier rules until their own packets");
    }

    [Fact]
    public void Everything_the_bar_draws_may_shrink_and_break()
    {
        Section().Should().Contain("overflow-wrap: anywhere");
        Section().Should().Contain("min-width: 0");
    }
}
