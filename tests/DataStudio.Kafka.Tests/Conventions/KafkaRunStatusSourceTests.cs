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

    /// <summary>The opening tag that starts at <paramref name="start" />: up to its closing angle bracket that is not inside a quoted attribute.</summary>
    private static string Tag(string source, int start)
    {
        bool quoted = false;

        for (int i = start; i < source.Length; i++)
        {
            if (source[i] == '"')
            {
                quoted = !quoted;
            }
            else if (source[i] == '>' && !quoted)
            {
                return source[start..(i + 1)];
            }
        }

        return source[start..];
    }

    [Fact]
    public void The_shared_run_status_opens_with_its_status_element_before_any_conditional()
    {
        string source = Source("Shared", "KafkaRunStatus.razor");
        int element = source.IndexOf("<span class=\"@(Quiet ?", StringComparison.Ordinal);

        element.Should().BeGreaterThanOrEqualTo(0);
        source[..element].Should().NotContain("@if").And.NotContain("@foreach").And.NotContain("{", "no conditional wraps the element: it is in the page whatever the state");
        Tag(source, element).Should().Contain("id=\"ms-run-status\" role=\"status\"").And.NotContain("@key", "a key would let Blazor replace the element");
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
        Tag(source, source.IndexOf("<KafkaRunStatus ", StringComparison.Ordinal)).Should().NotContain("@key", "a key would let Blazor replace the component");
    }

    [Fact]
    public void The_tail_bar_draws_its_status_element_first_and_unconditionally()
    {
        string source = Source("Pages", "KafkaTailBody.razor");
        int zone = source.IndexOf("<Status>", StringComparison.Ordinal);

        zone.Should().BeGreaterThanOrEqualTo(0);
        string bar = source[(zone + "<Status>".Length)..].TrimStart();

        bar.Should().StartWith("<div class=\"ms-k-tail-bar\">", "the bar's one row");
        string inner = bar[Tag(bar, 0).Length..].TrimStart();
        string row = inner[..inner.IndexOf("</div>", StringComparison.Ordinal)];
        string after = inner[(row.Length + "</div>".Length)..].TrimStart();

        row.Should().NotContain("ms-k-allowance", "the allowance is not in the one-line row");
        after.Should().StartWith("<KafkaStatusAside ", "the allowance line and the pending note share one cell beside the row, in the zone that wraps");

        inner.Should().StartWith("<span class=\"@(StatusQuiet ?", "which holds the status element first");
        Tag(inner, 0).Should().Contain("id=\"ms-run-status\" role=\"status\"").And.NotContain("@key", "a key would let Blazor replace the element");
        source.Should().NotContain("<Workbench @key", "nor is the workbench keyed");
    }
}
