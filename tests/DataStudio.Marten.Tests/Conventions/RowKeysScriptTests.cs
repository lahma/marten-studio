namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The row-keys listener's three conditions for keeping ArrowUp, ArrowDown, Home and End from the circuit (920-R) are proven, not assumed: each is broken in a copy of
/// the real script and <see cref="RowKeysScript.Keys(string)" /> must refuse it with the message of that condition.
/// </summary>
public class RowKeysScriptTests
{
    [Fact]
    public void The_real_script_meets_every_condition()
    {
        RowKeysScript.Keys().Should().BeEquivalentTo("↑", "↓", "Home", "End", "Space");
    }

    [Fact]
    public void A_listener_in_the_bubble_phase_is_refused()
    {
        // Registered after Blazor's own, a bubble listener's stop would be too late: whether the circuit hears the key would depend on which script ran first.
        string mutated = Mutate("        }, true);\n\n        return {};\n    })();\n\n    // The plan page's icicle", "        });\n\n        return {};\n    })();\n\n    // The plan page's icicle");

        Action act = () => RowKeysScript.Keys(mutated);

        act.Should().Throw<InvalidOperationException>().WithMessage("*in the capture phase*");
    }

    [Fact]
    public void A_listener_that_never_stops_the_event_is_refused()
    {
        string mutated = Mutate("            event.stopPropagation();\n", string.Empty);

        Action act = () => RowKeysScript.Keys(mutated);

        act.Should().Throw<InvalidOperationException>().WithMessage("*should call event.stopPropagation() for the keys it moves with*");
    }

    [Fact]
    public void A_stop_moved_into_the_Space_branch_is_refused()
    {
        // Space must reach Blazor (the Razor handler toggles on it), and the keys that move must not: the stop belongs to the move branch.
        string moved = Mutate("            event.stopPropagation();\n", string.Empty)
            .Replace("            if (space) {\n                event.preventDefault();\n", "            if (space) {\n                event.preventDefault();\n                event.stopPropagation();\n", StringComparison.Ordinal);

        moved.Should().Contain("event.stopPropagation()", "the mutation put the stop in the Space branch");

        Action act = () => RowKeysScript.Keys(moved);

        act.Should().Throw<InvalidOperationException>().WithMessage("*in the branch that moves the row*");
    }

    [Fact]
    public void A_listener_on_the_window_is_refused()
    {
        // A window capture listener that stops the event also starves the document's own capture listeners (the input modality, the dialog's focus recovery).
        string start = "window.martenStudio.rowKeys = ";
        string script = RowKeysScript.Script();
        int at = script.IndexOf(start, StringComparison.Ordinal);
        int keydown = script.IndexOf("document.addEventListener(\"keydown\"", at, StringComparison.Ordinal);
        string mutated = script[..keydown] + "window.addEventListener(\"keydown\"" + script[(keydown + "document.addEventListener(\"keydown\"".Length)..];

        Action act = () => RowKeysScript.Keys(mutated);

        act.Should().Throw<InvalidOperationException>().WithMessage("*on the document*");
    }

    private static string Mutate(string from, string to)
    {
        string script = RowKeysScript.Script();
        script.Should().Contain(from, "the mutation has to find what it replaces, or it proves nothing");

        int start = script.IndexOf("window.martenStudio.rowKeys = ", StringComparison.Ordinal);
        int at = script.IndexOf(from, start, StringComparison.Ordinal);

        return script[..at] + to + script[(at + from.Length)..];
    }
}
