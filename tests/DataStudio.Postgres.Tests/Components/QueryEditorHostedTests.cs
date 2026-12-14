using Bunit;

using DataStudio.Database.Components.Pages.Query;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-QUERY: the editor as a workbench hosts it (D55), its only shape since UX3-QUERY-CLEANUP: the box and nothing else, its buttons in
/// the host's bar calling its click methods, and its status text named by the host.
/// </summary>
public class QueryEditorHostedTests
{
    private const string ReadValue = "martenStudio.query.readValue";

    [Fact]
    public async Task The_editor_draws_the_box_alone_and_names_the_hosts_status_text()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryEditor> editor = context.Render<QueryEditor>(parameters => parameters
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
            .Add(x => x.DescribedBy, "the-status")
            .Add(x => x.ErrorId, "the-error"));
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().Be("the-status");

        editor.Render(parameters => parameters.Add(x => x.ErrorMessage, "boom"));
        editor.Find("#ms-query-editor").GetAttribute("aria-describedby").Should().Be("the-status the-error");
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

    /// <summary>UX3-POLISH: a box with a <c>MaxRows</c> above its <c>Rows</c> grows with its text between the two; one without stays at its rows, as every other editor does.</summary>
    [Fact]
    public async Task A_box_with_a_cap_grows_between_its_rows_and_the_cap_and_one_without_stays_put()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryEditor> fixedBox = context.Render<QueryEditor>(parameters => parameters.Add(x => x.Rows, 2));
        fixedBox.Find(".ms-query-editor").ClassList.Should().NotContain("ms-query-editor-grows");
        fixedBox.Find("#ms-query-editor").HasAttribute("data-ms-grows").Should().BeFalse();
        fixedBox.Find("#ms-query-editor").HasAttribute("style").Should().BeFalse();

        IRenderedComponent<QueryEditor> growing = context.Render<QueryEditor>(parameters => parameters.Add(x => x.Rows, 2).Add(x => x.MaxRows, 12));
        growing.Find(".ms-query-editor").ClassList.Should().Contain("ms-query-editor-grows");
        growing.Find("#ms-query-editor").GetAttribute("rows").Should().Be("2", "two rows where the browser cannot size it to its text");
        growing.Find("#ms-query-editor").GetAttribute("data-ms-grows").Should().Be("true");
        growing.Find("#ms-query-editor").GetAttribute("style").Should().Be("--ms-editor-min-rows: 2; --ms-editor-max-rows: 12;");

        // The refused mark and the growing class are both kept on the wrapper.
        growing.Render(parameters => parameters.Add(x => x.Refused, true).Add(x => x.ErrorMessage, "no"));
        growing.Find(".ms-query-editor").ClassList.Should().Contain(["ms-query-editor-refused", "ms-query-editor-grows"]);

        IRenderedComponent<QueryEditor> capBelowRows = context.Render<QueryEditor>(parameters => parameters.Add(x => x.Rows, 6).Add(x => x.MaxRows, 4));
        capBelowRows.Find("#ms-query-editor").HasAttribute("data-ms-grows").Should().BeFalse("a cap that is not above the rows asks for no growth");
    }

    /// <summary>
    /// UX3-POLISH: every error the alert draws is the outcome of the visitor's own action, a light notice: the surface and a danger edge, the message and the excerpt in one place and no danger fill class.
    /// </summary>
    [Fact]
    public async Task An_error_is_a_light_notice_with_the_message_and_its_excerpt_and_no_danger_fill()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryErrorAlert> alert = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "column \"nope\" does not exist")
            .Add(x => x.Text, "select nope from t")
            .Add(x => x.Position, 7));

        AngleSharp.Dom.IElement box = alert.Find(".ms-query-error");
        box.ClassList.Should().Contain(["ms-alert", "ms-query-outcome"]);
        box.ClassList.Should().NotContain("ms-alert-error", "an error of the visitor's own action is a danger edge, not a danger fill");
        box.GetAttribute("role").Should().Be("alert");
        box.QuerySelector(".ms-query-outcome-message")!.TextContent.Should().Be("column \"nope\" does not exist", "every word that says why stays");
        box.QuerySelectorAll(".ms-query-outcome-excerpt.ms-query-caret").Should().ContainSingle().Which.TextContent.Should().StartWith("select nope from t");
        box.TextContent.Split("select nope from t").Length.Should().Be(2, "the statement is said once, beside its caret");
    }

    /// <summary>An error at the start of its line has no excerpt: it would only repeat the editor's own line. From the second column on it has one, on the line the caret is on.</summary>
    [Fact]
    public async Task The_excerpt_is_drawn_only_when_the_caret_is_past_the_start_of_its_line()
    {
        await using PostgresComponentContext context = new();

        IRenderedComponent<QueryErrorAlert> atStart = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "this one starts with 'delete'")
            .Add(x => x.Text, "delete from t")
            .Add(x => x.Position, 0));
        atStart.Find(".ms-query-outcome-message").TextContent.Should().Be("this one starts with 'delete'");
        atStart.FindAll(".ms-query-caret").Should().BeEmpty("at column 0 the excerpt only repeats the editor's first line");

        IRenderedComponent<QueryErrorAlert> atLineStart = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "no")
            .Add(x => x.Text, "select 1\nfrom t")
            .Add(x => x.Position, 9));
        atLineStart.FindAll(".ms-query-caret").Should().BeEmpty("the start of the second line is the start of a line too");

        IRenderedComponent<QueryErrorAlert> later = context.Render<QueryErrorAlert>(parameters => parameters
            .Add(x => x.Message, "no")
            .Add(x => x.Text, "select 1\nfrom t")
            .Add(x => x.Position, 14));
        later.Find(".ms-query-caret").TextContent.Should().StartWith("from t");
    }
}
