namespace DataStudio.Services;

/// <summary>
/// What a service throws when the studio's own rule refuses an input before the operation runs - a typed confirmation that does not match, a stream id that is not usable, a
/// scope that needs a tenant, a setting that is off. The message is the studio's own sentence, and the audit tells it as <see cref="StudioActionOutcome.Refused" />, where any
/// other exception from the operation is <see cref="StudioActionOutcome.Failed" /> (hard rule 5).
/// </summary>
/// <remarks>
/// An <see cref="InvalidOperationException" />, so a caller that catches that still does. A conflict with the data's state (a version the stream is not at, a group with nothing to
/// skip) is not a refusal and does not use it.
/// </remarks>
internal sealed class StudioRefusedException : InvalidOperationException
{
    /// <param name="message">The studio's own sentence.</param>
    public StudioRefusedException(string message)
        : base(message)
    {
    }

    /// <param name="message">The studio's own sentence.</param>
    /// <param name="innerException">What the refusal was made from.</param>
    public StudioRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
