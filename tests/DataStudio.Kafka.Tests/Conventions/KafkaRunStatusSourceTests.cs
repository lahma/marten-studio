using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// The status element of the three workbench pages stays one element, always in the page (D55, UX3-KAFKA cleanup): a live region that is inserted together with its
/// text is often not announced, so the element must stand outside every conditional of its page, and nothing but the sentence of the state may be inside it. bUnit
/// parses the markup again with every render, so the DOM node's identity cannot be asserted in a rendered test; Blazor keeps an element that stands at the same
/// place of the render tree, and this test holds that place in the source.
/// </summary>
public partial class KafkaRunStatusSourceTests
{
    private static string Source(params string[] path) => RazorComment().Replace(File.ReadAllText(RepositoryRoot.Combine(["src", "DataStudio.Kafka", "Components", .. path])), string.Empty);

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline, matchTimeoutMilliseconds: 5000)]
    private static partial Regex RazorComment();

    [Fact]
    public void The_shared_run_status_opens_with_its_status_element_before_any_conditional()
    {
        string source = Source("Shared", "KafkaRunStatus.razor");
        int element = source.IndexOf("<span class=\"ms-k-status\" id=\"ms-run-status\" role=\"status\">", StringComparison.Ordinal);

        element.Should().BeGreaterThanOrEqualTo(0);
        source[..element].Should().NotContain("@if").And.NotContain("@foreach").And.NotContain("{", "no conditional wraps the element: it is in the page whatever the state");
    }

    [Theory]
    [InlineData("KafkaSearchBody.razor")]
    [InlineData("KafkaRelatedBody.razor")]
    public void The_search_and_related_bars_draw_the_run_status_first_and_unconditionally(string page)
    {
        string source = Source("Pages", page);
        int zone = source.IndexOf("<Status>", StringComparison.Ordinal);

        zone.Should().BeGreaterThanOrEqualTo(0);
        source[(zone + "<Status>".Length)..].TrimStart().Should().StartWith("<KafkaRunStatus ", "the status element is the bar's first and only unconditional child");
    }

    [Fact]
    public void The_tail_bar_draws_its_status_element_first_and_unconditionally()
    {
        string source = Source("Pages", "KafkaTailBody.razor");
        int zone = source.IndexOf("<Status>", StringComparison.Ordinal);

        zone.Should().BeGreaterThanOrEqualTo(0);
        string bar = source[(zone + "<Status>".Length)..].TrimStart();

        bar.Should().StartWith("<div class=\"ms-k-tail-bar\">", "the bar's one row");
        bar["<div class=\"ms-k-tail-bar\">".Length..].TrimStart().Should().StartWith("<span class=\"ms-k-status\" id=\"ms-run-status\" role=\"status\">", "which holds the status element first");
    }
}
