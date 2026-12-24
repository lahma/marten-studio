using Bunit;

using Microsoft.AspNetCore.Components;

using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>The kit's parts of a page that reads once for its scope: a name and its value, the body of a section, and the counts of an overview.</summary>
public sealed class KitReadComponentTests
{
    private static Task<PostgresComponentContext> ContextAsync() => new PostgresComponentContext().ReadyAsync();

    [Fact]
    public async Task A_row_is_a_name_and_its_value_which_may_be_monospaced_or_markup_of_its_own()
    {
        await using PostgresComponentContext context = await ContextAsync();

        IRenderedComponent<KeyValueRow> plain = context.Render<KeyValueRow>(parameters => parameters.Add(static x => x.Label, "Pages").Add(static x => x.Value, "<b>12</b>"));
        IRenderedComponent<KeyValueRow> mono = context.Render<KeyValueRow>(parameters => parameters.Add(static x => x.Label, "File").Add(static x => x.Value, "a.db").Add(static x => x.Mono, true));
        IRenderedComponent<KeyValueRow> own = context.Render<KeyValueRow>(parameters => parameters.Add(static x => x.Label, "Journal").AddChildContent("<em>WAL</em>"));

        plain.Find(".ms-kv-row > dt.ms-kv-key").TextContent.Should().Be("Pages");
        plain.Find(".ms-kv-row > dd.ms-kv-value").TextContent.Trim().Should().Be("<b>12</b>", "a value is text");
        plain.Find("dd").ClassList.Should().NotContain("ms-mono");
        mono.Find("dd").ClassList.Should().Contain("ms-mono");
        own.Find("dd > em").TextContent.Should().Be("WAL");
    }

    [Fact]
    public async Task A_section_says_that_it_waits_or_reads_shows_the_failure_with_its_retry_and_else_the_answer()
    {
        await using PostgresComponentContext context = await ContextAsync();
        TaskCompletionSource<string?> answer = new();
        ScopedRead<string>? read = null;
        read = new ScopedRead<string>(context.State, context.Failures, (_, _) => answer.Task, static () => Task.CompletedTask);
        await using ScopedRead<string> _ = read;

        IRenderedComponent<ReadRegion<string>> Region() => context.Render<ReadRegion<string>>(parameters => parameters
            .Add(static x => x.Read, (object) read)
            .Add(static x => x.ChildContent, static value => (RenderFragment) (builder => builder.AddMarkupContent(0, "<p class=\"answer\">" + value + "</p>"))));

        // Before the page is interactive and while it reads, the same words, in the spinner's polite status.
        Region().Find("[role=status] span:not(.ms-spinner)").TextContent.Should().Be("Reading…");

        Task start = read.StartAsync(firstRender: true);
        Region().Find("[role=status] span:not(.ms-spinner)").TextContent.Should().Be("Reading…");

        answer.SetException(new InvalidOperationException("boom"));
        await start;
        IRenderedComponent<ReadRegion<string>> failed = Region();
        failed.Find(".ms-error-alert span").TextContent.Should().Be("InvalidOperationException was thrown; event 9238 in the server log says why");
        failed.FindAll(".answer, .ms-loading-spinner").Should().BeEmpty();

        answer = new TaskCompletionSource<string?>();
        answer.SetResult("here");
        await failed.InvokeAsync(() => failed.Find(".ms-error-alert button").ClickAsync());

        read.Error.Should().BeNull("the retry read again");
        Region().Find(".answer").TextContent.Should().Be("here");
    }

    [Fact]
    public async Task The_counts_name_one_in_the_singular_and_link_where_the_browser_has_a_list()
    {
        await using PostgresComponentContext context = await ContextAsync();
        ObjectCount[] counts =
        [
            new(1234, "thing", "things", DatabaseObjectCategory.Tables),
            new(1, "other", "others"),
            new(0, "third", "thirds"),
        ];

        IRenderedComponent<ObjectCounts> line = context.Render<ObjectCounts>(parameters => parameters.Add(static x => x.Label, "In all").Add(static x => x.Counts, (object) counts));

        line.Find("ul.ms-fact-line").GetAttribute("aria-label").Should().Be("In all");
        line.FindAll(".ms-fact").Select(static x => (x.QuerySelector(".ms-fact-value")!.TextContent, x.QuerySelector(".ms-fact-label")!.TextContent))
            .Should().Equal(("1,234", "things"), ("1", "other"), ("0", "thirds"));
        line.FindAll(".ms-fact a").Should().ContainSingle().Which.GetAttribute("href").Should().Contain("database").And.Contain("kind=tables");
    }
}
