using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-DETAIL-KAFKA: the Kafka record and topic pages' section (D55), appended after UX3-QUERY-ROWS (D26). The classes it names that are its own
/// (<c>ms-k-detail-*</c>) are new; the others it names are contexts an earlier section owns and it never re-declares on their own.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3DetailKafkaHeader = "UX3-DETAIL-KAFKA: the Kafka record and topic pages as detail pages (D55)";

    private static string Ux3DetailKafkaSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3DetailKafkaHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3DetailKafka()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3DetailKafkaHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_DETAIL_KAFKA_section_is_appended_once_after_UX3_QUERY_ROWS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3DetailKafkaHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== UX3-QUERY-ROWS", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3DetailKafkaHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_class_in_the_detail_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3DetailKafkaSection();

        var classes = Regex.Matches(section, @"\.(?<name>[A-Za-z][A-Za-z0-9_-]*)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Where(static x => !char.IsDigit(x[0]))
            .Distinct()
            .ToList();

        classes.Should().NotBeEmpty();
        classes.Should().OnlyContain(static x => x.StartsWith("ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    /// <summary>A class the section declares on its own is new; a class it only uses as a context must already exist.</summary>
    [Fact]
    public void The_sections_own_classes_are_new_and_its_contexts_exist()
    {
        string section = Ux3DetailKafkaSection();
        string earlier = BeforeUx3DetailKafka();

        var classes = Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            bool declaredEarlier = Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5));

            if (name.StartsWith("ms-k-detail-", StringComparison.Ordinal))
            {
                declaredEarlier.Should().BeFalse($"'.{name}' is this section's own and is declared before it; the section would change it everywhere it is used");
            }
            else
            {
                declaredEarlier.Should().BeTrue($"'.{name}' is a context of this section, and an earlier section owns it");
            }
        }
    }

    [Fact]
    public void The_detail_section_holds_no_has()
    {
        Ux3DetailKafkaSection().Should().NotContain(":has(");
    }

    [Fact]
    public void The_record_page_puts_the_facts_beside_the_value_from_1100px_and_below_it_otherwise()
    {
        string section = Ux3DetailKafkaSection();

        Regex.IsMatch(section, @"(?m)^\.ms-k-detail-grid\s*\{[^}]*grid-template-columns:\s*minmax\(0, 1fr\);", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Should().BeTrue("below 1100 px the facts follow the value");
        section.Should().Contain("@media (min-width: 1100px)");
        Regex.IsMatch(section, @"@media \(min-width: 1100px\)\s*\{\s*\.ms-k-detail-grid\s*\{\s*grid-template-columns:\s*minmax\(0, 1fr\) minmax\(16rem, 24rem\);", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Should().BeTrue("the aside is 16 to 24 rem wide and the value takes the rest");
        Declaration(".ms-k-detail-primary", "min-width", section).Should().Be("0", "a wide value may shrink and scrolls inside itself");
    }

    [Fact]
    public void A_long_title_breaks_and_a_fact_may_wrap_so_neither_widens_the_page()
    {
        string section = Ux3DetailKafkaSection();

        Declaration(".ms-k-detail-fact", "flex-wrap", section).Should().Be("wrap");
        Declaration(".ms-k-detail-fact", "overflow-wrap", section).Should().Be("anywhere");
        Declaration(".ms-k-detail-fact", "max-width", section).Should().Be("100%");
        Regex.IsMatch(section, @"\.ms-k-detail-page \.ms-page-title\s*\{\s*overflow-wrap:\s*anywhere;", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeTrue();
    }

    /// <summary>A host's description is its own text: a long URL in it breaks inside the line at 390 px, and the line's flex item may shrink.</summary>
    [Fact]
    public void A_topics_description_breaks_a_long_word_and_may_shrink()
    {
        string section = Ux3DetailKafkaSection();

        Declaration(".ms-page-identity .ms-k-topic-description", "overflow-wrap", section).Should().Be("anywhere");
        Declaration(".ms-page-identity .ms-k-topic-description", "min-width", section).Should().Be("0");
        Declaration(".ms-page-identity .ms-k-topic-description", "margin", section).Should().Be("0");
    }

    [Fact]
    public void The_copy_menu_and_its_hint_stand_together()
    {
        string section = Ux3DetailKafkaSection();

        Declaration(".ms-k-detail-copy-group", "display", section).Should().Be("inline-flex");
        Declaration(".ms-k-detail-copy-group", "align-items", section).Should().Be("center");
    }
}
