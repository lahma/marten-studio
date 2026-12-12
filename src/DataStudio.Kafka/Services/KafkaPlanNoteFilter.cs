namespace DataStudio.Kafka.Services;

/// <summary>
/// Which notes of a plan are still to say (D55 rule 4: a narrowing stays visible, and nothing is said twice): all of them in every state but one. When the
/// result on screen is the plan's own run, a note its caveats already say is left out (they say what the run did), and a note they do not say stays. The three
/// workbench pages (Search, the live tail, Related records) call this with what their own caveats say.
/// </summary>
internal static class KafkaPlanNoteFilter
{
    /// <summary>The notes, each once and in order, without the sentences the run on screen already says.</summary>
    /// <param name="notes">What the latest plan says.</param>
    /// <param name="saidByOwnRun">The caveats of the run on screen when it is this plan's own, or <see langword="null" /> when it is not (no run, or another plan's).</param>
    public static IReadOnlyList<string> Left(IEnumerable<string> notes, IEnumerable<string>? saidByOwnRun)
    {
        ArgumentNullException.ThrowIfNull(notes);

        IEnumerable<string> left = notes.Distinct(StringComparer.Ordinal);

        if (saidByOwnRun is not null)
        {
            HashSet<string> said = new(saidByOwnRun, StringComparer.Ordinal);
            left = left.Where(x => !said.Contains(x));
        }

        return [.. left];
    }
}
