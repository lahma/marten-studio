using DataStudio.Components;
using DataStudio.Database.Services;
using DataStudio.Database.Components;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Connection;

/// <summary>Database › Connection's address as a visitor's link.</summary>
internal static class ConnectionLinks
{
    /// <summary>The page's route under the studio's path.</summary>
    public const string Route = StudioPageRoutes.Connection;

    /// <summary>
    /// The page, with the scope carried (D9) under the studio's own source parameter, and optionally a fragment: a link to a row
    /// or a card on the page itself. The fragment is part of the link because the studio's <c>&lt;base href&gt;</c> is its
    /// root, so a bare <c>#row</c> would leave the page.
    /// </summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
    /// <param name="fragment">An element id on the page, or <see langword="null" />.</param>
    public static string To(StudioDescriptor descriptor, StudioScope? scope, string? fragment = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        string link = StudioScopeQuery.Append(StudioLink.To(Route), scope, descriptor.SourceQueryParameter);

        return fragment is { Length: > 0 } ? link + "#" + Uri.EscapeDataString(fragment) : link;
    }
}
