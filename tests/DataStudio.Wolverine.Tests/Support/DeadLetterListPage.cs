using Bunit;

using DataStudio.Wolverine.Components.Pages;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// What a test of the dead letter list waits for before it takes an element or starts an interaction: the keys read of the three filter boxes (#273) lands after the list is drawn, and draws the page once more when the
/// keys are new to it. An element taken, or an event started, before that render works on a render tree the page has already replaced (an unknown event handler id, an element that is gone). Nothing here sleeps: the wait is
/// on the fake's own record of the three groupings and, where a store holds dead letters, on the boxes' suggestions being drawn.
/// </summary>
internal static class DeadLetterListPage
{
    /// <summary>
    /// Waits until the keys read has landed on <paramref name="page" />: the store's dead letters have been grouped by each of the three dimensions, and, when the store holds a dead letter, the message type box suggests its type. Only for
    /// a page whose keys are read: not one whose list failed, one the visitor may not read whole, or one a test holds the groupings of on purpose.
    /// </summary>
    /// <param name="context">The context the page is rendered in, whose main store's dead letters are the fake.</param>
    /// <param name="page">The list.</param>
    public static void WaitForKeys(WolverineShellContext context, IRenderedComponent<WolverineDeadLetters> page)
    {
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(((FakeStoreParts) context.Parts).Main!);

        // Not bUnit's wait: a fake's call count is no render, and a page whose keys are the ones it holds draws nothing (see Polling).
        Polling.Until(() => letters.Summaries.Count >= 3, "the keys read to group by each of the three dimensions");

        if (letters.Items.Any(static x => x.ArchivedAt is null))
        {
            // New keys draw the page once: that render is what this waits for.
            page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Should().NotBeEmpty("the keys have been drawn"));
        }
    }
}
