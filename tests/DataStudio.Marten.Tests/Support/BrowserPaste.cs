using Bunit;

using DataStudio.Postgres.Components.Pages.Database;
using DataStudio.Postgres.Components.Pages.Query;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Marten.Tests.Support;

/// <summary>What studio.js does with a pasted text once the button is pressed: it hands the text over in chunks, then answers the length it sent.</summary>
internal static class BrowserPaste
{
    /// <summary>Each chunk is a message the circuit accepts.</summary>
    private const int ChunkCharacters = 1000;

    /// <summary>Has the Plan page draw <paramref name="text" />, and returns once the page has finished with it.</summary>
    /// <param name="context">The page's context.</param>
    /// <param name="page">The page.</param>
    /// <param name="text">The text in the box.</param>
    public static async Task PasteAsync(BunitContext context, IRenderedComponent<PlanPage> page, string text)
    {
        PlanPaste box = page.FindComponent<PlanPaste>().Instance;

        await OpenPasteTabAsync(page);
        await SendAsync(context, page, ".ms-plan-paste-draw", box.BeginPaste, box.PasteChunk, text);
    }

    /// <summary>Has the Connection page compare <paramref name="text" />, and returns once the page has finished with it.</summary>
    /// <param name="context">The component's context.</param>
    /// <param name="compare">The component.</param>
    /// <param name="text">The text in the box.</param>
    public static Task PasteAsync(BunitContext context, IRenderedComponent<ConnectionCompare> compare, string text) =>
        SendAsync(context, compare, ".ms-conn-compare-run", compare.Instance.BeginPaste, compare.Instance.PasteChunk, text);

    /// <summary>Opens the tab that has the button, where the Plan page has tabs: without a console the paste box is its only input.</summary>
    /// <param name="page">The page.</param>
    public static async Task OpenPasteTabAsync(IRenderedComponent<PlanPage> page)
    {
        if (page.FindAll("#ms-plan-tab-paste").Count > 0)
        {
            await page.Find("#ms-plan-tab-paste").ClickAsync();
        }
    }

    private static async Task SendAsync<TComponent>(
        BunitContext context, IRenderedComponent<TComponent> page, string button, Func<Task> begin, Func<string, Task> chunk, string text)
        where TComponent : IComponent
    {
        JSRuntimeInvocationHandler<int> sending = context.JSInterop.Setup<int>("martenStudio.query.sendInChunks", static _ => true);

        // The press waits for the browser's answer, so it is awaited once the answer is there.
        Task pressed = page.Find(button).ClickAsync();
        await page.InvokeAsync(begin);

        foreach (char[] part in text.Chunk(ChunkCharacters))
        {
            await page.InvokeAsync(() => chunk(new string(part)));
        }

        sending.SetResult(text.Length);
        await pressed;
    }
}
