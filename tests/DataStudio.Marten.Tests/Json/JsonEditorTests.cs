using AngleSharp.Dom;
using Bunit;
using DataStudio.Components.Json;
using DataStudio.Marten.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DataStudio.Marten.Tests.Json;

public class JsonEditorTests
{
    [Fact]
    public void The_textarea_is_bound_on_change_and_never_spell_checked()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, """{"a":1}"""));

        var textArea = view.Find("textarea");
        textArea.GetAttribute("spellcheck").Should().Be("false");
        textArea.GetAttribute("autocapitalize").Should().Be("off");
        textArea.GetAttribute("value").Should().Be("""{"a":1}""");
        view.Instance.Text.Should().Be("""{"a":1}""");
    }

    /// <summary>UI-4 D4: what the hint says of the store is the store's own word; the editor alone says nothing of jsonb.</summary>
    [Fact]
    public void The_hint_says_what_the_store_gives_it_and_nothing_of_jsonb_by_itself()
    {
        using var context = new JsonTestContext();

        var plain = context.Render<JsonEditor>(p => p.Add(c => c.Json, "{}"));
        var told = context.Render<JsonEditor>(p => p.Add(c => c.Json, "{}").Add(c => c.StorageNote, "jsonb does not keep member order or whitespace."));

        plain.Find(".ms-editor-hint").TextContent.Should().Be("Ctrl+Enter saves, Esc cancels.");
        told.Find(".ms-editor-hint").TextContent.Should().Be("Ctrl+Enter saves, Esc cancels. jsonb does not keep member order or whitespace.");
    }

    [Fact]
    public async Task Validating_bad_json_names_the_line_and_column_and_draws_a_caret()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, "{\n  \"a\": ,\n}"));

        await Button(view, "Validate").ClickAsync();

        var error = view.Find(".ms-editor-error-message").TextContent;
        error.Should().StartWith("Line 2, column 8:");
        view.Find(".ms-editor-caret").TextContent.Should().Be("  \"a\": ,\n       ^");
    }

    [Fact]
    public async Task Validating_good_json_says_so()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, """{"a":1}"""));

        await Button(view, "Validate").ClickAsync();

        view.Find(".ms-editor-ok").TextContent.Should().Be("Valid JSON.");
        view.FindAll(".ms-editor-error").Should().BeEmpty();
    }

    [Fact]
    public async Task Formatting_re_indents_in_place()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, """{"a":1,"b":[2]}"""));

        await Button(view, "Format").ClickAsync();

        view.Instance.Text.Should().Be("{\n  \"a\": 1,\n  \"b\": [\n    2\n  ]\n}");
        view.Find(".ms-editor-ok").TextContent.Should().Be("Formatted.");
    }

    [Fact]
    public async Task Formatting_something_that_is_not_json_reports_instead_of_replacing_the_text()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, "{ nope"));

        await Button(view, "Format").ClickAsync();

        view.Instance.Text.Should().Be("{ nope");
        view.Find(".ms-editor-error-message").TextContent.Should().StartWith("Line 1, column 3:");
    }

    [Fact]
    public async Task A_change_marks_the_editor_dirty()
    {
        using var context = new JsonTestContext();
        var dirtyStates = new List<bool>();

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnDirtyChanged, EventCallback.Factory.Create<bool>(this, dirtyStates.Add)));

        view.Instance.IsDirty.Should().BeFalse();

        await view.Find("textarea").ChangeAsync("""{"a":2}""");

        view.Instance.IsDirty.Should().BeTrue();
        dirtyStates.Should().Equal(true);
        view.Find(".ms-editor-dirty").TextContent.Should().Be("unsaved changes");
    }

    [Fact]
    public async Task Saving_hands_over_the_edited_text()
    {
        using var context = new JsonTestContext();
        string? saved = null;
        LiveValue(context, """{"a":2}""");

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, text => saved = text)));

        await view.Find("textarea").ChangeAsync("""{"a":2}""");
        await Button(view, "Save").ClickAsync();

        saved.Should().Be("""{"a":2}""");
    }

    [Fact]
    public async Task The_button_path_refuses_rather_than_saving_text_it_could_not_read_back()
    {
        using var context = new JsonTestContext();
        var saves = 0;

        // No readValue set up, so the call answers null the way a missing helper does. What the server
        // holds may be one round trip behind what is on screen, and a save that quietly reverts a
        // character somebody typed is worse than a save that did not happen.
        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, _ => saves++)));

        await view.Find("textarea").ChangeAsync("""{"a":2}""");
        await Button(view, "Save").ClickAsync();

        saves.Should().Be(0);
        view.Find(".ms-editor-error-message").TextContent.Should().Contain("could not be read");
    }

    [Fact]
    public async Task Ctrl_enter_saves_the_text_the_browser_has_without_a_round_trip_per_keystroke()
    {
        using var context = new JsonTestContext();
        string? saved = null;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, text => saved = text)));

        // This is what marten-studio.js's keydown handler does: it carries textarea.value across, so the
        // server never needs the keystroke itself and never needs to read the value back either.
        await view.InvokeAsync(() => view.Instance.OnEditorSaveAsync("""{"a":2}"""));

        saved.Should().Be("""{"a":2}""");
        context.JSInterop.Invocations.Identifiers.Should().NotContain("martenStudio.json.readValue");
    }

    [Fact]
    public async Task Ctrl_enter_on_invalid_json_refuses_the_same_way_the_button_does()
    {
        using var context = new JsonTestContext();
        var saves = 0;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, _ => saves++)));

        await view.InvokeAsync(() => view.Instance.OnEditorSaveAsync("{ nope"));

        saves.Should().Be(0);
        view.Find(".ms-editor-error-message").TextContent.Should().StartWith("Line 1, column 3:");
    }

    [Fact]
    public async Task The_textarea_handles_no_keystroke_on_the_server()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p.Add(c => c.Json, """{"a":1}"""));

        // A keydown handler on the textarea is a circuit round trip and a full re-render - gutter
        // included - for every key pressed in the document. There is deliberately none to raise.
        var keystroke = () => view.Find("textarea").KeyDownAsync(new KeyboardEventArgs { Key = "Enter", CtrlKey = true });

        await keystroke.Should().ThrowAsync<MissingEventHandlerException>(
            "the shortcuts are recognised in the browser, so no keystroke crosses the circuit");
    }

    [Fact]
    public async Task Saving_invalid_json_refuses_and_explains()
    {
        using var context = new JsonTestContext();
        var saves = 0;
        LiveValue(context, "{ nope");

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, _ => saves++)));

        await view.Find("textarea").ChangeAsync("{ nope");
        await Button(view, "Save").ClickAsync();

        saves.Should().Be(0);
        view.FindAll(".ms-editor-error").Should().ContainSingle();
        view.Find(".ms-editor-error-message").TextContent.Should().StartWith("Line 1, column 3:");
    }

    [Fact]
    public async Task Escape_on_a_clean_editor_cancels_straight_away()
    {
        using var context = new JsonTestContext();
        var cancelled = 0;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnCancel, EventCallback.Factory.Create(this, () => cancelled++)));

        await view.InvokeAsync(() => view.Instance.OnEditorCancelAsync("""{"a":1}"""));

        cancelled.Should().Be(1);
        view.FindAll(".ms-editor-confirm").Should().BeEmpty();
    }

    [Fact]
    public async Task Escape_over_typing_the_change_event_has_not_reported_yet_still_asks_first()
    {
        using var context = new JsonTestContext();
        var cancelled = 0;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnCancel, EventCallback.Factory.Create(this, () => cancelled++)));

        // No `change` has fired: the user typed and pressed Esc without leaving the textarea. The value
        // comes across with the shortcut, so the editor knows it is dirty and asks before discarding it.
        await view.InvokeAsync(() => view.Instance.OnEditorCancelAsync("""{"a":2}"""));

        cancelled.Should().Be(0);
        view.Find(".ms-editor-confirm").TextContent.Should().Contain("Discard your changes?");
    }

    [Fact]
    public async Task Escape_on_a_dirty_editor_asks_first_and_the_confirm_is_the_editors_own()
    {
        using var context = new JsonTestContext();
        var cancelled = 0;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnCancel, EventCallback.Factory.Create(this, () => cancelled++)));

        await view.Find("textarea").ChangeAsync("""{"a":2}""");
        await view.InvokeAsync(() => view.Instance.OnEditorCancelAsync("""{"a":2}"""));

        cancelled.Should().Be(0);
        view.Find(".ms-editor-confirm").TextContent.Should().Contain("Discard your changes?");

        await Button(view, "Keep editing").ClickAsync();
        view.FindAll(".ms-editor-confirm").Should().BeEmpty();
        cancelled.Should().Be(0);

        await view.InvokeAsync(() => view.Instance.OnEditorCancelAsync("""{"a":2}"""));
        await Button(view, "Discard").ClickAsync();

        cancelled.Should().Be(1);
        view.Instance.Text.Should().Be("""{"a":1}""");
        view.Instance.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task The_confirm_can_be_turned_off_for_a_page_that_guards_navigation_itself()
    {
        using var context = new JsonTestContext();
        var cancelled = 0;

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.ConfirmDiscard, false)
            .Add(c => c.OnCancel, EventCallback.Factory.Create(this, () => cancelled++)));

        await view.Find("textarea").ChangeAsync("""{"a":2}""");
        await Button(view, "Cancel").ClickAsync();

        cancelled.Should().Be(1);
    }

    [Fact]
    public void The_gutter_numbers_every_line()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, "{\n  \"a\": 1\n}")
            .Add(c => c.Rows, 3));

        view.FindAll(".ms-editor-gutter-line").Should().HaveCount(3);
        view.FindAll(".ms-editor-gutter-line")[2].TextContent.Should().Be("3");
    }

    [Fact]
    public void The_gutter_stops_at_its_clamp_and_says_it_has()
    {
        using var context = new JsonTestContext();
        var json = string.Join("\n", Enumerable.Range(0, 500).Select(i => "// " + i));

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, json)
            .Add(c => c.Rows, 4)
            .Add(c => c.MaxLines, 20));

        // One element per line, re-rendered whenever the component is: 3,000 lines used to mean 3,000
        // diffed divs for every status message the editor showed.
        var lines = view.FindAll(".ms-editor-gutter-line");
        lines.Should().HaveCount(21, "twenty numbers and the row that says there are more");
        lines[^1].TextContent.Should().Be("…");
        lines[^1].ClassList.Should().Contain("ms-editor-gutter-more");
    }

    [Fact]
    public void The_editor_hands_the_browser_a_reference_it_can_call_the_shortcuts_back_on()
    {
        using var context = new JsonTestContext();

        context.Render<JsonEditor>(p => p.Add(c => c.Json, """{"a":1}"""));

        var call = context.JSInterop.Invocations["martenStudio.json.enhanceTextarea"].Should().ContainSingle().Subject;
        call.Arguments.Should().HaveCount(3, "the textarea, the gutter, and the reference Ctrl+Enter calls back on");
        call.Arguments[2].Should().BeOfType<DotNetObjectReference<JsonEditor>>();
    }

    /// <summary>
    /// A closed browser tab throws <see cref="JSDisconnectedException" /> out of
    /// <c>martenStudio.json.readValue</c>, and it derives from <see cref="Exception" /> rather than from
    /// <see cref="JSException" />. The save path has to refuse the same honest way an unset call does,
    /// not escape the component.
    /// </summary>
    [Fact]
    public async Task A_lost_circuit_reading_the_live_text_back_refuses_without_throwing_out_of_the_component()
    {
        using var context = new JsonTestContext();
        var saves = 0;
        context.JSInterop.Disconnect<string?>("martenStudio.json.readValue");

        var view = context.Render<JsonEditor>(p => p
            .Add(c => c.Json, """{"a":1}""")
            .Add(c => c.OnSave, EventCallback.Factory.Create<string>(this, _ => saves++)));

        Func<Task> save = () => Button(view, "Save").ClickAsync();

        await save.Should().NotThrowAsync();
        saves.Should().Be(0);
        view.Find(".ms-editor-error-message").TextContent.Should().Contain("could not be read");
    }

    /// <summary>
    /// Answers <c>martenStudio.json.readValue</c> with <paramref name="text"/>, the way the browser
    /// answers it with the textarea's live value.
    /// </summary>
    private static void LiveValue(JsonTestContext context, string text) =>
        context.JSInterop.Setup<string?>("martenStudio.json.readValue", _ => true).SetResult(text);

    private static IElement Button(IRenderedComponent<JsonEditor> view, string text) =>
        view.FindAll("button").First(e => e.TextContent.Trim() == text);
}
