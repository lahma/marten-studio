using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-LISTS-STORE: the section of the store kit's list pages (D55), appended last (D26). It carries only new classes: the rules it corrects
/// belong to earlier sections, whose classes it must not change everywhere they are used.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3ListsStoreHeader = "UX3-LISTS-STORE: the store kit's list pages (D55)";

    private static string Ux3ListsStoreSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3ListsStoreHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3ListsStore()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3ListsStoreHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_LISTS_STORE_section_is_appended_once_after_UX3_PARTS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3ListsStoreHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3ListsStoreHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_lists_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3ListsStoreSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    [Fact]
    public void No_class_the_lists_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3ListsStoreSection();
        string earlier = BeforeUx3ListsStore();

        List<string> classes = [.. Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()];
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    [Fact]
    public void The_filters_stay_on_one_row_and_the_feed_keeps_its_types_two_rows_high()
    {
        string section = Ux3ListsStoreSection();

        Declaration(".ms-lists-filter-input", "width", section).Should().Be("16rem");
        Declaration(".ms-lists-filter-input", "max-width", section).Should().Be("100%");
        Declaration(".ms-lists-feed-types", "max-height", section).Should().Be("3.75rem");
        Declaration(".ms-lists-feed-types-filter", "max-width", section).Should().NotBeNullOrEmpty("the types stay beside the other filters instead of taking the first row");
        Declaration(".ms-lists-control-row", "display", section).Should().Be("flex");
    }
}
