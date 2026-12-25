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
/// exception's type, with the SQLSTATE of the refusal it wraps, because the words of the application's code can hold a connection string (D33). Its words go to the server
/// log, where one is written: a page's own catch says and logs it through the kit's <c>PageFailures</c>.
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
            // First: a sentence of the studio's can be a driver's exception by type, so that what catches one of those still does.
            _ when StudioSentence.Is(exception) => exception.Message,
            DbException refusal => text.HostFailure(refusal),
            _ => Thrown(exception, text, loggedAs),
        };
    }

    /// <summary>
    /// The type of <paramref name="exception" />, with the code of the database's refusal it is or wraps, and the event that has its words. <see cref="Words" /> says a refusal of a read as one;
    /// this is for what was not a read, and for what is no database's refusal.
    /// </summary>
    /// <param name="exception">The failure, not one of the studio's own sentences.</param>
    /// <param name="text">The module's words, which know where its driver has the code.</param>
    /// <param name="loggedAs">The event the caller logs this failure as, or <see langword="null" /> where it logs none.</param>
    public static string Thrown(Exception exception, DatabaseText text, int? loggedAs)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(text);

        string type = exception.GetType().Name;

        return StudioSourceWords.Threw(CodeOf(exception, text) is { } code ? type + " (" + code + ")" : type, loggedAs);
    }

    /// <summary>
    /// <see cref="Words" /> for a service that catches any failure where no other event is written for it: event 9239 has the exception, unless the sentence is the studio's own.
    /// </summary>
    /// <param name="exception">What was caught. One call for one failure: each writes a line.</param>
    /// <param name="text">The module's words.</param>
    /// <param name="logger">The service's own logger.</param>
    /// <param name="throttle">The window; <see langword="null" /> only in a test that builds the service by hand, where every failure is a Warning.</param>
    /// <param name="action">What the service could not do: <c>list the streams</c>. A name in it may be the visitor's: it is escaped and bounded here.</param>
    /// <param name="storeKey">The source's key, as the scope names it.</param>
    /// <param name="databaseId">The database, as the scope names it, or <see langword="null" /> where the failure is the source's.</param>
    public static string LoggedWords(
        Exception exception,
        DatabaseText text,
        ILogger logger,
        StudioLogThrottle? throttle,
        string action,
        string storeKey,
        string? databaseId)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(logger);

        if (StudioSentence.Is(exception))
        {
            return exception.Message;
        }

        (string what, string source, string? database) = (StudioLogValue.Cap(action), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));

        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, what, source, database, StudioLogThrottle.KindOf(exception));
        logger.ServiceFailed(level, exception, what, source, database);

        return Words(exception, text, DatabaseLog.ServiceFailedEvent);
    }

    /// <summary>What <see cref="Words" /> said, as a line of its own: the words are written to follow a colon as well.</summary>
    /// <param name="words">The words.</param>
    public static string AsLine(string words)
    {
        ArgumentException.ThrowIfNullOrEmpty(words);

        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The code of the first refusal of a database that <paramref name="exception" /> is or wraps.</summary>
    private static string? CodeOf(Exception? exception, DatabaseText text)
    {
        for (int depth = 0; exception is not null && depth < 8; depth++, exception = exception.InnerException)
        {
            if (exception is DbException refusal && text.FailureCode(refusal) is { } code)
            {
                return code;
            }
        }

        return null;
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
