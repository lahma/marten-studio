using DataStudio.Database.Services;

using Microsoft.Extensions.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// Where a page says that it could not draw what it read (event 9722, D57): the page's listing of stores or its body threw, which the read runner, which returns a failure of a store as a value, never does. Warning
/// once per window per page and kind of failure, Debug in between, so that a page that polls in every circuit is told once.
/// </summary>
/// <param name="logger">Where event 9722 goes.</param>
/// <param name="throttle">The window; optional so that a test can build the service by hand (without it every failure is a Warning).</param>
internal sealed class WolverinePageLog(ILogger<WolverinePageLog> logger, StudioLogThrottle? throttle = null)
{
    private const string Site = "wolverine-page";

    /// <summary>Writes event 9722 for <paramref name="page" />.</summary>
    /// <param name="page">The page, a literal of the module's.</param>
    /// <param name="exception">What was thrown.</param>
    public void Failed(string page, Exception exception)
    {
        ArgumentException.ThrowIfNullOrEmpty(page);
        ArgumentNullException.ThrowIfNull(exception);

        string kind = StudioLogThrottle.KindOf(exception);

        logger.PageFailed(StudioLogThrottle.LevelOrWarning(throttle, Site, page, null, kind), exception, page, kind);
    }
}
