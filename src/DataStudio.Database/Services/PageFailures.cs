using Microsoft.Extensions.Logging;

using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services;

/// <summary>
/// What a page says of a failure that it caught without knowing what threw it, and the server log's line about it: the one way a component of a database or store module
/// puts such a failure on screen. The studio's own sentence is said as it is, a database's refusal by its code, and of anything else the exception's type and event 9238,
/// which has its words (<see cref="StudioHostFailure" />): they can hold a connection string.
/// </summary>
/// <remarks>
/// <para>
/// A Warning once per window per page and kind of failure, Debug in between, so that a page that polls in every circuit is told once. The studio's own sentence is not
/// logged: what throws one has logged or audited what there is to say of it.
/// </para>
/// <para>
/// A page that catches one of the studio's own exceptions by its type may say its message without this. <c>PageFailureWordsTests</c> holds every component to it.
/// </para>
/// </remarks>
/// <param name="settings">The module's settings, for its words.</param>
/// <param name="logger">Where event 9238 goes.</param>
/// <param name="throttle">The window; optional so that a test can build the service by hand (without it every failure is a Warning).</param>
internal sealed class PageFailures(IDatabaseSettings settings, ILogger<PageFailures> logger, StudioLogThrottle? throttle = null)
{
    private const string Site = "Page";

    /// <summary>What <paramref name="page" /> may say of <paramref name="exception" />, which is logged when the sentence withholds its words.</summary>
    /// <param name="page">The page or component, by its name in the source.</param>
    /// <param name="exception">What it caught. One call for one failure: each writes a line.</param>
    public string Words(string page, Exception exception)
    {
        ArgumentException.ThrowIfNullOrEmpty(page);
        ArgumentNullException.ThrowIfNull(exception);

        if (StudioSentence.Is(exception))
        {
            return exception.Message;
        }

        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, Site, page, null, StudioLogThrottle.KindOf(exception));
        logger.PageFailed(level, exception, page);

        // The words are written to follow a colon as well; on a page they are a line of their own.
        string said = StudioHostFailure.Words(exception, settings.Text, DatabaseLog.PageFailedEvent);
        return char.ToUpperInvariant(said[0]) + said[1..];
    }
}
