using Bunit;

using DataStudio.Database.Components.Pages.Query;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-QUERY: the editor in the shape a workbench hosts (D55): the box and nothing else, its buttons in the host's bar calling its
/// click methods, and its status text named by the host. The default shape is the Plan page's and LINQ mode's, and stays what it was.
/// </summary>
public class QueryEditorHostedTests
{
    private const string ReadValue = "martenStudio.query.readValue";

    [Fact]
    public async Task Without_its_toolbar_the_editor_draws_the_box_alone_and_names_the_hosts_status_text()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryEditor> editor = context.Render<QueryEditor>(parameters => parameters
            .Add(x => x.Toolbar, false)
            .Add(x => x.DescribedBy, "the-bars-status")
            .Add(x => x.Value, "select 1")
            .Add(x => x.ErrorMessage, "boom")
            .Add(x => x.Rows, 6));

        editor.FindAll(".ms-query-editor-toolbar, .ms-query-editor-hint, .ms-query-kbd, .ms-query-editor-status, button").Should().BeEmpty();
        editor.FindAll(".ms-query-error").Should().BeEmpty("the host draws the error, in its result zone");
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().Be("the-bars-status");
        editor.Find("#ms-query-editor").GetAttribute("rows").Should().Be("6");
    }

    [Fact]
    public async Task The_hosted_editor_names_the_hosts_error_after_its_status_text_while_there_is_one()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryEditor> editor = context.Render<QueryEditor>(parameters => parameters
            .Add(x => x.Toolbar, false)
            .Add(x => x.DescribedBy, "the-status")
            .Add(x => x.ErrorId, "the-error"));
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().Be("the-status");

        editor.Render(parameters => parameters.Add(x => x.ErrorMessage, "boom"));
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().Be("the-status the-error");
    }

    [Fact]
    public async Task With_its_toolbar_the_editor_is_what_it_was()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryEditor> editor = context.Render<QueryEditor>(parameters => parameters
            .Add(x => x.Value, "select 1")
            .Add(x => x.ErrorMessage, "boom")
            .Add(x => x.ErrorPosition, 7));

        editor.Find(".ms-query-run").TextContent.Trim().Should().Be("Run");
        editor.FindAll(".ms-query-kbd").Should().NotBeEmpty();
        editor.Find(".ms-query-editor-status .ms-query-error-message").TextContent.Should().Be("boom");
        editor.Find(".ms-query-caret").TextContent.Should().Contain("select 1");
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().StartWith("ms-query-status-");
    }

    [Fact]
    public async Task The_hosts_buttons_run_the_text_the_box_holds_through_the_click_methods()
    {
        await using PostgresComponentContext context = new();
        context.JSInterop.Setup<string?>(ReadValue, _ => true).SetResult("select 11");
        List<string> ran = [];
        List<string> explained = [];
        List<string> analyzed = [];
        List<string> saved = [];

        IRenderedComponent<QueryEditor> editor = context.Render<QueryEditor>(parameters => parameters
            .Add(x => x.Toolbar, false)
            .Add(x => x.Value, "select 22")
            .Add(x => x.OnRun, EventCallback.Factory.Create<string>(new object(), ran.Add))
            .Add(x => x.OnExplain, EventCallback.Factory.Create<string>(new object(), explained.Add))
            .Add(x => x.OnExplainAnalyze, EventCallback.Factory.Create<string>(new object(), analyzed.Add))
            .Add(x => x.OnSave, EventCallback.Factory.Create<string>(new object(), saved.Add)));

        await editor.InvokeAsync(() => editor.Instance.RunClickAsync());
        await editor.InvokeAsync(() => editor.Instance.ExplainClickAsync());
        await editor.InvokeAsync(() => editor.Instance.ExplainAnalyzeClickAsync());
        await editor.InvokeAsync(() => editor.Instance.SaveClickAsync());

        ran.Should().Equal("select 11");
        explained.Should().Equal("select 11");
        analyzed.Should().Equal("select 11");
        saved.Should().Equal("select 11");
    }

    [Fact]
    public async Task The_error_alert_points_a_caret_at_the_character_and_draws_nothing_without_a_message()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryErrorAlert> none = context.Render<QueryErrorAlert>(parameters => parameters.Add(x => x.Text, "select 1"));
        none.Markup.Trim().Should().BeEmpty();

        IRenderedComponent<QueryErrorAlert> alert = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "column \"nope\" does not exist")
            .Add(x => x.Text, "select nope from t")
            .Add(x => x.Position, 7));

        alert.Find(".ms-alert.ms-query-error").GetAttribute("role").Should().Be("alert");
        alert.Find(".ms-alert.ms-query-error").HasAttribute("id").Should().BeFalse("no id unless the host gives one");
        context.Render<QueryErrorAlert>(parameters => parameters.Add(x => x.Message, "m").Add(x => x.Id, "e1")).Find(".ms-query-error").Id.Should().Be("e1");
        alert.Find(".ms-query-error-message").TextContent.Should().Be("column \"nope\" does not exist");
        alert.Find(".ms-query-caret").TextContent.Should().EndWith("       ^");

        IRenderedComponent<QueryErrorAlert> noPosition = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "refused")
            .Add(x => x.Text, "select 1"));
        noPosition.FindAll(".ms-query-caret").Should().BeEmpty();
    }
}
