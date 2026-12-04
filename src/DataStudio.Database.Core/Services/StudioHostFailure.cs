using System.Data.Common;

using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services;

/// <summary>
/// H1b's rule for what a host's own code threw while the studio resolved a scope - its list of databases, its completing the
/// scope, its opening one (1.0-HARD wraps every such failure in a <see cref="StudioStoreUnavailableException" /> carrying it):
/// the database's words are withheld, because they can name a schema no gate has been read to mask, and only the SQLSTATE is said; a
/// connection failure is said as one; the studio's own timeout sentence is said as it is; and anything else is the host's own
/// sentence about its own list, said escaped and bounded (<see cref="StudioLogValue.CapText" />).
/// </summary>
internal static class StudioHostFailure
{
    /// <summary>What a page may say of <paramref name="exception" />, a host source's failure.</summary>
    /// <param name="exception">The failure the host's code threw.</param>
    /// <param name="text">The module's words, which say how a refused read is put.</param>
    public static string Words(Exception exception, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(text);

        return exception switch
        {
            DbException { SqlState: { } state } => text.HostRefusedRead(state),
            DbException => "the database could not be reached",
            StudioSourceTimeoutException timeout => timeout.Message,
            _ => StudioLogValue.CapText(exception.Message),
        };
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
