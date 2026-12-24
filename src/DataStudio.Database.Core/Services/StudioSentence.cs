namespace DataStudio.Database.Services;

/// <summary>
/// Marks an exception whose message the studio composed: a page, the audit and the log may say it as it is (<see cref="StudioHostFailure" />). Of any other exception a
/// page says the type alone, or for a database's own refusal its code, because the words of an application's code or of a provider can hold a connection string.
/// </summary>
/// <remarks>
/// A marker rather than a base class, because such a type keeps the base type its callers catch: a <see cref="TimeoutException" />, an <see cref="Exception" /> of its own.
/// A plain sentence is a <see cref="StudioSentenceException" />, and one about what is not there <see cref="StudioSentence.NotFound" />.
/// </remarks>
internal interface IStudioSentence;

/// <summary>A failure said in the studio's own words, where <see cref="InvalidOperationException" /> is the type a caller would expect: the base of a module's own.</summary>
/// <param name="message">The studio's sentence. It holds no connection string, no user, no password and no path.</param>
/// <param name="innerException">What it answers, where its code is of use to whoever catches it; never part of <see cref="Exception.Message" />.</param>
internal class StudioSentenceException(string message, Exception? innerException = null) : InvalidOperationException(message, innerException), IStudioSentence;

/// <summary>
/// The studio's sentences that are not a type of their own: which exceptions <see cref="StudioHostFailure" /> may say as they are, and the one it makes itself for what is not there.
/// </summary>
internal static class StudioSentence
{
    private const string Mark = "DataStudio.StudioSentence";

    /// <summary>
    /// A source, a database or a tenant that is not there, in the studio's own words. A <see cref="KeyNotFoundException" /> of that very type, marked in its
    /// <see cref="Exception.Data" /> rather than derived from: the pages and the services rely on the type, and several lines name an exception by it.
    /// </summary>
    /// <param name="message">The studio's sentence, which puts whatever it quotes through <see cref="StudioLogValue" />.</param>
    public static KeyNotFoundException NotFound(string message) => new(message) { Data = { [Mark] = true } };

    /// <summary>Whether the message of <paramref name="exception" /> is the studio's own.</summary>
    /// <param name="exception">What was thrown.</param>
    public static bool Is(Exception exception) => exception is IStudioSentence || exception.Data.Contains(Mark);
}
