namespace DataStudio.Database.Services.Sources;

/// <summary>
/// What the studio throws while it builds a source or a store and the answer is one it cannot use: a factory that returned nothing, a data source that is not the module's, a service
/// that is not a singleton. Its message is the studio's own sentence, so it may be shown where what the application's code threw is not.
/// </summary>
/// <param name="message">The studio's sentence.</param>
internal sealed class StudioSourceRefusedException(string message) : StudioSentenceException(message)
{
    /// <summary>
    /// Why a source or a store could not be built, as a page and the audit may say it: the studio's own refusal as it is, and of anything else the exception's type and where its words
    /// are.
    /// </summary>
    /// <remarks>
    /// The words of the application's code, or of its database's provider, can hold a connection string, which is a secret (D33): a provider that refuses a keyword repeats its value.
    /// They go to the server log, event 9210, whose reader is the operator.
    /// </remarks>
    /// <param name="exception">What was thrown while the source or the store was built.</param>
    public static string ShownReason(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is StudioSourceRefusedException refused ? refused.Message : StudioSourceWords.BuildThrew(exception.GetType().Name);
    }
}
