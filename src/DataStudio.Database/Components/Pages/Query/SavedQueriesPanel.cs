using DataStudio.Services;

using Microsoft.JSInterop;

namespace DataStudio.Database.Components.Pages.Query;

/// <summary>
/// The saved-and-recent-queries panel of a Query page (D55): its element id and the key the browser remembers it under, and the call a
/// page makes when Save… or Ctrl+S asks for a name, so that the drawer's name field is on screen.
/// </summary>
internal static class SavedQueriesPanel
{
    /// <summary>The panel's element id, the <c>aria-controls</c> of its button.</summary>
    internal const string Id = "ms-query-side";

    /// <summary>The key the button's <c>data-ms-toggle</c> carries, which is the whole storage key.</summary>
    internal const string Key = "query-saved";

    /// <summary>Brings the panel up and remembers it. A browser that is not there (a prerender, a closed circuit) leaves it as it is.</summary>
    internal static async Task ShowAsync(IJSRuntime jsRuntime)
    {
        try
        {
            await jsRuntime.InvokeAsync<bool>("martenStudio.remember.show", Key);
        }
        catch (Exception exception) when (StudioLiveUpdates.IsInteropUnavailable(exception))
        {
            // Prerendering, or a circuit that closed between the click and this call: there is nobody to show it to.
        }
    }
}
