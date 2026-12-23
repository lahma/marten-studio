using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine;

/// <summary>The addresses of the Wolverine module's pages, for a host that links to them from its own menu or dashboard.</summary>
public static class WolverinePageExtensions
{
    /// <summary>
    /// The path of a page, relative to where the host mapped the studio (<see cref="DataStudioOptions.Path" />) and with no leading slash, so <c>$"{studioOptions.Path}/{WolverinePage.DeadLetters.GetStudioPath()}"</c> opens it. Take it from
    /// here rather than writing it out: the studio's routes and query parameters are its own and may change between releases. A link opens the page for whoever follows it, under that visitor's own policies.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="store">The message store's address, as Wolverine writes it (<see cref="WolverineStoreResource.Store" />), or <see langword="null" /> for the store the page picks by itself.</param>
    /// <param name="tenantId">The tenant the page is filtered by, or <see langword="null" /> (as Wolverine's default tenant is) for none.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page" /> is no member of <see cref="WolverinePage" />.</exception>
    public static string GetStudioPath(this WolverinePage page, string? store = null, string? tenantId = null)
    {
        string route = page switch
        {
            WolverinePage.MessageStores => WolverineAddress.StoresRoute,
            WolverinePage.DeadLetters => WolverineAddress.DeadLettersRoute,
            WolverinePage.StuckMessages => WolverineAddress.StuckRoute,
            WolverinePage.ScheduledMessages => WolverineAddress.ScheduledRoute,
            WolverinePage.MessageHandlers => WolverineAddress.HandlersRoute,
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, null),
        };

        return WolverineAddress.Href(route, store, WolverineAddress.NormalizeTenant(tenantId));
    }
}
