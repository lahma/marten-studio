using AngleSharp.Dom;

using Bunit;

namespace DataStudio.Kafka.Tests.Support;

/// <summary>
/// What a visitor can see without asking: an element with no ancestor that is <c>[hidden]</c>, an <c>.ms-about</c> or a closed <c>&lt;details&gt;</c>. A notice
/// that stays visible (D55 rule 4) is asserted through this, so a notice that is folded away fails its test instead of passing it from inside the fold.
/// </summary>
internal static class VisibleElements
{
    private const string Folded = "[hidden], .ms-about, details:not([open])";

    /// <summary>The elements of <paramref name="selector" /> that are not folded away.</summary>
    public static IElement[] FindAllVisible<TComponent>(this IRenderedComponent<TComponent> page, string selector)
        where TComponent : Microsoft.AspNetCore.Components.IComponent =>
        [.. page.FindAll(selector).Where(static x => x.Closest(Folded) is null && !x.Matches(Folded))];

    /// <summary>The one visible element of <paramref name="selector" />; the wait for it is the caller's.</summary>
    public static IElement FindVisible<TComponent>(this IRenderedComponent<TComponent> page, string selector)
        where TComponent : Microsoft.AspNetCore.Components.IComponent =>
        page.FindAllVisible(selector).First();
}
