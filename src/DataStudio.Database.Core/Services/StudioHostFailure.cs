using System.Data.Common;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services;

/// <summary>
/// H1b's rule for what a host's own code threw while the studio resolved a scope - its list of databases, its completing the
/// scope, its opening one (1.0-HARD wraps every such failure in a <see cref="StudioStoreUnavailableException" /> carrying it):
/// the database's words are withheld, because they can name a schema no gate has been read to mask, and only its code is said
/// (<see cref="DatabaseText.HostFailure" />); the studio's own sentence is said as it is (<see cref="StudioSentence.Is" />); and of anything else the
/// exception's type alone, because the words of the application's code can hold a connection string (D33). Its words go to the server log, where one is written.
/// </summary>
internal static class StudioHostFailure
{
    /// <summary>What a page may say of <paramref name="exception" />, a host source's failure.</summary>
    /// <param name="exception">The failure the host's code threw.</param>
    /// <param name="text">The module's words, which say how a database's refusal is put.</param>
    /// <param name="loggedAs">The event the caller logs this failure as, with the exception, or <see langword="null" /> where it logs none: what a sentence of the type alone points at.</param>
    public static string Words(Exception exception, DatabaseText text, int? loggedAs = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(text);

        return exception switch
        {
            DbException refusal => text.HostFailure(refusal),
            _ when StudioSentence.Is(exception) => exception.Message,
            _ => StudioSourceWords.Threw(exception.GetType().Name, loggedAs),
        };
    }

    /// <summary>
    /// <see cref="Words(Exception, DatabaseText, int?)" /> for a page that shows a failure nothing below it has logged: the exception goes to the server log at Debug, since the
    /// page may say its type alone.
    /// </summary>
    /// <param name="exception">What the page caught.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="logger">The page's logger.</param>
    public static string Words(Exception exception, DatabaseText text, ILogger logger)
    {
        logger.LogDebug(exception, "Data Studio could not do what a page asked for");

        return Words(exception, text);
    }

    /// <summary>
    /// The failure a page describes: what the host threw, when <paramref name="exception" /> is the studio's wrap of it - so the
    /// page's own sentences about it are said as they always were - and <paramref name="exception" /> itself otherwise.
    /// </summary>
    public static Exception Unwrap(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is StudioStoreUnavailableException { InnerException: { } inner } && inner is not StudioSourceTimeoutException
            ? inner
            : exception;
    }
}
